using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SturgeonGame.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SturgeonGame.EditorTools.MapTool
{
    /// <summary>Sturgeon 맵 자동 배치 툴. ai_sturgeon의 app.py 서버에 붙어서 웹 편집기와 같은 요청으로 맵을 만들고,
    /// 미리보기·구역 선택·잠금·AI 챗으로 고친 뒤 씬에 Tilemap으로 깐다. 검증 게임으로 바로 해 볼 수도 있다.</summary>
    public sealed class MapToolWindow : EditorWindow
    {
        const string UrlKey = "Sturgeon.MapTool.Url";
        const int MaxLocks = 8;
        const float PanelWidth = 340;
        static readonly string[] Hints = { "쉬운 맵 만들어줘", "지금보다 더 어렵게 해줘", "구덩이가 큰 맵으로 해줘", "아이템 5개, 적 3마리로 해줘" };

        // 서버와 샘플
        string url;
        bool connected;
        string aiProblem = "확인 전";
        Sample sample, basic;

        // 조건
        Conditions cond = new Conditions();
        Conditions whole;            // 구역을 고르기 전의 타일 수와 플랫폼 조건(구역을 풀면 되돌린다)
        string madeWith;             // 조건이 방금 만든 맵과 같으면 난수 번호를 올린다
        int[] pick;                  // 고른 구역 [행 시작, 열 시작, 행 끝, 열 끝] (0부터, 끝은 포함 안 함)

        // 만든 맵
        readonly List<Made> maps = new List<Made>();
        int now = -1, madeCount;
        Made Current => now >= 0 && now < maps.Count ? maps[now] : null;
        List<int[]> Locks => Current?.Locks ?? new List<int[]>();

        // 상태
        bool making, thinking;
        DateTime began;
        string status = "", lastError;
        bool statusBad;
        string report = "";

        // AI 챗
        sealed class Line
        {
            public string Kind, Text;           // me, ai, bad
            public List<string> Changes;
            public Conditions Before;
            public int[] BeforePick;
            public List<int[]> BeforeLocks;
            public Made BeforeMap;
            public string Result;
        }
        readonly List<Line> log = new List<Line>();
        readonly List<Dictionary<string, object>> talk = new List<Dictionary<string, object>>();
        string message = "";
        Vector2 chatScroll;

        // 미리보기
        Texture2D preview;
        Made previewOf;
        float zoom = 0;
        bool showGrid = true, showPath = true;
        Vector2 previewScroll, panelScroll;
        Vector2Int? dragFrom, dragTo;
        int tab;

        // 배치
        MapPlacer.Options placeOptions = new MapPlacer.Options();
        PlacedMap lastPlaced;
        Made lastPlacedMade;

        [MenuItem("Sturgeon/맵 자동 배치 툴", priority = 0)]
        public static void Open()
        {
            var window = GetWindow<MapToolWindow>("Sturgeon 맵 배치");
            window.minSize = new Vector2(860, 560);
            window.Show();
        }

        void OnEnable()
        {
            url = EditorPrefs.GetString(UrlKey, MapServer.DefaultUrl);
            EditorApplication.update += Tick;
            if (sample == null) Connect();
        }

        void OnDisable()
        {
            EditorApplication.update -= Tick;
            if (preview != null) DestroyImmediate(preview);
            sample?.Release();
            if (basic != sample) basic?.Release();
        }

        void Tick()
        {
            if (making || thinking) Repaint();     // 걸린 시간을 보여 준다
        }

        void Say(string text, bool bad = false)
        {
            status = text;
            statusBad = bad;
            Repaint();
        }

        // ---- 서버

        async void Connect()
        {
            if (making) return;
            Say("서버에 연결하는 중입니다.");
            EditorPrefs.SetString(UrlKey, url);
            var found = await MapServer.Get(url, "/api/basic");
            connected = found.Ok || found.Status > 0;
            if (!found.Ok) { Say(found.Error, true); return; }
            if (found.Data.TryGetValue("error", out var error) && error is string problem)
                Say(problem, true);
            else
            {
                try
                {
                    var next = Sample.FromServer(found.Data);
                    if (basic != null && basic != sample) basic.Release();
                    basic = next;
                    if (sample == null) UseSample(basic, false);
                    Say("준비됐습니다. 맵 만들기를 누르거나 AI 챗에 원하는 맵을 말해 주세요.");
                }
                catch (Exception err) { Say("샘플을 읽지 못했습니다: " + err.Message, true); }
            }
            var ai = await MapServer.Get(url, "/api/ai");
            aiProblem = ai.Ok ? (ai.Data.TryGetValue("problem", out var p) ? p as string : null) : ai.Error;
            Repaint();
        }

        async void PickSampleFiles()
        {
            string image = EditorUtility.OpenFilePanelWithFilters("샘플 맵 이미지", "", new[] { "이미지", "png,jpg,jpeg", "모든 파일", "*" });
            if (string.IsNullOrEmpty(image)) return;
            string folder = Path.GetDirectoryName(image);
            string guess = Path.Combine(folder, Path.GetFileNameWithoutExtension(image) + ".lvl");
            string level = File.Exists(guess) && EditorUtility.DisplayDialog("lvl 파일", $"같은 이름의 lvl을 쓸까요?\n{Path.GetFileName(guess)}", "쓰기", "다른 파일 고르기")
                ? guess
                : EditorUtility.OpenFilePanelWithFilters("같은 맵의 lvl", folder, new[] { "lvl", "lvl,txt", "모든 파일", "*" });
            if (string.IsNullOrEmpty(level)) return;
            Say("이미지와 lvl을 겹쳐 보는 중입니다.");
            var body = new Dictionary<string, object> { ["image"] = Convert.ToBase64String(File.ReadAllBytes(image)), ["level"] = File.ReadAllText(level) };
            var found = await MapServer.Post(url, "/api/sample", body);
            if (!found.Ok) { Say(found.Error, true); return; }
            try { UseSample(Sample.FromServer(found.Data, Path.GetFileName(image), Path.GetFileName(level)), true); }
            catch (Exception err) { Say("샘플을 읽지 못했습니다: " + err.Message, true); }
        }

        void UseSample(Sample next, bool make)
        {
            if (sample != null && sample != basic && sample != next && !maps.Any(m => m.Sample == sample)) sample.Release();
            sample = next;
            SetPick(null);
            cond.want.Clear();
            Say($"샘플: {sample.Name} ({sample.Texts.Count}행, 타일 그림 {sample.Tileset.Count}개)");
            if (make) Make();
        }

        // ---- 맵 만들기 (web/index.html make()와 같은 요청)

        string ConditionsKey() => MiniJson.Serialize(new List<object> { Params(), cond.seed, sample?.ImageFile, sample?.LevelFile });

        void MakeButton()
        {
            if (ConditionsKey() == madeWith) cond.seed = Math.Max(1, cond.seed) + 1;
            Make();
        }

        async Task<bool> MakeAsync(bool keep = false)
        {
            if (making) return false;
            if (sample == null) { Say("먼저 서버에 연결해 샘플을 불러와 주세요.", true); return false; }
            making = true;
            began = DateTime.Now;
            var used = sample;
            var request = Made.GenerateRequest(cond, used, Current, pick, keep);
            var asked = cond.Clone();
            if (request["cols"] is int width) asked.cols = width;
            var reply = await MapServer.Post(url, "/api/generate", request);
            making = false;
            if (!reply.Ok)
            {
                lastError = reply.Error;
                Say(reply.Error, true);
                return false;
            }
            try
            {
                var made = Made.FromServer(reply.Data, used, asked, ++madeCount);
                made.Seconds = reply.Seconds;
                maps.Add(made);
                Show(maps.Count - 1, true);
                madeWith = ConditionsKey();
                lastError = null;
                var text = new StringBuilder($"{reply.Seconds:0.0}초 만에 {made.Number}번 맵을 만들었습니다.");
                if (made.PlatformProblems[0] > 0) text.Append($" 플랫폼 크기가 안 맞는 곳이 {made.PlatformProblems[0]}곳 있습니다.");
                if (made.PlatformProblems[1] > 0) text.Append($" 플랫폼 간격이 안 맞는 곳이 {made.PlatformProblems[1]}곳 있습니다.");
                if (made.Outside > 0) text.Append($" 경계가 이어지게 구역 밖 {made.Outside}칸도 바꿨습니다.");
                if (made.Locks.Count > 0) text.Append($" 잠근 {made.Locks.Count}곳은 그대로 두었습니다.");
                if (made.FreeHeights) text.Append(" 고른 구역이 샘플의 블록 높이와 달라서, 요청한 타일은 높이를 맞추지 않았습니다.");
                Say(text.ToString());
                return true;
            }
            catch (Exception err)
            {
                lastError = "서버 답을 읽지 못했습니다: " + err.Message;
                Say(lastError, true);
                return false;
            }
        }

        async void Make(bool keep = false) => await MakeAsync(keep);

        void Show(int index, bool keepPick = false)
        {
            now = index;
            if (!keepPick) SetPick(null);
            report = "";
            Repaint();
        }

        // ---- 구역과 잠금

        void SetPick(int[] next)
        {
            if (Same(next, pick)) return;
            if (pick == null) whole = cond.Clone();
            pick = next;
            cond.want.Clear();
            if (next != null)
            {
                foreach (string id in new[] { "min", "max", "gap", "far" }) cond.rule[id] = 0;
            }
            else if (whole != null)
            {
                cond.want = new Dictionary<string, int>(whole.want);
                cond.rule = new Dictionary<string, int>(whole.rule);
            }
        }

        static bool Same(int[] a, int[] b) => a == null ? b == null : b != null && a.SequenceEqual(b);

        bool IsTall(int[] box) => box[0] == 0 && (Current == null || box[2] == Current.Height);

        string BoxName(int[] box) => IsTall(box) ? $"{box[1] + 1}~{box[3]}열" : $"{box[1] + 1}~{box[3]}열 {box[0] + 1}~{box[2]}행";

        List<object> ToSection(int[] box) => IsTall(box)
            ? new List<object> { box[1] + 1, box[3] }
            : new List<object> { box[1] + 1, box[3], box[0] + 1, box[2] };

        int[] FromSection(List<object> section)
        {
            var m = Current;
            if (m == null || section == null || (section.Count != 2 && section.Count != 4) || section.Any(v => !(v is double))) return null;
            int c0 = (int)(double)section[0], c1 = (int)(double)section[1];
            int r0 = section.Count == 4 ? (int)(double)section[2] : 1, r1 = section.Count == 4 ? (int)(double)section[3] : m.Height;
            var box = new[] { r0 - 1, c0 - 1, Math.Min(r1, m.Height), Math.Min(c1, m.Width) };
            return box[0] >= 0 && box[1] >= 0 && box[0] < box[2] && box[1] < box[3] ? box : null;
        }

        void LockPick()
        {
            if (making || pick == null || Current == null || Locks.Count >= MaxLocks) return;
            string name = BoxName(pick);
            Current.Locks.Add(pick);
            SetPick(null);
            Say($"{name}을 잠갔습니다. 이제 맵 만들기를 누르면 잠근 곳은 그대로 두고 나머지만 다시 만듭니다.");
        }

        // ---- AI 챗 (web/index.html ask()와 같은 상태를 보낸다)

        Dictionary<string, object> Params()
        {
            var values = new Dictionary<string, object>
            {
                ["cols"] = cond.cols,
                ["safeStart"] = cond.safeStart,
                ["keepHeight"] = cond.keepHeight,
                ["section"] = pick != null ? ToSection(pick) : null,
                ["locks"] = Locks.Select(box => (object)ToSection(box)).ToList(),
            };
            foreach (var control in Control.All) values[control.Id] = cond.want.TryGetValue(control.Id, out var v) ? (object)v : null;
            foreach (var rule in Rule.All) values[rule.AiName] = cond.Rule(rule.Id);
            return values;
        }

        void SetParams(Dictionary<string, object> next)
        {
            int width = Current?.Width ?? cond.cols;
            if (next.ContainsKey("section") && Current != null) SetPick(next["section"] is List<object> section ? FromSection(section) : null);
            if (next.ContainsKey("locks") && Current != null)
            {
                Current.Locks.Clear();
                if (next["locks"] is List<object> list)
                    Current.Locks.AddRange(list.OfType<List<object>>().Select(FromSection).Where(box => box != null).Take(MaxLocks));
            }
            if (next.TryGetValue("cols", out var cols) && cols is double c) cond.cols = pick != null || Locks.Count > 0 ? width : (int)c;
            foreach (var control in Control.All)
            {
                if (!next.TryGetValue(control.Id, out var value)) continue;
                if (value is double number) cond.want[control.Id] = (int)number;
                else cond.want.Remove(control.Id);
            }
            string lowOnly = null;
            foreach (var rule in Rule.All)
            {
                if (!next.TryGetValue(rule.AiName, out var value) || !(value is double number)) continue;
                cond.rule[rule.Id] = (int)number;
                if (rule.Id == "min" && !next.ContainsKey("platformMax")) lowOnly = "min";
                if (rule.Id == "gap" && !next.ContainsKey("platformGapMax")) lowOnly = "gap";
            }
            cond.FixPairs(lowOnly);
            if (next.TryGetValue("safeStart", out var safe) && safe is double s) cond.safeStart = (int)s;
            if (next.TryGetValue("keepHeight", out var keepHeight) && keepHeight is bool k) cond.keepHeight = k;
        }

        static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            ["cols"] = "맵 길이", ["platformMin"] = "플랫폼 최소 크기", ["platformMax"] = "플랫폼 최대 크기", ["platformGap"] = "플랫폼 최소 간격",
            ["platformGapMax"] = "플랫폼 최대 간격", ["maxStep"] = "높이 차 제한", ["safeStart"] = "시작 안전 구역", ["keepHeight"] = "샘플 높이 지키기",
            ["section"] = "적용 구역", ["locks"] = "잠근 구간",
        };

        static string NameOf(string key) => Names.TryGetValue(key, out var name) ? name : Control.All.FirstOrDefault(c => c.Id == key)?.Name ?? key;

        static string Show1(string key, object value)
        {
            string Area(List<object> one) => $"{one[0]}~{one[1]}열" + (one.Count > 2 ? $" {one[2]}~{one[3]}행" : "");
            switch (key)
            {
                case "section": return value is List<object> section ? Area(section) : "맵 전체";
                case "locks": return value is List<object> list && list.Count > 0 ? string.Join(", ", list.OfType<List<object>>().Select(Area)) : "없음";
                case "keepHeight": return value is bool on && on ? "켬" : "끔";
                case "cols": return $"{value}열";
            }
            var control = Control.All.FirstOrDefault(c => c.Id == key);
            if (control != null) return value == null ? "자동" : Convert.ToInt32(value) > 0 ? $"{value}{control.Unit}" : "없음";
            return value is int n && n > 0 ? $"{n}칸" : "끔";
        }

        async void Ask(string text, bool retry = false)
        {
            if (thinking || making) return;
            if (sample == null) { log.Add(new Line { Kind = "bad", Text = "먼저 서버에 연결해 샘플을 불러와 주세요." }); return; }
            thinking = true;
            began = DateTime.Now;
            if (!retry) log.Add(new Line { Kind = "me", Text = text });
            var wait = new Line { Kind = "ai", Text = "생각하는 중입니다." };
            log.Add(wait);
            chatScroll.y = float.MaxValue;
            var m = Current;
            var state = new Dictionary<string, object>
            {
                ["파라미터"] = Params(),
                ["마지막_실패"] = lastError,
                ["쓸_수_있는_타일"] = Control.All.Where(c => c.AvailableIn(sample)).Select(c => (object)c.Name).ToList(),
                ["적이_공중에도_나옴"] = sample.EnemiesInAir(),
                ["지금_타일_수"] = m == null ? null : Control.All.ToDictionary(c => c.Name, c => (object)c.Count(Part(m.Tiles))),
                ["지금_맵"] = m == null ? null : new Dictionary<string, object>
                {
                    ["가로"] = m.Width, ["세로"] = m.Height,
                    ["기호"] = "- 빈칸, X 땅, S 벽돌, Q 아이템, <>[] 파이프, E 적, { 시작, } 끝",
                    ["타일"] = m.Tiles,
                },
            };
            var reply = await MapServer.Post(url, "/api/chat", new Dictionary<string, object> { ["message"] = text, ["state"] = state, ["history"] = talk.Cast<object>().ToList() });
            thinking = false;
            if (!reply.Ok)
            {
                wait.Kind = "bad";
                wait.Text = reply.Error;
                Repaint();
                return;
            }
            var answer = reply.Data;
            string said = answer.TryGetValue("reply", out var r) ? r as string ?? "" : "";
            var set = answer.TryGetValue("set", out var s) ? s as Dictionary<string, object> ?? new Dictionary<string, object>() : new Dictionary<string, object>();
            bool make = answer.TryGetValue("make", out var mk) && mk is bool yes && yes;
            bool keepAsked = answer.TryGetValue("keep", out var kp) && kp is bool keep && keep;
            talk.Add(new Dictionary<string, object> { ["role"] = "user", ["text"] = text });
            talk.Add(new Dictionary<string, object> { ["role"] = "ai", ["text"] = $"{said} (바꾼 값: {MiniJson.Serialize(set)})" });
            wait.Text = string.IsNullOrEmpty(said) ? "파라미터를 바꿨습니다." : said;

            var before = Params();
            wait.Before = cond.Clone();
            wait.BeforePick = pick;
            wait.BeforeLocks = Locks.Select(box => (int[])box.Clone()).ToList();
            wait.BeforeMap = Current;
            SetParams(set);
            var after = Params();
            wait.Changes = Names.Keys.Concat(Control.All.Select(c => c.Id))
                .Where(key => MiniJson.Serialize(before[key]) != MiniJson.Serialize(after[key]))
                .Select(key => $"{NameOf(key)}: {Show1(key, Normalize(before[key]))} → {Show1(key, Normalize(after[key]))}")
                .ToList();
            chatScroll.y = float.MaxValue;
            Repaint();
            if (!make) return;
            if (wait.Changes.Count == 0) cond.seed = Math.Max(1, cond.seed) + 1;     // 같은 조건이면 다른 맵
            var old = Current;
            bool keepMap = keepAsked && wait.Changes.Count > 0;
            if (await MakeAsync(keepMap))
            {
                var fresh = Current;
                wait.Result = (keepMap ? "지금 맵을 고쳤습니다: " : "새로 만들었습니다: ") + string.Join(", ", Control.All.Where(c => c.AvailableIn(sample)).Select(c =>
                {
                    int a = old != null ? c.Count(old.Tiles) : 0, b = c.Count(fresh.Tiles);
                    return $"{c.Name} {(old != null && a != b ? a + "→" : "")}{b}{c.Unit}";
                }));
                Repaint();
                return;
            }
            log.Add(new Line { Kind = "bad", Text = "맵을 만들지 못했습니다. " + lastError });
            if (!retry) Ask($"맵 만들기 실패: {lastError} 조건을 완화해서 다시 만들어줘.", true);     // 한 번만 스스로 고쳐 본다
        }

        /// <summary>MiniJson과 Params()의 값 모양을 맞춘다(int와 double, int 목록).</summary>
        static object Normalize(object value) => value is List<object> list ? list.Select(Normalize).ToList() : value;

        IList<string> Part(IList<string> tiles) => pick == null ? tiles : tiles.Select((row, r) => new string(row.Select((text, c) =>
            r >= pick[0] && r < pick[2] && c >= pick[1] && c < pick[3] ? text : ' ').ToArray())).ToList();

        void UndoChat(Line line)
        {
            if (making || thinking) return;
            if (line.BeforeMap != null && maps.Contains(line.BeforeMap)) Show(maps.IndexOf(line.BeforeMap), true);
            cond = line.Before.Clone();
            pick = line.BeforePick;
            if (Current != null) { Current.Locks.Clear(); Current.Locks.AddRange(line.BeforeLocks); }
            line.Changes = null;
            talk.Add(new Dictionary<string, object> { ["role"] = "user", ["text"] = "방금 바꾼 값을 되돌렸다." });
        }

        // ---- 배치, 저장, 검증

        void PlaceCurrent()
        {
            var m = Current;
            if (m == null) return;
            try
            {
                var placed = MapPlacer.Place(m, placeOptions);
                lastPlaced = placed.Map;
                lastPlacedMade = m;
                var (bad, text) = MapPlacer.Verify(placed.Map, m);
                Say($"{m.Number}번 맵을 씬에 배치했습니다({placed.Map.name}). 새 타일 {placed.NewTiles}개, 타일 폴더 {placed.TileFolder}. 확인: {text}", bad != 0);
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
            string name = $"unity-{Path.GetFileNameWithoutExtension(m.Sample?.LevelFile ?? "map")}-{m.Number}-seed{m.Seed}";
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
                    $"{m.Number}번 맵 {level.Cols}×{level.Rows}, seed {m.Seed}",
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
            EditorGUILayout.BeginVertical(GUILayout.Width(PanelWidth));
            tab = GUILayout.Toolbar(tab, new[] { "조건", "AI 챗" + (aiProblem == null ? "" : " (!)") });
            if (tab == 0) DrawConditions(); else DrawChat();
            EditorGUILayout.EndVertical();
            EditorGUILayout.BeginVertical();
            DrawHistory();
            DrawPreview();
            DrawActions();
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
            DrawStatus();
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape && pick != null && !making && !thinking)
            {
                SetPick(null);
                Event.current.Use();
            }
        }

        void DrawServerBar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label("서버", GUILayout.Width(30));
            url = EditorGUILayout.TextField(url, EditorStyles.toolbarTextField, GUILayout.Width(200));
            using (new EditorGUI.DisabledScope(making))
            {
                if (GUILayout.Button(connected ? "다시 연결" : "연결", EditorStyles.toolbarButton, GUILayout.Width(70))) Connect();
                if (GUILayout.Button("샘플: " + (sample?.Name ?? "없음"), EditorStyles.toolbarDropDown, GUILayout.MaxWidth(260)))
                {
                    var menu = new GenericMenu();
                    if (basic != null) menu.AddItem(new GUIContent($"기본 샘플 ({basic.Name})"), sample == basic, () => UseSample(basic, false));
                    else menu.AddDisabledItem(new GUIContent("기본 샘플 (서버에 연결하면 생깁니다)"));
                    menu.AddItem(new GUIContent("이미지와 lvl 파일로 고르기…"), false, PickSampleFiles);
                    menu.ShowAsContext();
                }
            }
            GUILayout.FlexibleSpace();
            GUILayout.Label(sample == null ? "서버: ai_sturgeon 폴더에서 python app.py" : $"타일 그림 {sample.Tileset.Count}개, {sample.Size}px", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
        }

        void DrawConditions()
        {
            panelScroll = EditorGUILayout.BeginScrollView(panelScroll);
            using (new EditorGUI.DisabledScope(making))
            {
                EditorGUILayout.LabelField("맵", EditorStyles.boldLabel);
                using (new EditorGUI.DisabledScope(pick != null || Locks.Count > 0))
                    cond.cols = EditorGUILayout.IntSlider(new GUIContent("맵 길이(열)", "16~64열. 구역을 골랐거나 잠근 구간이 있으면 지금 맵 길이를 쓴다."), cond.cols, 16, 64);
                cond.seed = Math.Max(1, EditorGUILayout.IntField(new GUIContent("난수 번호", "번호와 조건이 같으면 보통 같은 맵이 나온다. 조건을 안 바꾸고 다시 만들면 1씩 올라간다."), cond.seed));

                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField("타일 수", EditorStyles.boldLabel);
                EditorGUILayout.LabelField(pick != null ? $"선택한 {BoxName(pick)}에만 적용합니다." : "맵 전체에 적용합니다. 미리보기를 끌면 고칠 구역을 고를 수 있습니다.", EditorStyles.wordWrappedMiniLabel);
                foreach (var control in Control.All)
                {
                    if (!control.AvailableIn(sample)) continue;
                    if (control.Id == "gap" && pick != null && Current != null && pick[2] != Current.Height) continue;    // 구멍은 맨 아래 줄
                    EditorGUILayout.BeginHorizontal();
                    bool auto = !cond.want.TryGetValue(control.Id, out int value);
                    string count = Current != null ? $"지금 {control.Count(Part(Current.Tiles))}{control.Unit}" : "";
                    GUILayout.Label(new GUIContent(control.Name, count), GUILayout.Width(70));
                    bool nextAuto = GUILayout.Toggle(auto, "자동", GUILayout.Width(48));
                    using (new EditorGUI.DisabledScope(nextAuto))
                        value = EditorGUILayout.IntSlider(auto ? 0 : value, 0, control.Max);
                    GUILayout.Label(count, EditorStyles.miniLabel, GUILayout.Width(56));
                    EditorGUILayout.EndHorizontal();
                    if (nextAuto) cond.want.Remove(control.Id); else cond.want[control.Id] = value;
                }

                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField("플랫폼 (0이면 끔)", EditorStyles.boldLabel);
                foreach (var rule in Rule.All)
                {
                    int old = cond.Rule(rule.Id);
                    int value = EditorGUILayout.IntSlider(new GUIContent(rule.Name, rule.Help), old, 0, rule.Max);
                    if (value == 1 && rule.Id != "step") value = old == 0 ? rule.From : 0;     // 1칸은 제한 없음과 같다
                    if (value != old) { cond.rule[rule.Id] = value; cond.FixPairs(rule.Id); }
                }
                cond.keepHeight = EditorGUILayout.ToggleLeft(new GUIContent("샘플 높이 지키기", "블록을 학습한 맵과 같은 높이에만 놓는다."), cond.keepHeight);
                cond.safeStart = EditorGUILayout.IntSlider(new GUIContent("시작 안전 구역", "시작에서 이 칸 수 안에는 구멍과 적이 없다. 0이면 끔."), cond.safeStart, 0, 16);

                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField("잠근 구간", EditorStyles.boldLabel);
                EditorGUILayout.LabelField(Locks.Count > 0
                    ? "잠근 칸은 그대로 두고 나머지만 다시 만듭니다. 타일 수는 잠근 칸까지 포함한 맵 전체의 수입니다."
                    : "미리보기에서 마음에 드는 곳을 끌어 고르고 \"이 구역 잠그기\"를 누르면, 그곳은 그대로 두고 나머지만 다시 만들 수 있습니다.", EditorStyles.wordWrappedMiniLabel);
                for (int i = 0; i < Locks.Count; i++)
                {
                    EditorGUILayout.BeginHorizontal();
                    GUILayout.Label(BoxName(Locks[i]));
                    if (GUILayout.Button("풀기", GUILayout.Width(50))) { Current.Locks.RemoveAt(i); GUIUtility.ExitGUI(); }
                    EditorGUILayout.EndHorizontal();
                }
            }
            EditorGUILayout.EndScrollView();
        }

        void DrawChat()
        {
            if (aiProblem != null)
            {
                EditorGUILayout.HelpBox(aiProblem == "확인 전" ? "서버에 연결하면 AI 챗을 쓸 수 있는지 확인합니다." : aiProblem, MessageType.Warning);
                if (GUILayout.Button("다시 확인")) Connect();
            }
            EditorGUILayout.LabelField(pick != null ? $"선택한 {BoxName(pick)}에 적용합니다." : "맵 전체에 적용합니다. 미리보기를 끌면 고칠 구역을 고를 수 있습니다.", EditorStyles.wordWrappedMiniLabel);
            chatScroll = EditorGUILayout.BeginScrollView(chatScroll, GUILayout.ExpandHeight(true));
            if (log.Count == 0)
            {
                EditorGUILayout.LabelField("원하는 맵을 말하면 AI가 파라미터를 바꾸고 맵을 만듭니다.", EditorStyles.wordWrappedMiniLabel);
                foreach (string hint in Hints)
                    using (new EditorGUI.DisabledScope(thinking || making || aiProblem != null))
                        if (GUILayout.Button(hint)) Ask(hint);
            }
            foreach (var line in log.ToList())
            {
                var style = new GUIStyle(EditorStyles.helpBox) { wordWrap = true, fontSize = 12, richText = false };
                if (line.Kind == "me") style.alignment = TextAnchor.MiddleRight;
                string text = line.Kind == "me" ? line.Text : line.Kind == "bad" ? "⚠ " + line.Text : line.Text;
                if (line == log.LastOrDefault() && thinking) text += $" {(DateTime.Now - began).TotalSeconds:0}초";
                GUILayout.Label(text, style);
                if (line.Changes != null && line.Changes.Count > 0)
                {
                    foreach (string change in line.Changes) EditorGUILayout.LabelField("  • " + change, EditorStyles.wordWrappedMiniLabel);
                    using (new EditorGUI.DisabledScope(making || thinking))
                        if (GUILayout.Button("되돌리기", GUILayout.Width(80))) UndoChat(line);
                }
                if (line.Result != null) EditorGUILayout.LabelField(line.Result, EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.EndScrollView();
            EditorGUILayout.BeginHorizontal();
            GUI.SetNextControlName("chat");
            message = EditorGUILayout.TextField(message);
            bool enter = Event.current.type == EventType.KeyDown && (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter)
                         && GUI.GetNameOfFocusedControl() == "chat";
            using (new EditorGUI.DisabledScope(thinking || making || string.IsNullOrWhiteSpace(message)))
                if (GUILayout.Button("보내기", GUILayout.Width(60)) || (enter && !thinking && !making && !string.IsNullOrWhiteSpace(message)))
                {
                    string text = message.Trim();
                    message = "";
                    GUI.FocusControl(null);
                    Ask(text);
                }
            EditorGUILayout.EndHorizontal();
        }

        void DrawHistory()
        {
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(making || maps.Count == 0))
            {
                if (GUILayout.Button("◀", GUILayout.Width(28)) && now > 0) Show(now - 1);
                GUILayout.Label(Current == null ? "아직 만든 맵이 없습니다" : $"{Current.Number}번 맵  ({now + 1}/{maps.Count})  seed {Current.Seed}, {Current.Width}×{Current.Height}", GUILayout.MinWidth(180));
                if (GUILayout.Button("▶", GUILayout.Width(28)) && now < maps.Count - 1) Show(now + 1);
                if (GUILayout.Button("삭제", GUILayout.Width(44)) && Current != null)
                {
                    maps.RemoveAt(now);
                    Show(Math.Min(now, maps.Count - 1));
                    GUIUtility.ExitGUI();
                }
            }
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
                GUI.Label(area, making ? "맵을 만드는 중입니다…" : "서버에 연결한 뒤 \"맵 만들기\"를 누르거나 AI 챗에 원하는 맵을 말해 주세요.",
                    new GUIStyle(EditorStyles.centeredGreyMiniLabel) { wordWrap = true });
                return;
            }
            if (previewOf != m || preview == null) BuildPreview(m);
            float cell = zoom >= 4 ? zoom : Mathf.Clamp(Mathf.Floor((area.width - 16) / m.Width), 4, 48);
            var content = new Rect(0, 0, m.Width * cell, m.Height * cell);
            previewScroll = GUI.BeginScrollView(area, previewScroll, content);
            GUI.DrawTexture(content, preview, ScaleMode.StretchToFill, false);
            Rect CellRect(int r, int c, int r1, int c1) => new Rect(c * cell, r * cell, (c1 - c) * cell, (r1 - r) * cell);

            if (showGrid && cell >= 6)
            {
                var line = new Color(0.13f, 0.19f, 0.31f, 0.18f);
                for (int c = 0; c <= m.Width; c++) EditorGUI.DrawRect(new Rect(c * cell, 0, 1, content.height), line);
                for (int r = 0; r <= m.Height; r++) EditorGUI.DrawRect(new Rect(0, r * cell, content.width, 1), line);
            }
            if (showPath && m.Path.Count > 0)
                foreach (var p in m.Path)
                    EditorGUI.DrawRect(new Rect((p.C + 0.4f) * cell, (p.R + 0.4f) * cell, Mathf.Max(2, cell * 0.2f), Mathf.Max(2, cell * 0.2f)), new Color(1f, 0.5f, 0f, 0.9f));
            if (m.Path.Count > 0)
            {
                Flag(CellRect(m.Path[0].R, m.Path[0].C, m.Path[0].R + 1, m.Path[0].C + 1), new Color(0.1f, 0.7f, 0.3f), "S");
                var goal = m.Path[m.Path.Count - 1];
                Flag(CellRect(goal.R, goal.C, goal.R + 1, goal.C + 1), new Color(0.85f, 0.2f, 0.2f), "G");
            }
            foreach (var box in m.Locks) Box(CellRect(box[0], box[1], box[2], box[3]), new Color(1f, 0.8f, 0.1f), "잠금");
            int[] shown = dragFrom.HasValue && dragTo.HasValue ? Range(dragFrom.Value, dragTo.Value) : pick;
            if (shown != null) Box(CellRect(shown[0], shown[1], shown[2], shown[3]), new Color(0.2f, 0.5f, 1f), BoxName(shown));

            // 끌어서 구역 고르기
            var e = Event.current;
            if (!making && !thinking)
            {
                Vector2Int At(Vector2 mouse) => new Vector2Int(Mathf.Clamp((int)(mouse.y / cell), 0, m.Height - 1), Mathf.Clamp((int)(mouse.x / cell), 0, m.Width - 1));
                if (e.type == EventType.MouseDown && e.button == 0 && content.Contains(e.mousePosition))
                {
                    dragFrom = dragTo = At(e.mousePosition);
                    e.Use();
                }
                else if (e.type == EventType.MouseDrag && dragFrom.HasValue)
                {
                    dragTo = At(e.mousePosition);
                    e.Use();
                }
                else if (e.type == EventType.MouseUp && dragFrom.HasValue)
                {
                    var box = Range(dragFrom.Value, dragTo ?? dragFrom.Value);
                    dragFrom = dragTo = null;
                    SetPick((box[2] - box[0]) * (box[3] - box[1]) > 1 ? box : null);     // 그냥 누르면 선택 해제
                    e.Use();
                }
            }
            GUI.EndScrollView();
        }

        static int[] Range(Vector2Int a, Vector2Int b) =>
            new[] { Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Max(a.x, b.x) + 1, Math.Max(a.y, b.y) + 1 };

        static void Box(Rect rect, Color color, string label)
        {
            EditorGUI.DrawRect(rect, new Color(color.r, color.g, color.b, 0.18f));
            var edge = new Color(color.r, color.g, color.b, 0.95f);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 2), edge);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 2, rect.width, 2), edge);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, 2, rect.height), edge);
            EditorGUI.DrawRect(new Rect(rect.xMax - 2, rect.y, 2, rect.height), edge);
            GUI.Label(new Rect(rect.x + 3, rect.y + 2, 200, 16), label, EditorStyles.whiteMiniLabel);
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
                preview = new Texture2D(m.Width, m.Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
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
            using (new EditorGUI.DisabledScope(making || thinking || sample == null))
            {
                string make = pick != null ? $"{BoxName(pick)}만 다시 만들기" : Locks.Count > 0 ? "잠근 구간 빼고 다시 만들기" : "맵 만들기";
                var bold = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold };
                if (GUILayout.Button(making ? $"만드는 중… {(DateTime.Now - began).TotalSeconds:0.0}초" : make, bold, GUILayout.Height(26), GUILayout.MinWidth(160))) MakeButton();
                using (new EditorGUI.DisabledScope(pick == null || m == null || Locks.Count >= MaxLocks))
                    if (GUILayout.Button(new GUIContent("이 구역 잠그기", $"고른 구역의 타일을 고정합니다. {MaxLocks}개까지."), GUILayout.Height(26))) LockPick();
                using (new EditorGUI.DisabledScope(pick == null))
                    if (GUILayout.Button("선택 해제", GUILayout.Height(26))) SetPick(null);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(m == null || making || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button(new GUIContent("씬에 배치", "지금 맵을 열린 씬에 Tilemap으로 깝니다. 그림은 생성기가 고른 그림 그대로, 막힌 칸에는 충돌을 넣습니다."), GUILayout.Height(24))) PlaceCurrent();
                if (GUILayout.Button(new GUIContent("배치 확인", "씬에 깐 그림이 생성기 결과와 칸마다 같은지 픽셀로 비교합니다."), GUILayout.Height(24))) VerifyPlaced();
                if (GUILayout.Button(new GUIContent("검증", "경로, 봇 클리어율 같은 지표를 계산합니다(검증 게임과 같은 규칙)."), GUILayout.Height(24))) Analyze();
                if (GUILayout.Button(new GUIContent("게임에서 해 보기", "JSON으로 저장하고 검증 씬을 열어 이 맵부터 플레이합니다."), GUILayout.Height(24))) PlayInGame();
                if (GUILayout.Button(new GUIContent("JSON 저장…", "sturgeon-map/1 JSON과 같은 이름의 PNG를 저장합니다."), GUILayout.Height(24))) SaveCurrent(true);
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            placeOptions.ReplacePrevious = EditorGUILayout.ToggleLeft(new GUIContent("이전 배치 바꾸기", "씬에 이미 깐 Sturgeon 맵을 지우고 그 자리에 깝니다. 끄면 아래에 하나 더 깝니다."), placeOptions.ReplacePrevious, GUILayout.Width(120));
            placeOptions.Collision = EditorGUILayout.ToggleLeft(new GUIContent("충돌 넣기", "막힌 칸에 TilemapCollider2D를 넣습니다."), placeOptions.Collision, GUILayout.Width(80));
            GUILayout.Label(new GUIContent($"타일 에셋: {placeOptions.AssetFolder}", "샘플 그림을 자른 PNG와 Tile 에셋이 여기에 생깁니다. .gitignore에 들어 있어 Git에는 올라가지 않습니다."), EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(report)) EditorGUILayout.HelpBox(report, MessageType.None);
        }

        void DrawStatus()
        {
            string text = status;
            if (making) text = $"맵을 만드는 중입니다. {(DateTime.Now - began).TotalSeconds:0.0}초";
            else if (thinking) text = $"AI가 생각하는 중입니다. {(DateTime.Now - began).TotalSeconds:0}초";
            EditorGUILayout.HelpBox(string.IsNullOrEmpty(text) ? " " : text, statusBad && !making && !thinking ? MessageType.Error : MessageType.Info);
        }
    }
}
