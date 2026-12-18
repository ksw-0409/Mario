using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SturgeonGame.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SturgeonGame.EditorTools.MapTool
{
    /// <summary>Sturgeon 맵 자동 배치 툴. 맵은 웹 편집기(ai_sturgeon app.py)에서 만들고 "유니티로 보내기"를 누른다.
    /// 이 창은 서버에서 그 맵을 받아 미리 보고, 씬에 Tilemap으로 깔고, 생성기 결과와 같은지 확인한다.</summary>
    public sealed class MapToolWindow : EditorWindow
    {
        const string UrlKey = "Sturgeon.MapTool.Url";
        const string AutoKey = "Sturgeon.MapTool.AutoReceive";
        const string PlaceKey = "Sturgeon.MapTool.PlaceOnReceive";
        const double PollSeconds = 1.5;

        // 서버
        string url;
        bool autoReceive, placeOnReceive, polling, connected;
        double nextPoll;
        string serverNote = "연결 전";

        // 받은 맵
        readonly List<Made> maps = new List<Made>();
        int now = -1, count;
        Made Current => now >= 0 && now < maps.Count ? maps[now] : null;

        // 화면
        string status = "", report = "";
        bool statusBad;
        Texture2D preview;
        Made previewOf;
        float zoom;
        bool showGrid = true, showPath = true;
        Vector2 previewScroll, listScroll;

        // 배치
        readonly MapPlacer.Options placeOptions = new MapPlacer.Options();
        PlacedMap lastPlaced;
        Made lastPlacedMade;

        [MenuItem("Sturgeon/맵 자동 배치 툴", priority = 0)]
        public static void Open()
        {
            var window = GetWindow<MapToolWindow>("Sturgeon 맵 배치");
            window.minSize = new Vector2(720, 480);
            window.Show();
        }

        void OnEnable()
        {
            url = EditorPrefs.GetString(UrlKey, MapServer.DefaultUrl);
            autoReceive = EditorPrefs.GetBool(AutoKey, true);
            placeOnReceive = EditorPrefs.GetBool(PlaceKey, false);
            EditorApplication.update += Tick;
            nextPoll = 0;
        }

        void OnDisable()
        {
            EditorApplication.update -= Tick;
            if (preview != null) DestroyImmediate(preview);
            foreach (var sample in maps.Select(m => m.Sample).Distinct()) sample?.Release();
        }

        void Say(string text, bool bad = false)
        {
            status = text;
            statusBad = bad;
            Repaint();
        }

        // ---- 웹에서 받기

        void Tick()
        {
            if (!autoReceive || polling || EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (EditorApplication.timeSinceStartup < nextPoll) return;
            Receive(false);
        }

        /// <summary>GET /api/unity. 웹에서 새로 보낸 맵이 있으면 목록에 넣는다. 창을 연 뒤 처음 받을 때는 이미 서버에 있던 맵도 받는다.</summary>
        async void Receive(bool byHand)
        {
            if (polling) return;
            polling = true;
            EditorPrefs.SetString(UrlKey, url);
            var reply = await MapServer.Get(url, "/api/unity");
            polling = false;
            nextPoll = EditorApplication.timeSinceStartup + (reply.Ok ? PollSeconds : PollSeconds * 4);    // 서버가 꺼져 있으면 덜 자주 묻는다
            bool wasConnected = connected;
            connected = reply.Ok;
            if (!reply.Ok)
            {
                serverNote = "연결 안 됨";
                if (byHand || wasConnected)
                    Say(reply.Status == 404 ? "서버가 /api/unity를 모릅니다. 유니티로 보내기가 들어간 app.py를 다시 실행해 주세요." : reply.Error, true);
                Repaint();
                return;
            }
            int id = reply.Data.TryGetValue("id", out var value) && value is double number ? (int)number : 0;
            serverNote = id > 0 ? $"연결됨 · 웹에서 보낸 맵 {id}개째" : "연결됨 · 아직 보낸 맵 없음";
            if (!wasConnected && !byHand) Say("서버에 연결했습니다. 웹 편집기에서 맵을 만들고 \"유니티로 보내기\"를 누르세요.");
            if (id == 0)
            {
                if (byHand) Say("아직 웹에서 보낸 맵이 없습니다. 웹 편집기에서 \"유니티로 보내기\"를 눌러 주세요.");
                Repaint();
                return;
            }
            if (maps.Any(m => m.WebId == id))
            {
                if (byHand) Say("새로 보낸 맵이 없습니다. 지금 서버에 있는 맵은 이미 받았습니다.");
                Repaint();
                return;
            }
            try
            {
                var made = Made.FromData(reply.Data, ++count, "웹", maps.LastOrDefault()?.Sample);
                made.WebId = id;
                Add(made);
                Say($"웹에서 {made.Title}을 받았습니다." + (made.HasPictures ? "" : " 그림 없이 만든 맵이라 단색 블록으로 배치합니다."));
                if (placeOnReceive) PlaceCurrent();
            }
            catch (Exception err)
            {
                Say("받은 맵을 읽지 못했습니다: " + err.Message, true);
            }
        }

        void OpenFile()
        {
            string path = EditorUtility.OpenFilePanelWithFilters("맵 JSON 열기", Directory.Exists(MapsFolder) ? MapsFolder : "", new[] { "sturgeon-map JSON", "json", "모든 파일", "*" });
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (!(MiniJson.Parse(File.ReadAllText(path)) is Dictionary<string, object> data)) throw new FormatException("JSON 맨 바깥이 객체가 아닙니다.");
                var made = Made.FromData(data, ++count, Path.GetFileName(path), maps.LastOrDefault()?.Sample);
                Add(made);
                Say($"{made.Title}을 열었습니다.");
            }
            catch (Exception err)
            {
                Say("파일을 읽지 못했습니다: " + err.Message, true);
            }
        }

        void Add(Made made)
        {
            maps.Add(made);
            Show(maps.Count - 1);
        }

        void Show(int index)
        {
            now = index;
            report = "";
            Repaint();
        }

        // ---- 배치, 저장, 검증

        void PlaceCurrent()
        {
            var m = Current;
            if (m == null) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Say("플레이 중에는 배치할 수 없습니다. 플레이를 멈춘 뒤 눌러 주세요.", true); return; }
            try
            {
                var placed = MapPlacer.Place(m, placeOptions);
                lastPlaced = placed.Map;
                lastPlacedMade = m;
                var (bad, text) = MapPlacer.Verify(placed.Map, m);
                Say($"{m.Title}을 씬에 배치했습니다({placed.Map.name}). 새 타일 {placed.NewTiles}개. 확인: {text}", bad != 0);
            }
            catch (Exception err)
            {
                Debug.LogException(err);
                Say("배치하지 못했습니다: " + err.Message, true);
            }
        }

        void VerifyPlaced()
        {
            if (lastPlaced == null || lastPlacedMade == null) { Say("이 창에서 배치한 맵이 씬에 없습니다. 먼저 씬에 배치해 주세요.", true); return; }
            var (bad, text) = MapPlacer.Verify(lastPlaced, lastPlacedMade);
            Say(text, bad != 0);
        }

        static string MapsFolder => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "SturgeonMaps"));

        string SaveCurrent(bool ask)
        {
            var m = Current;
            if (m == null) return null;
            string stem = Path.GetFileNameWithoutExtension(string.IsNullOrEmpty(m.Sample?.Name) ? "map" : m.Sample.Name);
            string name = $"web-{stem}-{(m.WebNumber > 0 ? m.WebNumber : m.Number)}-seed{m.Seed}";
            Directory.CreateDirectory(MapsFolder);
            string path = ask ? EditorUtility.SaveFilePanel("맵 JSON 저장", MapsFolder, name, "json") : Path.Combine(MapsFolder, name + ".json");
            if (string.IsNullOrEmpty(path)) return null;
            File.WriteAllText(path, Made.Pretty(m.ToExport(true)), new UTF8Encoding(false));
            if (m.HasPictures)
            {
                var picture = PictureCheck.Compose(m.ToLevel(), m.Sample.Pictures);
                File.WriteAllBytes(Path.ChangeExtension(path, ".png"), picture.EncodeToPNG());
                DestroyImmediate(picture);
            }
            Say($"저장했습니다: {path}{(m.HasPictures ? " (+ 같은 이름의 PNG)" : "")}");
            return path;
        }

        void PlayInGame()
        {
            string path = SaveCurrent(false);
            if (path == null) return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (!File.Exists(MapPlacer.FullPath(SturgeonMenu.ScenePath))) SturgeonMenu.CreateScene();
            else EditorSceneManager.OpenScene(SturgeonMenu.ScenePath);
            PlayerPrefs.SetString(GameController.StartMapKey, path);
            PlayerPrefs.Save();
            EditorApplication.isPlaying = true;
        }

        void Analyze()
        {
            var m = Current;
            if (m == null) return;
            try
            {
                var level = m.ToLevel();
                var result = Metrics.Analyze(level, 0.15, 100);
                var lines = new List<string>
                {
                    m.Title,
                    $"시작→끝 도달: {(result.ReachableIgnoringEnemies ? "가능" : "불가능")}, 적을 피해서: {(result.ReachableAvoidingEnemies ? "가능" : "불가능")}",
                    $"최단 경로: {result.ShortestMoves}번 이동, 점프 {result.ShortestJumps}번, 경로 위 적 {result.EnemiesOnShortestPath}",
                    result.HasGeneratorPath
                        ? $"생성기 경로: {(result.GeneratorPathLegal ? "규칙에 맞음" : "규칙 위반")}, {result.GeneratorPathMoves}번 이동, 게임 최단 경로와 {(result.GeneratorPathSameAsShortest ? "같음" : "다름")} {result.GeneratorPathNote}"
                        : "생성기 경로: 없음",
                    $"봇: 경로 재생 {Clear(result.Replay)}, 탐색 {Clear(result.Search)}, 적 피하는 탐색 {Clear(result.SearchWithEnemies)}",
                    $"실수 {result.NoiseRate * 100:0}% 봇 {result.Noisy.Trials}판: 클리어율 {result.Noisy.ClearRate * 100:0.#}%"
                        + (result.Noisy.Reasons.Count > 0 ? " (" + string.Join(", ", result.Noisy.Reasons.Select(pair => $"{pair.Key} {pair.Value}")) + ")" : ""),
                    $"구멍 {result.Pits}개({result.GapCells}칸), 막다른 칸 비율 {result.DeadEndShare * 100:0.#}%, 위험한 선택 {result.RiskyChoices}",
                };
                report = string.Join("\n", lines);
                Say("검증했습니다.");
            }
            catch (Exception err)
            {
                Debug.LogException(err);
                Say("검증하지 못했습니다: " + err.Message, true);
            }
        }

        static string Clear(RunResult run) => run == null ? "-" : run.Cleared ? "클리어" : $"실패({run.Reason})";

        // ---- 화면

        void OnGUI()
        {
            DrawServerBar();
            EditorGUILayout.BeginHorizontal();
            DrawList();
            EditorGUILayout.BeginVertical();
            DrawPreviewBar();
            DrawPreview();
            DrawActions();
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.HelpBox(string.IsNullOrEmpty(status) ? "웹 편집기(python app.py)에서 맵을 만들고 \"유니티로 보내기\"를 누르면 여기로 옵니다." : status,
                statusBad ? MessageType.Error : MessageType.Info);
        }

        void DrawServerBar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label("서버", GUILayout.Width(30));
            url = EditorGUILayout.TextField(url, EditorStyles.toolbarTextField, GUILayout.Width(190));
            if (GUILayout.Button("지금 받기", EditorStyles.toolbarButton, GUILayout.Width(64))) Receive(true);
            bool auto = GUILayout.Toggle(autoReceive, new GUIContent("자동으로 받기", $"창이 열려 있는 동안 {PollSeconds}초마다 서버에 새로 보낸 맵이 있는지 묻습니다."), EditorStyles.toolbarButton, GUILayout.Width(84));
            if (auto != autoReceive) { autoReceive = auto; EditorPrefs.SetBool(AutoKey, auto); nextPoll = 0; }
            bool place = GUILayout.Toggle(placeOnReceive, new GUIContent("받으면 바로 배치", "웹에서 보낸 맵을 받자마자 씬에 깝니다."), EditorStyles.toolbarButton, GUILayout.Width(100));
            if (place != placeOnReceive) { placeOnReceive = place; EditorPrefs.SetBool(PlaceKey, place); }
            if (GUILayout.Button("JSON 열기…", EditorStyles.toolbarButton, GUILayout.Width(76))) OpenFile();
            GUILayout.FlexibleSpace();
            var old = GUI.color;
            GUI.color = connected ? new Color(0.5f, 1f, 0.6f) : new Color(1f, 0.7f, 0.6f);
            GUILayout.Label(polling && !connected ? "묻는 중…" : serverNote, EditorStyles.miniLabel);
            GUI.color = old;
            EditorGUILayout.EndHorizontal();
        }

        void DrawList()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(220));
            EditorGUILayout.LabelField("받은 맵", EditorStyles.boldLabel);
            listScroll = EditorGUILayout.BeginScrollView(listScroll, GUILayout.ExpandHeight(true));
            if (maps.Count == 0) EditorGUILayout.LabelField("아직 없습니다.", EditorStyles.wordWrappedMiniLabel);
            for (int i = maps.Count - 1; i >= 0; i--)
            {
                var m = maps[i];
                string label = $"{m.Number}. {m.Source}{(m.WebNumber > 0 ? $" {m.WebNumber}번" : "")}  seed {m.Seed}  {m.Width}×{m.Height}\n{m.Received:HH:mm:ss}{(m == lastPlacedMade && lastPlaced != null ? "  · 씬에 배치됨" : "")}";
                var style = new GUIStyle(i == now ? EditorStyles.helpBox : EditorStyles.label) { wordWrap = true, fontStyle = i == now ? FontStyle.Bold : FontStyle.Normal };
                if (GUILayout.Button(label, style)) Show(i);
            }
            EditorGUILayout.EndScrollView();
            using (new EditorGUI.DisabledScope(Current == null))
                if (GUILayout.Button("이 맵 목록에서 지우기"))
                {
                    maps.RemoveAt(now);
                    Show(Math.Min(now, maps.Count - 1));
                    GUIUtility.ExitGUI();
                }
            EditorGUILayout.EndVertical();
        }

        void DrawPreviewBar()
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(Current?.Title ?? "미리보기", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            showGrid = GUILayout.Toggle(showGrid, "격자", GUILayout.Width(48));
            showPath = GUILayout.Toggle(showPath, "경로", GUILayout.Width(48));
            GUILayout.Label("확대", GUILayout.Width(30));
            zoom = GUILayout.HorizontalSlider(zoom, 0, 48, GUILayout.Width(90));
            GUILayout.Label(zoom < 4 ? "맞춤" : $"{zoom:0}px", GUILayout.Width(40));
            EditorGUILayout.EndHorizontal();
        }

        void DrawPreview()
        {
            var m = Current;
            var area = GUILayoutUtility.GetRect(10, 10, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            EditorGUI.DrawRect(area, new Color(0.16f, 0.17f, 0.2f));
            if (m == null)
            {
                GUI.Label(area, "1. ai_sturgeon 폴더에서 python app.py\n2. 웹 편집기에서 맵을 만들고 \"유니티로 보내기\"\n3. 여기서 확인하고 \"씬에 배치\"",
                    new GUIStyle(EditorStyles.centeredGreyMiniLabel) { wordWrap = true, fontSize = 12 });
                return;
            }
            if (previewOf != m || preview == null) BuildPreview(m);
            float cell = zoom >= 4 ? zoom : Mathf.Clamp(Mathf.Floor((area.width - 16) / m.Width), 4, 48);
            var content = new Rect(0, 0, m.Width * cell, m.Height * cell);
            previewScroll = GUI.BeginScrollView(area, previewScroll, content);
            GUI.DrawTexture(content, preview, ScaleMode.StretchToFill, false);
            Rect CellRect(Cell p) => new Rect(p.C * cell, p.R * cell, cell, cell);
            if (showGrid && cell >= 6)
            {
                var line = new Color(0.13f, 0.19f, 0.31f, 0.18f);
                for (int c = 0; c <= m.Width; c++) EditorGUI.DrawRect(new Rect(c * cell, 0, 1, content.height), line);
                for (int r = 0; r <= m.Height; r++) EditorGUI.DrawRect(new Rect(0, r * cell, content.width, 1), line);
            }
            if (showPath)
                foreach (var p in m.Path)
                    EditorGUI.DrawRect(new Rect((p.C + 0.4f) * cell, (p.R + 0.4f) * cell, Mathf.Max(2, cell * 0.2f), Mathf.Max(2, cell * 0.2f)), new Color(1f, 0.5f, 0f, 0.9f));
            if (m.Path.Count > 0)
            {
                Flag(CellRect(m.Path[0]), new Color(0.1f, 0.7f, 0.3f), "S");
                Flag(CellRect(m.Path[m.Path.Count - 1]), new Color(0.85f, 0.2f, 0.2f), "G");
            }
            GUI.EndScrollView();
        }

        static void Flag(Rect rect, Color color, string text)
        {
            EditorGUI.DrawRect(new Rect(rect.x + rect.width * 0.3f, rect.y + rect.height * 0.1f, Mathf.Max(1, rect.width * 0.08f), rect.height * 0.8f), Color.black);
            EditorGUI.DrawRect(new Rect(rect.x + rect.width * 0.38f, rect.y + rect.height * 0.12f, rect.width * 0.45f, rect.height * 0.35f), color);
            if (rect.width >= 14) GUI.Label(rect, text, new GUIStyle(EditorStyles.whiteMiniLabel) { alignment = TextAnchor.LowerRight });
        }

        void BuildPreview(Made m)
        {
            if (preview != null) DestroyImmediate(preview);
            previewOf = m;
            if (m.HasPictures)
            {
                preview = PictureCheck.Compose(m.ToLevel(), m.Sample.Pictures);
            }
            else
            {
                // 그림 없는 맵: 칸마다 웹 편집기와 같은 색 한 픽셀
                var level = m.ToLevel();
                preview = new Texture2D(m.Width, m.Height, TextureFormat.RGBA32, false);
                var colors = new Dictionary<char, Color>();
                for (int r = 0; r < m.Height; r++)
                    for (int c = 0; c < m.Width; c++)
                    {
                        char text = level.TextAt(r, c);
                        if (!colors.TryGetValue(text, out var color))
                        {
                            var sprite = TileArt.Fallback(text, level.KindOf(text));
                            colors[text] = color = sprite == null ? TileArt.Background : sprite.texture.GetPixel((int)sprite.textureRect.center.x, (int)sprite.textureRect.center.y);
                        }
                        preview.SetPixel(c, m.Height - 1 - r, color);
                    }
                preview.Apply();
            }
            preview.hideFlags = HideFlags.HideAndDontSave;
            preview.filterMode = FilterMode.Point;
        }

        void DrawActions()
        {
            var m = Current;
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(m == null || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                var bold = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold };
                if (GUILayout.Button(new GUIContent("씬에 배치", "열린 씬에 Tilemap으로 깝니다. 그림은 생성기가 고른 그림 그대로, 막힌 칸에는 충돌을 넣습니다."), bold, GUILayout.Height(26))) PlaceCurrent();
                if (GUILayout.Button(new GUIContent("배치 확인", "씬에 깐 그림이 생성기 결과와 칸마다 같은지 픽셀로 비교합니다."), GUILayout.Height(26))) VerifyPlaced();
                if (GUILayout.Button(new GUIContent("검증", "경로, 봇 클리어율 같은 지표를 계산합니다(검증 게임과 같은 규칙)."), GUILayout.Height(26))) Analyze();
                if (GUILayout.Button(new GUIContent("게임에서 해 보기", "JSON으로 저장하고 검증 씬을 열어 이 맵부터 플레이합니다."), GUILayout.Height(26))) PlayInGame();
                if (GUILayout.Button(new GUIContent("JSON 저장…", "sturgeon-map/1 JSON과 같은 이름의 PNG를 저장합니다."), GUILayout.Height(26))) SaveCurrent(true);
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            placeOptions.ReplacePrevious = EditorGUILayout.ToggleLeft(new GUIContent("이전 배치 바꾸기", "씬에 이미 깐 Sturgeon 맵을 지우고 그 자리에 깝니다. 끄면 아래에 하나 더 깝니다."), placeOptions.ReplacePrevious, GUILayout.Width(120));
            placeOptions.Collision = EditorGUILayout.ToggleLeft(new GUIContent("충돌 넣기", "막힌 칸에 TilemapCollider2D를 넣습니다."), placeOptions.Collision, GUILayout.Width(80));
            GUILayout.Label(new GUIContent($"타일 에셋: {placeOptions.AssetFolder}", "샘플 그림을 자른 PNG와 Tile 에셋이 여기에 생깁니다. .gitignore에 들어 있어 Git에는 올라가지 않습니다."), EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(report)) EditorGUILayout.HelpBox(report, MessageType.None);
        }
    }
}
