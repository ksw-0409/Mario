using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SturgeonGame.Core
{
    public readonly struct Cell : IEquatable<Cell>
    {
        public readonly int R, C;   // 행(0이 맨 위), 열
        public Cell(int r, int c) { R = r; C = c; }
        public bool Equals(Cell other) => R == other.R && C == other.C;
        public override bool Equals(object obj) => obj is Cell other && Equals(other);
        public override int GetHashCode() => R * 4099 + C;
        public static bool operator ==(Cell a, Cell b) => a.Equals(b);
        public static bool operator !=(Cell a, Cell b) => !a.Equals(b);
        public override string ToString() => $"({R},{C})";
    }

    /// <summary>생성기 결과 맵 하나. lvl 파일이나 sturgeon-map JSON(웹 편집기·CLI·/api/generate 응답)에서 읽는다.</summary>
    public sealed class Level
    {
        public string Name = "";
        public int Rows { get; private set; }
        public int Cols { get; private set; }

        /// <summary>처음 읽은 글자. 게임 중 바뀌는 칸(밟은 적, 먹은 동전)은 GameState가 따로 들고 있다.</summary>
        public char[,] Texts { get; private set; }

        /// <summary>칸별 그림 번호(생성기 Painter 결과). 없으면 null.</summary>
        public int[,] Images;
        /// <summary>그림 번호 → PNG data URI 또는 base64. 없으면 빈 목록.</summary>
        public List<string> Tileset = new List<string>();
        public int TileSize;

        /// <summary>글자 → 블록 종류. JSON의 legend가 기본값을 덮어쓴다.</summary>
        public Dictionary<char, TileKind> Legend = new Dictionary<char, TileKind>();
        /// <summary>JSON에 있던 생성기 경로. 없으면 null.</summary>
        public List<Cell> GeneratorPath;
        public int? Seed;
        public int? Difficulty;
        public string Format = "";
        public string SampleName = "";
        public Dictionary<string, object> Params;
        public List<string> Warnings = new List<string>();

        public Level(IList<string> rows)
        {
            if (rows == null || rows.Count == 0) throw new FormatException("맵이 비어 있습니다.");
            int cols = rows[0].Length;
            if (cols == 0 || rows.Any(row => row.Length != cols))
                throw new FormatException("맵의 줄 길이가 서로 다릅니다.");
            Rows = rows.Count;
            Cols = cols;
            Texts = new char[Rows, Cols];
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Cols; c++)
                    Texts[r, c] = rows[r][c];
        }

        public bool InBounds(int r, int c) => r >= 0 && r < Rows && c >= 0 && c < Cols;

        public char TextAt(int r, int c) => Texts[r, c];

        public TileKind KindOf(char text) => Legend.TryGetValue(text, out var kind) ? kind : Tiles.DefaultKind(text);

        public IEnumerable<string> RowStrings()
        {
            for (int r = 0; r < Rows; r++)
            {
                var chars = new char[Cols];
                for (int c = 0; c < Cols; c++) chars[c] = Texts[r, c];
                yield return new string(chars);
            }
        }

        public bool HasPictures => Images != null && Tileset.Count > 0 && TileSize > 0;

        // ---- 시작과 끝

        /// <summary>'{' 칸. 없으면 생성기처럼 왼쪽 4열에서 땅(X)을 딛고 선 열린 칸.</summary>
        public Cell FindStart(int ends = 4) => FindEnd(Tiles.Start, c => c < ends, false);

        /// <summary>'}' 칸. 없으면 오른쪽 4열에서 땅을 딛고 선 열린 칸.</summary>
        public Cell FindGoal(int ends = 4) => FindEnd(Tiles.Goal, c => c >= Cols - ends, true);

        Cell FindEnd(char text, Func<int, bool> colOk, bool fromRight)
        {
            for (int r = 0; r < Rows; r++)
                for (int c = 0; c < Cols; c++)
                    if (Texts[r, c] == text) return new Cell(r, c);
            var cols = Enumerable.Range(0, Cols).Where(colOk);
            if (fromRight) cols = cols.Reverse();
            foreach (int c in cols)
                for (int r = Rows - 2; r >= 0; r--)
                    if (Tiles.IsOpenText(Texts[r, c]) && Texts[r + 1, c] == Tiles.Ground)
                        return new Cell(r, c);
            throw new FormatException($"맵에 '{text}'도 없고, 대신 쓸 땅 위 빈 칸도 없습니다.");
        }

        // ---- 읽기

        /// <summary>파일 내용을 보고 lvl인지 JSON인지 정해 읽는다.</summary>
        public static Level Load(string content, string name = "")
        {
            string trimmed = (content ?? "").TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            var level = trimmed.StartsWith("{") ? FromJson(trimmed) : FromLvl(content);
            level.Name = name;
            return level;
        }

        /// <summary>한 글자가 한 칸인 lvl. META 줄과 빈 줄은 건너뛴다(common.py parse_level과 같음).</summary>
        public static Level FromLvl(string content)
        {
            var rows = (content ?? "").TrimStart('\uFEFF')
                .Replace("\r\n", "\n").Replace('\r', '\n')
                .Split('\n')
                .Where(line => line.Length > 0 && !line.StartsWith("META"))
                .ToList();
            return new Level(rows) { Format = "lvl" };
        }

        public static Level FromJson(string content)
        {
            if (!(MiniJson.Parse(content) is Dictionary<string, object> root))
                throw new FormatException("JSON 맨 바깥이 객체가 아닙니다.");
            if (!(Get(root, "tiles") is List<object> tileRows))
                throw new FormatException("JSON에 tiles가 없습니다.");
            var level = new Level(tileRows.Select(row => row as string ?? throw new FormatException("tiles의 줄이 문자열이 아닙니다.")).ToList());
            level.Format = Get(root, "format") as string ?? "json";

            if (Get(root, "width") is double width && (int)width != level.Cols)
                level.Warnings.Add($"width({width})와 tiles의 열 수({level.Cols})가 다릅니다. tiles를 따릅니다.");
            if (Get(root, "height") is double height && (int)height != level.Rows)
                level.Warnings.Add($"height({height})와 tiles의 행 수({level.Rows})가 다릅니다. tiles를 따릅니다.");
            if (Get(root, "seed") is double seed) level.Seed = (int)seed;
            if (Get(root, "difficulty") is double difficulty) level.Difficulty = (int)difficulty;
            level.SampleName = Get(root, "sample") as string ?? "";
            level.Params = Get(root, "params") as Dictionary<string, object>;

            if (Get(root, "legend") is Dictionary<string, object> legend)
            {
                foreach (var pair in legend)
                {
                    if (pair.Key.Length != 1) { level.Warnings.Add($"legend의 '{pair.Key}'는 한 글자가 아니라서 무시합니다."); continue; }
                    string kindName = pair.Value as string;
                    if (pair.Value is List<object> names && names.Count > 0) kindName = names[0] as string;   // VGLC식 ["solid", "ground"]
                    if (!Tiles.TryParseKind(kindName, out var kind))
                        level.Warnings.Add($"legend '{pair.Key}': '{kindName}'는 모르는 종류라서 막힌 블록으로 봅니다.");
                    level.Legend[pair.Key[0]] = kind;
                    bool open = Tiles.IsOpenText(pair.Key[0]);
                    bool kindOpen = kind == TileKind.Air || kind == TileKind.Enemy || kind == TileKind.Coin || kind == TileKind.Start || kind == TileKind.Goal;
                    if (open != kindOpen)
                        level.Warnings.Add($"legend '{pair.Key}'={kindName}: 생성기는 이 글자를 {(open ? "지나갈 수 있는" : "막힌")} 칸으로 다룹니다. 이동은 생성기 규칙을 따릅니다.");
                }
            }

            if (Get(root, "images") is List<object> imageRows)
            {
                if (imageRows.Count != level.Rows)
                    throw new FormatException($"images의 행 수({imageRows.Count})가 tiles({level.Rows})와 다릅니다.");
                level.Images = new int[level.Rows, level.Cols];
                for (int r = 0; r < level.Rows; r++)
                {
                    if (!(imageRows[r] is List<object> row) || row.Count != level.Cols)
                        throw new FormatException($"images {r}행의 칸 수가 tiles와 다릅니다.");
                    for (int c = 0; c < level.Cols; c++)
                        level.Images[r, c] = row[c] is double number ? (int)number : throw new FormatException($"images ({r},{c})가 숫자가 아닙니다.");
                }
            }
            if (Get(root, "tileset") is List<object> tileset)
                level.Tileset = tileset.Select(item => item as string ?? "").ToList();
            if (Get(root, "tileSize") is double tileSize) level.TileSize = (int)tileSize;
            else if (Get(root, "size") is double size) level.TileSize = (int)size;
            if (level.Images != null)
            {
                int most = 0;
                foreach (int index in level.Images) most = Math.Max(most, index);
                if (level.Tileset.Count > 0 && most >= level.Tileset.Count)
                    throw new FormatException($"images에 {most}번 그림이 있는데 tileset은 {level.Tileset.Count}개뿐입니다.");
                if (level.Tileset.Count == 0) level.Warnings.Add("images는 있지만 tileset이 없어 단색 블록으로 그립니다.");
            }

            if (Get(root, "path") is List<object> path)
            {
                level.GeneratorPath = new List<Cell>();
                foreach (var item in path)
                {
                    if (item is List<object> pair && pair.Count == 2 && pair[0] is double r && pair[1] is double c)
                        level.GeneratorPath.Add(new Cell((int)r, (int)c));
                    else
                        throw new FormatException("path의 항목은 [행, 열]이어야 합니다.");
                }
            }
            return level;
        }

        static object Get(Dictionary<string, object> dict, string key) => dict.TryGetValue(key, out var value) ? value : null;

        public static string ParamsText(Dictionary<string, object> values)
        {
            if (values == null) return "";
            return string.Join(" ", values.Select(pair => $"{pair.Key}={(pair.Value is string text ? text : MiniJson.Serialize(pair.Value))}"));
        }
    }
}
