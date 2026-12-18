using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SturgeonGame.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Tilemaps;

namespace SturgeonGame
{
    /// <summary>Sturgeon 맵 검증용 플랫포머. 사람 조작은 기본으로 Mario AI Framework(사람 플레이 버전)와 같은 연속 물리(ArcadeSim)이고,
    /// M 키로 생성기의 플랫포머 이동 규칙(걷기, 낙하, 점프 궤적 2개)을 칸 단위로 그대로 따르는 조작(PlayerSim)으로 바꿀 수 있다. 봇과 분석은 늘 칸 단위 규칙.
    /// 씬에 이 컴포넌트 하나만 있으면 된다(카메라가 없으면 만든다). 검증 씬은 Assets/SturgeonGame/Scenes/SturgeonValidation.unity.</summary>
    public sealed class GameController : MonoBehaviour
    {
        /// <summary>맵 자동 배치 툴의 "게임에서 해 보기"가 처음 열 맵 파일의 전체 경로를 여기에 적는다. 한 번 읽으면 지운다.</summary>
        public const string StartMapKey = "Sturgeon.StartMap";

        [Header("맵")]
        [Tooltip("StreamingAssets 아래 폴더 이름, 또는 절대 경로. 이 폴더의 .json, .lvl을 차례로 불러온다.")]
        public string mapsFolder = "SturgeonMaps";
        [Tooltip("추가로 읽을 폴더(절대 경로). 예: C:\\Myproject\\ai_sturgeon\\output. 에디터에서는 프로젝트의 SturgeonMaps 폴더도 늘 읽는다.")]
        public string extraMapsFolder = "";

        [Tooltip("맵 자동 배치 툴로 씬에 깐 맵. 비워 두면 씬에서 찾는다. 있으면 그 맵부터(그 그림 그대로) 플레이한다.")]
        public PlacedMap placedMap;

        [Header("조작")]
        [Tooltip("켜면 Mario AI(사람 플레이 버전)와 같은 물리: 가속과 관성, 누르는 만큼 높아지는 점프, 걷는 적, 대포 총알. 끄면 칸 단위 Sturgeon 규칙 조작. M 키로 바꾼다.")]
        public bool arcadeControls = true;
        [Tooltip("사람이 할 때 한 칸 움직이는 시간(초)")]
        public float tickSeconds = 0.1f;
        [Tooltip("봇 재생에서 한 칸 움직이는 시간(초)")]
        public float botTickSeconds = 0.05f;
        [Tooltip("켜면 적에게 옆·아래에서 닿으면 죽고 위에서 떨어지면 밟는다. 끄면 생성기처럼 적을 지나간다.")]
        public bool enemiesHurt = true;

        [Tooltip("플레이어 그림 시트(16×16 칸을 가로로 이은 PNG). StreamingAssets 기준 상대 경로나 절대 경로. 없으면 기본 그림. " +
                 "Mario AI의 smallmariosheet.png를 쓰려면 StreamingAssets/LocalArt/에 두세요(그 폴더는 깃에 안 올라갑니다).")]
        public string playerSheet = "LocalArt/smallmariosheet.png";

        [Header("자동 플레이")]
        [Range(0, 1)] public float noiseRate = 0.15f;
        public int noiseTrials = 100;

        [Header("표시")]
        public bool showMarkers = true;
        public bool showGeneratorPath;
        public bool showTrail = true;

        readonly List<string> files = new List<string>();
        int fileIndex = -1;
        Level level;
        Tilemap borrowedPictures;   // 씬에 배치한 맵을 플레이할 때 그 맵의 그림 Tilemap
        const string PlacedEntry = "\u0001scene";   // files 안에서 "씬에 배치한 맵"을 가리키는 자리
        PlayerSim sim;
        LevelView view;
        Camera cam;

        float tickTimer, playStarted;
        bool jumpBuffered, logged;
        int shownTrail, shownEvents;

        List<Sprite> playerFrames;
        ArcadeSim arcade;
        float arcadeTimer;
        ArcadeInput tapped;   // 지난 틱 뒤에 눌렀던 키. 한 틱보다 짧게 톡 친 키도 잃지 않는다(MarioHuman의 Agent와 같다)
        readonly Dictionary<int, SpriteRenderer> actorViews = new Dictionary<int, SpriteRenderer>();

        RunResult playback;
        int playbackIndex;
        float playbackTimer;

        string status = "", report = "";
        // 화면 설명창과 메뉴창을 접어 두기(H 키). Play를 다시 해도 기억한다
        const string InfoOpenKey = "Sturgeon.Game.InfoOpen", MenuOpenKey = "Sturgeon.Game.MenuOpen";
        bool infoOpen = true, menuOpen = true;
        Vector2 reportScroll;
        GUIStyle box, label, small, button;

        const string DemoMap =
            "--------------------------------\n" +
            "--------------------------------\n" +
            "-------------------Q-------SS---\n" +
            "--------------------------------\n" +
            "------------------------S-------\n" +
            "---------------S--S-------------\n" +
            "--------------------------------\n" +
            "---------------------X---S------\n" +
            "--------------------XX------SQ--\n" +
            "---Q---------------XXX----------\n" +
            "---------S--------XXXX--X-------\n" +
            "--------------<>-XXXXX--XX---}--\n" +
            "--{--E--------[]XXXXXX--XXX--X--\n" +
            "XXXXXXXX---XXXXXXXXXXXXXXXXXXXXX\n";

        void Start()
        {
            cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
            }
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = TileArt.Background;
            view = new GameObject("Level").AddComponent<LevelView>();
            infoOpen = PlayerPrefs.GetInt(InfoOpenKey, 1) == 1;
            menuOpen = PlayerPrefs.GetInt(MenuOpenKey, 1) == 1;
#if UNITY_2023_1_OR_NEWER
            if (placedMap == null) placedMap = FindFirstObjectByType<PlacedMap>();
#else
            if (placedMap == null) placedMap = FindObjectOfType<PlacedMap>();
#endif
            if (placedMap != null && placedMap.Level == null) placedMap = null;
            if (placedMap != null)
            {
                // 배치한 맵 자리에 게임이 같은 그림을 다시 그리므로, 배치한 맵은 플레이하는 동안 안 보이게 한다(Play를 끄면 돌아온다)
                foreach (var renderer in placedMap.GetComponentsInChildren<Renderer>()) renderer.enabled = false;
            }
            RefreshFiles();
            string wanted = PlayerPrefs.GetString(StartMapKey, "");
            PlayerPrefs.DeleteKey(StartMapKey);
            int first = string.IsNullOrEmpty(wanted) ? -1 : files.FindIndex(path => string.Equals(Path.GetFullPath(path), Path.GetFullPath(wanted), StringComparison.OrdinalIgnoreCase));
            if (first < 0 && !string.IsNullOrEmpty(wanted) && File.Exists(wanted))
            {
                files.Add(wanted);
                first = files.Count - 1;
            }
            if (files.Count > 0) LoadFile(Math.Max(0, first));
            else { borrowedPictures = null; LoadLevel(Level.Load(DemoMap, "demo (ai_sturgeon seed 1)"), "맵 폴더가 비어 있어 예시 맵을 불러왔습니다."); }
        }

        // ---- 맵 목록

        string MapsPath => Path.IsPathRooted(mapsFolder) ? mapsFolder : Path.Combine(Application.streamingAssetsPath, mapsFolder);

        void RefreshFiles()
        {
            files.Clear();
            if (placedMap != null) files.Add(PlacedEntry);
            // 에디터에서는 프로젝트 폴더의 SturgeonMaps(Tools/sturgeon_export.py 기본 저장 위치, Assets 밖이라 빌드에 안 들어감)도 읽는다
            string projectMaps = Application.isEditor ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "SturgeonMaps")) : null;
            foreach (string folder in new[] { MapsPath, projectMaps, extraMapsFolder })
            {
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) continue;
                files.AddRange(Directory.GetFiles(folder)
                    .Where(path => path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".lvl", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
            }
        }

        void LoadFile(int index)
        {
            if (files.Count == 0) return;
            fileIndex = (index % files.Count + files.Count) % files.Count;
            string path = files[fileIndex];
            if (path == PlacedEntry)
            {
                var placed = Level.FromJson(placedMap.mapJson);
                placed.Name = $"씬: {placedMap.gameObject.name}";
                borrowedPictures = placedMap.pictures;
                LoadLevel(placed, "");
                return;
            }
            borrowedPictures = null;
            try
            {
                LoadLevel(Level.Load(File.ReadAllText(path), Path.GetFileName(path)), "");
            }
            catch (Exception err)
            {
                status = $"{Path.GetFileName(path)}을 읽지 못했습니다: {err.Message}";
                Debug.LogError(status);
            }
        }

        void LoadLevel(Level next, string note)
        {
            level = next;
            report = "";
            foreach (string warning in level.Warnings) Debug.LogWarning($"{level.Name}: {warning}");
            Restart();
            if (!string.IsNullOrEmpty(note)) status = note;
            else if (level.Warnings.Count > 0) status = level.Warnings[0];
        }

        void Restart()
        {
            playback = null;
            sim = new PlayerSim(level, enemiesHurt);
            view.Build(level, showMarkers, borrowedPictures);
            playerFrames ??= TileArt.SheetFrames(Path.IsPathRooted(playerSheet) ? playerSheet : Path.Combine(Application.streamingAssetsPath, playerSheet), 16) ?? new List<Sprite>();
            view.SetPlayerFrames(playerFrames);
            view.ShowGeneratorPath(PathToShow(), showGeneratorPath);
            view.SetTrailVisible(showTrail);
            shownTrail = 1;
            shownEvents = 0;
            logged = false;
            jumpBuffered = false;
            tickTimer = 0;
            playStarted = Time.time;
            actorViews.Clear();
            arcadeTimer = 0;
            tapped = default;
            if (arcadeControls)
            {
                FollowCamera(true);
                arcade = new ArcadeSim(level, enemiesHurt) { ViewHalfTiles = ViewHalfTiles() };
                view.SetPlayerPixel(arcade.X, arcade.Y, false);
                status = "← → 이동, S·Space·Z·↑ 점프(길게 누를수록 높이), A·Shift·X 달리기";
            }
            else
            {
                arcade = null;
                status = "← → 걷기, Space 점프(방향 없이: 높이 점프, 방향과 함께: 멀리 점프, 길게 누를수록 궤적 끝까지)";
            }
            FollowCamera(true);
        }

        IList<Cell> PathToShow() =>
            level.GeneratorPath ?? Pathfinder.ShortestPath(new LevelGrid(level), level.FindStart(), level.FindGoal());

        // ---- 매 프레임

        void Update()
        {
            if (level == null) return;
            var kb = Keyboard.current;
            if (kb != null) HandleKeys(kb);
            if (playback != null) StepPlayback();
            else if (arcade != null) StepArcade(kb);
            else if (kb != null) StepHuman(kb);
            FollowCamera(arcade != null && playback == null);
        }

        void HandleKeys(Keyboard kb)
        {
            if (kb.rKey.wasPressedThisFrame) Restart();
            if (kb.nKey.wasPressedThisFrame || kb.pageDownKey.wasPressedThisFrame) LoadFile(fileIndex + 1);
            if (kb.bKey.wasPressedThisFrame || kb.pageUpKey.wasPressedThisFrame) LoadFile(fileIndex - 1);
            if (kb.digit1Key.wasPressedThisFrame) StartBot(BotKind.Replay);
            if (kb.digit2Key.wasPressedThisFrame) StartBot(BotKind.Search);
            if (kb.digit3Key.wasPressedThisFrame) StartBot(BotKind.Noisy);
            if (kb.digit4Key.wasPressedThisFrame) Analyze();
            if (kb.digit5Key.wasPressedThisFrame) CheckPicture(null);
            if (kb.eKey.wasPressedThisFrame) { enemiesHurt = !enemiesHurt; Restart(); }
            if (kb.mKey.wasPressedThisFrame) { arcadeControls = !arcadeControls; Restart(); }
            if (kb.hKey.wasPressedThisFrame) { bool open = !(infoOpen || menuOpen); SetPanels(open, open); }
            if (kb.fKey.wasPressedThisFrame) { showMarkers = !showMarkers; view.SetMarkersVisible(showMarkers); }
            if (kb.gKey.wasPressedThisFrame) { showGeneratorPath = !showGeneratorPath; view.ShowGeneratorPath(PathToShow(), showGeneratorPath); }
            if (kb.tKey.wasPressedThisFrame) { showTrail = !showTrail; view.SetTrailVisible(showTrail); }
            if (kb.escapeKey.wasPressedThisFrame && playback != null) Restart();
        }

        void StepHuman(Keyboard kb)
        {
            if (sim.IsOver) return;
            int dir = (kb.rightArrowKey.isPressed || kb.dKey.isPressed ? 1 : 0) - (kb.leftArrowKey.isPressed || kb.aKey.isPressed ? 1 : 0);
            bool held = kb.spaceKey.isPressed || kb.zKey.isPressed || kb.upArrowKey.isPressed || kb.wKey.isPressed;
            if (kb.spaceKey.wasPressedThisFrame || kb.zKey.wasPressedThisFrame || kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame)
                jumpBuffered = true;
            tickTimer += Time.deltaTime;
            while (tickTimer >= tickSeconds && !sim.IsOver)
            {
                tickTimer -= tickSeconds;
                sim.Tick(dir, held || jumpBuffered, jumpBuffered);
                jumpBuffered = false;
                ShowSimProgress(sim.Trail.Count - 1);
            }
            if (sim.IsOver && !logged)
            {
                logged = true;
                string file = RunLog.Append(level, sim, "human", enemiesHurt, Time.time - playStarted);
                status = $"{EndText(sim)}  R 다시, N 다음 맵.  기록: {file}";
            }
        }

        // ---- Mario AI 물리 조작

        float ViewHalfTiles() => cam != null ? cam.orthographicSize * cam.aspect : 8;

        static ArcadeInput ReadArcade(Keyboard kb, bool pressedThisFrame)
        {
            bool Key(UnityEngine.InputSystem.Controls.KeyControl key) => key != null && (pressedThisFrame ? key.wasPressedThisFrame : key.isPressed);
            return new ArcadeInput
            {
                Left = Key(kb.leftArrowKey),
                Right = Key(kb.rightArrowKey),
                Down = Key(kb.downArrowKey),
                Jump = Key(kb.sKey) || Key(kb.spaceKey) || Key(kb.zKey) || Key(kb.upArrowKey),
                Run = Key(kb.aKey) || Key(kb.leftShiftKey) || Key(kb.rightShiftKey) || Key(kb.xKey),
            };
        }

        static ArcadeInput Or(ArcadeInput a, ArcadeInput b) => new ArcadeInput
        {
            Left = a.Left || b.Left, Right = a.Right || b.Right, Down = a.Down || b.Down, Jump = a.Jump || b.Jump, Run = a.Run || b.Run,
        };

        void StepArcade(Keyboard kb)
        {
            var held = kb != null ? ReadArcade(kb, false) : default;
            if (kb != null) tapped = Or(tapped, ReadArcade(kb, true));
            const float dt = 1f / ArcadeSim.TicksPerSecond;
            arcadeTimer = Mathf.Min(arcadeTimer + Time.deltaTime, 0.25f);   // 멈췄다 돌아와도 한꺼번에 몰아서 돌지 않게
            while (arcadeTimer >= dt && !arcade.IsOver)
            {
                arcadeTimer -= dt;
                arcade.ViewHalfTiles = ViewHalfTiles();
                arcade.Tick(Or(held, tapped));
                tapped = default;
            }
            ShowArcade(arcade.IsOver ? 1 : arcadeTimer / dt);
            if (arcade.IsOver && !logged)
            {
                logged = true;
                string file = RunLog.AppendArcade(level, arcade, enemiesHurt, Time.time - playStarted);
                status = $"{ArcadeEndText(arcade)}  R 다시, N 다음 맵.  기록: {file}";
            }
        }

        /// <summary>틱 사이를 보간해서 그린다(물리는 초당 30틱, 화면은 그보다 자주).</summary>
        void ShowArcade(float alpha)
        {
            view.SetPlayerPixel(Mathf.Lerp(arcade.PrevX, arcade.X, alpha), Mathf.Lerp(arcade.PrevY, arcade.Y, alpha), arcade.Facing < 0, arcade.Frame);
            for (; shownTrail < arcade.Trail.Count; shownTrail++)
                view.AddTrail(arcade.Trail[shownTrail], new Color(0.12f, 0.48f, 0.36f, 0.8f));
            for (; shownEvents < arcade.Events.Count; shownEvents++)
                if (arcade.Events[shownEvents].Type == GameEventType.Coin) view.ClearCell(arcade.Events[shownEvents].Cell);

            var alive = new HashSet<int>();
            foreach (var actor in arcade.Actors)
            {
                alive.Add(actor.Id);
                if (!actorViews.TryGetValue(actor.Id, out var renderer))
                {
                    Sprite sprite;
                    if (actor.Kind == ActorKind.Bullet) sprite = TileArt.Bullet();
                    else
                    {
                        // 걷기 시작한 적은 맵 그림의 그 칸 그림을 그대로 들고 나가고, 칸은 하늘로 칠한다
                        sprite = view.SpriteAt(actor.Origin) ?? TileArt.Fallback(Tiles.Enemy, TileKind.Enemy);
                        view.ClearCell(actor.Origin);
                    }
                    renderer = view.AddActor($"{actor.Kind} {actor.Origin}", sprite);
                    actorViews[actor.Id] = renderer;
                }
                renderer.transform.localPosition = view.PixelToWorld(Mathf.Lerp(actor.PrevX, actor.X, alpha), Mathf.Lerp(actor.PrevY, actor.Y, alpha));
                if (actor.Kind == ActorKind.Bullet) renderer.flipX = actor.Facing < 0;
            }
            foreach (int id in actorViews.Keys.Where(id => !alive.Contains(id)).ToList())
            {
                if (actorViews[id] != null) Destroy(actorViews[id].gameObject);
                actorViews.Remove(id);
            }
        }

        static string ArcadeEndText(ArcadeSim a)
        {
            switch (a.Reason)
            {
                case EndReason.Goal: return $"클리어! {a.Ticks / (float)ArcadeSim.TicksPerSecond:0.0}초";
                case EndReason.Pit: return "구멍에 빠짐";
                case EndReason.Enemy: return $"적에게 닿음 {a.PlayerCell}";
                default: return a.Reason.ToString();
            }
        }

        /// <summary>sim의 Trail과 Events를 upTo 위치까지 화면에 반영한다.</summary>
        void ShowSimProgress(int upTo)
        {
            for (; shownTrail <= upTo && shownTrail < sim.Trail.Count; shownTrail++)
                view.AddTrail(sim.Trail[shownTrail], new Color(0.12f, 0.48f, 0.36f, 0.8f));
            view.SetPlayer(sim.Trail[Math.Min(upTo, sim.Trail.Count - 1)]);
            for (; shownEvents < sim.Events.Count && sim.Events[shownEvents].TrailIndex <= upTo; shownEvents++)
            {
                var e = sim.Events[shownEvents];
                if (e.Type == GameEventType.Coin || e.Type == GameEventType.Stomp) view.ClearCell(e.Cell);
            }
        }

        // ---- 봇

        enum BotKind { Replay, Search, Noisy }

        void StartBot(BotKind kind)
        {
            Restart();
            RunResult run;
            switch (kind)
            {
                case BotKind.Replay:
                    var path = level.GeneratorPath ?? Pathfinder.ShortestPath(new LevelGrid(level), level.FindStart(), level.FindGoal());
                    run = Bots.ReplayPath(level, path, enemiesHurt);
                    if (level.GeneratorPath == null) run.Note = "JSON에 path가 없어 이 게임이 찾은 최단 경로를 재생합니다. " + run.Note;
                    break;
                case BotKind.Search:
                    run = Bots.Search(level, enemiesHurt);
                    break;
                default:
                    run = Bots.Noisy(level, noiseRate, UnityEngine.Random.Range(1, int.MaxValue), enemiesHurt);
                    break;
            }
            sim = run.Sim;
            arcade = null;
            view.ClearTrail();
            playback = run;
            playbackIndex = 0;
            playbackTimer = 0;
            shownTrail = 1;
            shownEvents = 0;
            view.SetPlayer(sim.Trail[0]);
            RunLog.Append(level, sim, "bot:" + run.Bot, enemiesHurt, 0, run);
            status = $"{run.Bot} 봇 재생 중… (Esc 중지)";
        }

        void StepPlayback()
        {
            playbackTimer += Time.deltaTime;
            while (playbackTimer >= botTickSeconds && playbackIndex < sim.Trail.Count - 1)
            {
                playbackTimer -= botTickSeconds;
                playbackIndex++;
                ShowSimProgress(playbackIndex);
            }
            if (playbackIndex >= sim.Trail.Count - 1)
            {
                var run = playback;
                playback = null;
                status = $"{run.Bot} 봇: {EndText(run.Sim)}, 이동 {run.MoveCount}번, 점프 {run.Sim.Jumps}번" +
                         (run.Mistakes > 0 ? $", 실수 {run.Mistakes}번" : "") +
                         (run.Sim.RuleViolations > 0 ? $", 규칙 위반 {run.Sim.RuleViolations}" : "") +
                         (string.IsNullOrEmpty(run.Note) ? "" : "  " + run.Note);
            }
        }

        static string EndText(PlayerSim s)
        {
            switch (s.Reason)
            {
                case EndReason.Goal: return "클리어!";
                case EndReason.Pit: return $"구멍에 빠짐 {s.Pos}";
                case EndReason.Enemy: return $"적에게 닿음 {s.Pos}";
                case EndReason.Stuck: return $"더 갈 수 없음 {s.Pos}";
                case EndReason.MoveLimit: return "이동 수 제한 초과";
                case EndReason.BadPath: return "경로가 규칙에 맞지 않음";
                default: return s.Reason.ToString();
            }
        }

        // ---- 분석과 그림 검사

        void Analyze()
        {
            var started = DateTime.Now;
            var r = Metrics.Analyze(level, noiseRate, noiseTrials);
            var sb = new StringBuilder();
            sb.AppendLine($"[{level.Name}] {level.Cols}열 × {level.Rows}행  ({(DateTime.Now - started).TotalSeconds:0.0}초)");
            sb.AppendLine($"도달성: 적 무시 {Yes(r.ReachableIgnoringEnemies)}, 적 피해서 {Yes(r.ReachableAvoidingEnemies)}");
            sb.AppendLine($"최단 경로: 이동 {r.ShortestMoves}번, 점프 {r.ShortestJumps}번, 경로 위 적 {r.EnemiesOnShortestPath}");
            sb.AppendLine($"위험한 선택지 {r.RiskyChoices}개, 막다른 칸 비율 {r.DeadEndShare:P1}");
            sb.AppendLine($"구멍 {r.Pits}개({r.GapCells}칸), 공중 적 {r.EnemiesInAir}");
            if (r.HasGeneratorPath)
                sb.AppendLine($"생성기 경로: 규칙 준수 {Yes(r.GeneratorPathLegal)}, 이동 {r.GeneratorPathMoves}번, 이 게임의 최단 경로와 같음 {Yes(r.GeneratorPathSameAsShortest)} {r.GeneratorPathNote}");
            if (r.Replay != null) sb.AppendLine($"경로 재생 봇(적 무시): {EndText(r.Replay.Sim)}");
            sb.AppendLine($"탐색 봇: 적 무시 {EndText(r.Search.Sim)}, 적 해로움 {EndText(r.SearchWithEnemies.Sim)}");
            if (r.Noisy != null)
                sb.AppendLine($"노이즈 봇(실수 {noiseRate:P0}, {r.Noisy.Trials}판): 클리어율 {r.Noisy.ClearRate:P0}, 평균 이동 {r.Noisy.MeanMoves:0.0}, " +
                              string.Join(", ", r.Noisy.Reasons.Select(pair => $"{pair.Key} {pair.Value}")));
            report = sb.ToString();
            status = "분석 끝. 아래 결과를 보세요.";
            Debug.Log(report);
        }

        static string Yes(bool value) => value ? "예" : "아니오";

        /// <summary>웹 편집기 "이미지 저장" PNG와 비교. path가 없으면 맵 파일과 이름이 같은 .png를 찾고, 에디터면 파일을 고르게 한다.</summary>
        void CheckPicture(string path)
        {
            if (!level.HasPictures) { status = "이 맵에는 images와 tileset이 없어 그림 비교를 할 수 없습니다."; return; }
            if (path == null && fileIndex >= 0 && fileIndex < files.Count)
            {
                string sibling = Path.ChangeExtension(files[fileIndex], ".png");
                if (File.Exists(sibling)) path = sibling;
            }
#if UNITY_EDITOR
            if (path == null) path = UnityEditor.EditorUtility.OpenFilePanel("웹 편집기에서 저장한 맵 PNG", MapsPath, "png");
#endif
            if (string.IsNullOrEmpty(path)) { status = "비교할 PNG가 없습니다. 맵 파일과 같은 이름의 .png를 옆에 두세요."; return; }
            try
            {
                var expected = PictureCheck.LoadPng(File.ReadAllBytes(path));
                var composed = PictureCheck.Compose(level, view.PictureTextures);
                var data = PictureCheck.Compare(expected, composed, level.TileSize);

                bool playerShown = view.Player.gameObject.activeSelf;
                view.SetPlayerVisible(false);
                view.SetMarkersVisible(false);
                view.SetTrailVisible(false);
                view.ShowGeneratorPath(null, false);
                Texture2D shot = null;
                string sceneText;
                try
                {
                    shot = PictureCheck.RenderScene(view, level.TileSize);
                    sceneText = PictureCheck.Compare(expected, shot, level.TileSize).Text;
                }
                catch (Exception err)
                {
                    sceneText = "카메라 렌더 실패: " + err.Message;
                }
                finally
                {
                    view.SetPlayerVisible(playerShown);
                    view.SetMarkersVisible(showMarkers);
                    view.SetTrailVisible(showTrail);
                    view.ShowGeneratorPath(PathToShow(), showGeneratorPath);
                }
                string stem = Path.Combine(RunLog.Folder, Path.GetFileNameWithoutExtension(level.Name));
                File.WriteAllBytes(stem + "-composed.png", composed.EncodeToPNG());
                if (shot != null) File.WriteAllBytes(stem + "-scene.png", shot.EncodeToPNG());
                report = $"그림 비교 기준: {path}\n데이터(tileset+images 합성): {data.Text}\n씬(카메라 렌더): {sceneText}\n저장: {stem}-composed.png, -scene.png";
                status = data.SameShare >= 0.999999 ? "데이터 그림이 웹 결과와 같습니다." : "다른 곳이 있습니다. 아래를 보세요.";
                PictureCheck.Kill(expected);
                PictureCheck.Kill(composed);
                PictureCheck.Kill(shot);
            }
            catch (Exception err)
            {
                status = "그림 비교 실패: " + err.Message;
                Debug.LogException(err);
            }
        }

        // ---- 카메라

        void FollowCamera(bool snap)
        {
            if (cam == null || level == null) return;
            // 맵 높이를 화면 높이에 딱 맞춘다(위아래 여백 없음). 가로는 맵이 화면보다 넓으면 플레이어를 따라가되 맵 끝 밖은 안 보이게 멈춘다
            cam.orthographicSize = level.Rows / 2f;
            float half = cam.orthographicSize * cam.aspect;
            float targetX = level.Cols <= half * 2 ? level.Cols / 2f : Mathf.Clamp(view.Player.position.x, half, level.Cols - half);
            var pos = cam.transform.position;
            float x = snap ? targetX : Mathf.Lerp(pos.x, targetX, 1 - Mathf.Exp(-8 * Time.deltaTime));
            cam.transform.position = new Vector3(x, level.Rows / 2f, -10);
        }

        // ---- 화면 글

        void SetPanels(bool info, bool menu)
        {
            infoOpen = info;
            menuOpen = menu;
            PlayerPrefs.SetInt(InfoOpenKey, info ? 1 : 0);
            PlayerPrefs.SetInt(MenuOpenKey, menu ? 1 : 0);
        }

        void OnGUI()
        {
            if (level == null) return;
            if (box == null)
            {
                box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, padding = new RectOffset(10, 10, 8, 8) };
                label = new GUIStyle(GUI.skin.label) { fontSize = 14, wordWrap = true };
                small = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true };
                button = new GUIStyle(GUI.skin.button) { fontSize = 13 };
            }

            if (infoOpen) InfoPanel(); else InfoBar();
            if (menuOpen) MenuPanel();
            else if (GUI.Button(new Rect(Screen.width - 110, 10, 100, 26), "메뉴 ▾", button)) SetPanels(infoOpen, true);

            if (!string.IsNullOrEmpty(report))
            {
                var area = new Rect(10, Screen.height - 200, Screen.width - 20, 190);
                GUILayout.BeginArea(area, box);
                reportScroll = GUILayout.BeginScrollView(reportScroll);
                GUILayout.Label(report, small);
                GUILayout.EndScrollView();
                if (GUILayout.Button("닫기", button, GUILayout.Width(80))) report = "";
                GUILayout.EndArea();
            }
        }

        /// <summary>접힌 설명창: 한 줄에 맵 이름과(판이 끝났으면) 결과만.</summary>
        void InfoBar()
        {
            var rect = new Rect(10, 10, Mathf.Min(560, Screen.width - 130), 30);
            GUI.Box(rect, GUIContent.none, box);
            if (GUI.Button(new Rect(rect.x + 4, rect.y + 4, 64, 22), "설명 ▾", button)) SetPanels(true, menuOpen);
            bool over = arcade != null ? arcade.IsOver : sim != null && sim.IsOver;
            GUI.Label(new Rect(rect.x + 74, rect.y + 6, rect.width - 80, 22), over ? $"{level.Name}  {status}" : level.Name, small);
        }

        void InfoPanel()
        {
            var rect = new Rect(10, 10, Mathf.Min(560, Screen.width - 230), 170);
            GUILayout.BeginArea(rect, box);
            string where = files.Count > 0 && fileIndex >= 0 ? $"{fileIndex + 1}/{files.Count}" : "예시";
            GUILayout.Label($"{level.Name}  ({where})  {level.Cols}×{level.Rows}" +
                            (level.Seed.HasValue ? $"  seed {level.Seed}" : "") + (level.Difficulty.HasValue ? $"  난이도 {level.Difficulty}" : "") +
                            (borrowedPictures != null ? "  그림: 씬에 배치한 맵" : level.HasPictures ? "  그림 있음" : "  그림 없음(단색)"), label);
            if (arcade != null)
                GUILayout.Label($"Mario AI 조작  {arcade.Ticks / (float)ArcadeSim.TicksPerSecond:0.0}초  점프 {arcade.Jumps}  동전 {arcade.Coins}  밟은 적 {arcade.Stomps}  블록 침 {arcade.ItemHits}" +
                                $"  적: {(enemiesHurt ? "움직이고 해로움" : "멈춰 있고 지나감(생성기 규칙)")}", small);
            else
                GUILayout.Label($"칸 단위 규칙 조작  이동 {sim.MoveLog.Count}  점프 {sim.Jumps}  동전 {sim.Coins}  밟은 적 {sim.Stomps}  블록 침 {sim.ItemHits}" +
                                $"  적: {(enemiesHurt ? "해로움" : "지나감(생성기 규칙)")}" + (sim.RuleViolations > 0 ? $"  규칙 위반 {sim.RuleViolations}" : ""), small);
            GUILayout.Label(status, label);
            GUILayout.Label("R 다시  N/B 다음·이전 맵  M 조작 방식  H 창 접기  1 경로 재생  2 탐색 봇  3 노이즈 봇  4 분석  5 그림 비교  E 적 규칙  F 깃발  G 경로  T 발자국", small);
            GUILayout.EndArea();
            if (GUI.Button(new Rect(rect.xMax - 30, rect.y + 4, 26, 20), new GUIContent("–", "설명창 접기 (H)"), button)) SetPanels(false, menuOpen);
        }

        void MenuPanel()
        {
            var rect = new Rect(Screen.width - 210, 10, 200, 430);
            GUILayout.BeginArea(rect, box);
            GUILayout.BeginHorizontal();
            GUILayout.Label("메뉴", label);
            if (GUILayout.Button(new GUIContent("–", "메뉴 접기 (H)"), button, GUILayout.Width(26))) SetPanels(infoOpen, false);
            GUILayout.EndHorizontal();
            if (GUILayout.Button("다시 시작 (R)", button)) Restart();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("◀ 이전", button)) LoadFile(fileIndex - 1);
            if (GUILayout.Button("다음 ▶", button)) LoadFile(fileIndex + 1);
            GUILayout.EndHorizontal();
            if (GUILayout.Button("맵 목록 새로 읽기", button)) { RefreshFiles(); LoadFile(Math.Max(0, fileIndex)); }
#if UNITY_EDITOR
            if (GUILayout.Button("맵 파일 열기…", button))
            {
                string path = UnityEditor.EditorUtility.OpenFilePanelWithFilters("Sturgeon 맵", MapsPath, new[] { "Sturgeon 맵", "json,lvl" });
                if (!string.IsNullOrEmpty(path))
                {
                    if (!files.Contains(path)) files.Add(path);
                    LoadFile(files.IndexOf(path));
                }
            }
#endif
            GUILayout.Space(6);
            if (GUILayout.Button("경로 재생 봇 (1)", button)) StartBot(BotKind.Replay);
            if (GUILayout.Button("탐색 봇 (2)", button)) StartBot(BotKind.Search);
            if (GUILayout.Button($"노이즈 봇 한 판 (3)", button)) StartBot(BotKind.Noisy);
            if (GUILayout.Button($"이 맵 분석 (4)", button)) Analyze();
            if (GUILayout.Button("그림 비교 (5)", button)) CheckPicture(null);
            GUILayout.Space(6);
            bool arcadeToggle = GUILayout.Toggle(arcadeControls, " Mario AI 조작 (M)");
            if (arcadeToggle != arcadeControls) { arcadeControls = arcadeToggle; Restart(); }
            bool hurt = GUILayout.Toggle(enemiesHurt, " 적이 해로움 (E)");
            if (hurt != enemiesHurt) { enemiesHurt = hurt; Restart(); }
            bool markers = GUILayout.Toggle(showMarkers, " 시작·끝 깃발 (F)");
            if (markers != showMarkers) { showMarkers = markers; view.SetMarkersVisible(showMarkers); }
            bool path2 = GUILayout.Toggle(showGeneratorPath, level.GeneratorPath != null ? " 생성기 경로 (G)" : " 최단 경로 (G)");
            if (path2 != showGeneratorPath) { showGeneratorPath = path2; view.ShowGeneratorPath(PathToShow(), showGeneratorPath); }
            bool trail = GUILayout.Toggle(showTrail, " 발자국 (T)");
            if (trail != showTrail) { showTrail = trail; view.SetTrailVisible(showTrail); }
            GUILayout.EndArea();
        }
    }
}
