using System;
using System.Collections.Generic;
using System.Linq;
using SturgeonGame.Core;
using UnityEngine;

namespace SturgeonGame.EditorTools.MapTool
{
    /// <summary>웹 편집기의 "타일 수" 항목. 이름과 세는 방법은 web/index.html의 CONTROLS와 같다.</summary>
    public sealed class Control
    {
        public string Id, Tile, Name, Unit;
        public int Max;
        public Func<IList<string>, int> Count;

        public static readonly Control[] All =
        {
            new Control { Id = "item", Tile = "Q", Name = "아이템", Unit = "개", Max = 20, Count = s => Num(s, 'Q') + Num(s, '?') },
            new Control { Id = "gap", Tile = "gap", Name = "구멍", Unit = "칸", Max = 24, Count = s => s.Count == 0 ? 0 : s[s.Count - 1].Count(ch => ch == '-') },
            new Control { Id = "brick", Tile = "S", Name = "벽돌", Unit = "개", Max = 40, Count = s => Num(s, 'S') },
            new Control { Id = "pipe", Tile = "<", Name = "파이프", Unit = "개", Max = 6, Count = s => Num(s, '<') },
            // 바닥 줄과 끝 깃발 받침(바닥 바로 위 줄의 오른쪽 4칸)은 뺀다
            new Control { Id = "block", Tile = "X", Name = "쌓인 땅", Unit = "칸", Max = 40, Count = s => s.Take(Math.Max(0, s.Count - 1))
                .Select((row, r) => (r == s.Count - 2 ? row.Substring(0, Math.Max(0, row.Length - 4)) : row).Count(ch => ch == 'X')).Sum() },
            new Control { Id = "enemy", Tile = "E", Name = "적", Unit = "마리", Max = 20, Count = s => Num(s, 'E') },
        };

        static int Num(IEnumerable<string> rows, char text) => rows.Sum(row => row.Count(ch => ch == text));

        /// <summary>샘플에 있는 타일만 조절할 수 있다(구멍은 늘).</summary>
        public bool AvailableIn(Sample sample) =>
            Id == "gap" || (sample != null && sample.Texts.Any(row => row.Contains(Tile) || (Tile == "Q" && row.Contains("?"))));
    }

    /// <summary>플랫폼 규칙. 값이 0이면 끔. web/index.html의 RULES와 같다.</summary>
    public sealed class Rule
    {
        public string Id, AiName, Name, Help;
        public int From, Max;

        public static readonly Rule[] All =
        {
            new Rule { Id = "min", AiName = "platformMin", Name = "최소 크기", Help = "되도록 이보다 짧지 않게", From = 2, Max = 8 },
            new Rule { Id = "max", AiName = "platformMax", Name = "최대 크기", Help = "이보다 길지 않게", From = 2, Max = 16 },
            new Rule { Id = "gap", AiName = "platformGap", Name = "최소 간격", Help = "플랫폼 사이를 되도록 이만큼 띄움", From = 2, Max = 8 },
            new Rule { Id = "far", AiName = "platformGapMax", Name = "최대 간격", Help = "플랫폼 사이가 되도록 이보다 넓지 않게", From = 2, Max = 12 },
            new Rule { Id = "step", AiName = "maxStep", Name = "높이 차 제한", Help = "공중에서 한 번에 오르내리는 높이", From = 1, Max = 3 },
        };

        public static readonly string[][] Pairs = { new[] { "min", "max" }, new[] { "gap", "far" } };
    }

    /// <summary>맵을 만드는 조건. 웹 편집기 왼쪽 패널의 값들.</summary>
    [Serializable]
    public sealed class Conditions
    {
        public int cols = 32;
        public int seed = 1;
        public int safeStart = 5;
        public bool keepHeight = true;
        /// <summary>타일별 목표 수. 없으면 자동.</summary>
        public Dictionary<string, int> want = new Dictionary<string, int>();
        public Dictionary<string, int> rule = new Dictionary<string, int> { ["min"] = 0, ["max"] = 0, ["gap"] = 0, ["far"] = 0, ["step"] = 0 };

        public Conditions Clone() => new Conditions
        {
            cols = cols, seed = seed, safeStart = safeStart, keepHeight = keepHeight,
            want = new Dictionary<string, int>(want), rule = new Dictionary<string, int>(rule),
        };

        public int Rule(string id) => rule.TryGetValue(id, out var value) ? value : 0;

        /// <summary>최소가 최대를 넘지 않게 맞춘다. changed가 짝의 최소 쪽이면 최대를 올리고, 아니면 최소를 내린다.</summary>
        public void FixPairs(string changed)
        {
            foreach (var pair in MapTool.Rule.Pairs)
            {
                string low = pair[0], high = pair[1];
                if (Rule(high) > 0 && Rule(low) > Rule(high))
                {
                    if (changed == low) rule[high] = Rule(low);
                    else rule[low] = Rule(high);
                }
            }
        }
    }

    /// <summary>학습할 샘플 맵: 칸마다 글자(texts)와 그림 번호(grid), 잘라 낸 타일 그림(tileset, data URI PNG).</summary>
    public sealed class Sample
    {
        public int Size;
        public List<string> Texts = new List<string>();
        public object Grid;      // 서버에 그대로 돌려보낸다
        public List<string> Tileset = new List<string>();
        public string ImageFile = "", LevelFile = "";
        List<Texture2D> pictures;

        public string Name => string.IsNullOrEmpty(LevelFile) ? "샘플" : LevelFile;
        public bool HasPictures => Grid != null && Tileset.Count > 0;

        public static Sample FromServer(Dictionary<string, object> data, string imageFile = null, string levelFile = null)
        {
            var sample = new Sample
            {
                Size = data.TryGetValue("size", out var size) && size is double number ? (int)number : 0,
                Texts = (data.TryGetValue("texts", out var texts) ? texts as List<object> : null)?.Select(row => row as string ?? "").ToList()
                        ?? throw new FormatException("샘플에 texts가 없습니다."),
                Grid = data.TryGetValue("grid", out var grid) ? grid : null,
                Tileset = (data.TryGetValue("tileset", out var tileset) ? tileset as List<object> : null)?.Select(item => item as string ?? "").ToList()
                          ?? new List<string>(),
                ImageFile = imageFile ?? (data.TryGetValue("imageFile", out var image) ? image as string : "") ?? "",
                LevelFile = levelFile ?? (data.TryGetValue("levelFile", out var level) ? level as string : "") ?? "",
            };
            return sample;
        }

        /// <summary>타일 그림을 텍스처로(처음 한 번만 읽는다).</summary>
        public List<Texture2D> Pictures
        {
            get
            {
                if (pictures == null || pictures.Any(item => item == null))
                {
                    Release();
                    pictures = Tileset.Select(TileArt.DecodePng).ToList();
                    foreach (var texture in pictures) texture.hideFlags = HideFlags.HideAndDontSave;
                }
                return pictures;
            }
        }

        public void Release()
        {
            if (pictures == null) return;
            foreach (var texture in pictures) if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
            pictures = null;
        }

        /// <summary>샘플 맵에서 땅 위가 아닌 곳에 적이 있는지(AI에게 알려 준다).</summary>
        public bool EnemiesInAir()
        {
            for (int r = 0; r < Texts.Count; r++)
                for (int c = 0; c < Texts[r].Length; c++)
                {
                    if (Texts[r][c] != 'E') continue;
                    char below = r + 1 < Texts.Count && c < Texts[r + 1].Length ? Texts[r + 1][c] : 'X';
                    if (below == '-' || below == 'o') return true;
                }
            return false;
        }
    }

    /// <summary>서버가 만든 맵 하나. 웹 편집기의 maps[] 항목과 같다.</summary>
    public sealed class Made
    {
        public int Number;
        public Sample Sample;
        public List<string> Tiles = new List<string>();
        public List<List<int>> Images;
        public List<Cell> Path = new List<Cell>();
        public int Width, Height, Seed, Outside;
        public bool FreeHeights;
        public int[] PlatformProblems = new int[2];
        /// <summary>잠근 구간 [행 시작, 열 시작, 행 끝, 열 끝](0부터, 끝은 포함 안 함). 이 맵에서 새로 만들면 이어받는다.</summary>
        public List<int[]> Locks = new List<int[]>();
        public Conditions MadeWith;
        public double Seconds;

        public static readonly Dictionary<char, string> Legend = new Dictionary<char, string>
        {
            ['-'] = "air", ['X'] = "ground", ['S'] = "brick", ['Q'] = "item", ['?'] = "item",
            ['<'] = "pipe", ['>'] = "pipe", ['['] = "pipe", [']'] = "pipe",
            ['E'] = "enemy", ['o'] = "coin", ['{'] = "start", ['}'] = "goal",
        };

        public static Made FromServer(Dictionary<string, object> data, Sample sample, Conditions conditions, int number)
        {
            var made = new Made
            {
                Number = number,
                Sample = sample,
                Tiles = ((List<object>)data["tiles"]).Select(row => (string)row).ToList(),
                Seed = Int(data, "seed", conditions.seed),
                Outside = Int(data, "outside", 0),
                FreeHeights = data.TryGetValue("freeHeights", out var free) && free is bool yes && yes,
                MadeWith = conditions.Clone(),
            };
            made.Height = made.Tiles.Count;
            made.Width = made.Height > 0 ? made.Tiles[0].Length : 0;
            if (data.TryGetValue("images", out var images) && images is List<object> imageRows)
                made.Images = imageRows.Select(row => ((List<object>)row).Select(value => (int)(double)value).ToList()).ToList();
            if (data.TryGetValue("path", out var path) && path is List<object> cells)
                made.Path = cells.OfType<List<object>>().Select(cell => new Cell((int)(double)cell[0], (int)(double)cell[1])).ToList();
            if (data.TryGetValue("platformProblems", out var problems) && problems is List<object> found && found.Count >= 2)
                made.PlatformProblems = new[] { (int)(double)found[0], (int)(double)found[1] };
            if (data.TryGetValue("locks", out var locks) && locks is List<object> boxes)
                made.Locks = boxes.OfType<List<object>>().Select(box => box.Select(value => (int)(double)value).ToArray()).Where(box => box.Length == 4).ToList();
            return made;
        }

        /// <summary>POST /api/generate 요청(web/index.html make()와 같다).
        /// 구역(pick)을 골랐으면 그 구역만, 잠근 구간이 있으면 그 밖만, keep이면 지금 맵을 되도록 유지하며 다시 만든다.</summary>
        public static Dictionary<string, object> GenerateRequest(Conditions cond, Sample sample, Made current, int[] pick, bool keep)
        {
            var request = new Dictionary<string, object>
            {
                ["cols"] = cond.cols,
                ["seed"] = Math.Max(1, cond.seed),
                ["counts"] = cond.want.ToDictionary(pair => pair.Key, pair => (object)pair.Value),
                ["keepHeight"] = cond.keepHeight,
                ["safeStart"] = cond.safeStart,
                ["platform"] = cond.rule.ToDictionary(pair => pair.Key, pair => (object)pair.Value),
                ["sample"] = new Dictionary<string, object> { ["grid"] = sample.Grid, ["texts"] = sample.Texts },
            };
            void Use(string key, object value)
            {
                request["cols"] = current.Width;
                request["tiles"] = current.Tiles;
                if (current.Images != null) request["images"] = current.Images;
                request[key] = value;
            }
            if (pick != null && current != null) Use("area", pick);
            if (current != null && current.Locks.Count > 0 && current.Sample == sample) Use("locks", current.Locks);
            if (keep && current != null && current.Sample == sample) Use("keep", true);
            return request;
        }

        static int Int(Dictionary<string, object> data, string key, int fallback) =>
            data.TryGetValue(key, out var value) && value is double number ? (int)number : fallback;

        public bool HasPictures => Images != null && Sample != null && Sample.Tileset.Count > 0;

        /// <summary>검증 게임과 분석이 쓰는 Level. 그림 번호와 타일 그림, 생성기 경로를 그대로 담는다.</summary>
        public Level ToLevel(string name = null)
        {
            var level = new Level(Tiles)
            {
                Name = name ?? $"map-{Number}",
                Seed = Seed,
                Format = "sturgeon-map/1",
                SampleName = Sample?.Name ?? "",
                GeneratorPath = Path.Count > 0 ? new List<Cell>(Path) : null,
            };
            foreach (char text in Tiles.SelectMany(row => row).Distinct())
                level.Legend[text] = Core.Tiles.TryParseKind(Legend.TryGetValue(text, out var kind) ? kind : "solid", out var parsed) ? parsed : TileKind.Solid;
            if (HasPictures)
            {
                level.Images = new int[Height, Width];
                for (int r = 0; r < Height; r++)
                    for (int c = 0; c < Width; c++)
                        level.Images[r, c] = Images[r][c];
                level.Tileset = new List<string>(Sample.Tileset);
                level.TileSize = Sample.Size;
            }
            return level;
        }

        /// <summary>sturgeon-map/1 JSON(Tools/sturgeon_export.py와 같은 형식). withTileset이 false면 타일 그림을 빼서 작게 만든다.</summary>
        public Dictionary<string, object> ToExport(bool withTileset)
        {
            var used = Tiles.SelectMany(row => row).Distinct().OrderBy(ch => ch).ToList();
            var data = new Dictionary<string, object>
            {
                ["format"] = "sturgeon-map/1",
                ["width"] = Width,
                ["height"] = Height,
                ["seed"] = Seed,
                ["tiles"] = Tiles.Cast<object>().ToList(),
                ["legend"] = used.ToDictionary(ch => ch.ToString(), ch => (object)(Legend.TryGetValue(ch, out var kind) ? kind : "solid")),
                ["path"] = Path.Select(cell => (object)new List<object> { cell.R, cell.C }).ToList(),
                ["params"] = ParamsForExport(),
                ["sample"] = Sample?.Name ?? "",
                ["platformProblems"] = new List<object> { PlatformProblems[0], PlatformProblems[1] },
            };
            if (HasPictures)
            {
                data["images"] = Images.Select(row => (object)row.Cast<object>().ToList()).ToList();
                data["tileSize"] = Sample.Size;
                if (withTileset) data["tileset"] = Sample.Tileset.Cast<object>().ToList();
            }
            return data;
        }

        Dictionary<string, object> ParamsForExport()
        {
            var values = new Dictionary<string, object> { ["cols"] = Width };
            if (MadeWith == null) return values;
            foreach (var pair in MadeWith.want) values[pair.Key] = pair.Value;
            foreach (var pair in MadeWith.rule) if (pair.Value > 0) values["platform-" + pair.Key] = pair.Value;
            values["safeStart"] = MadeWith.safeStart;
            values["keepHeight"] = MadeWith.keepHeight;
            if (Locks.Count > 0) values["locks"] = Locks.Select(box => (object)box.Cast<object>().ToList()).ToList();
            return values;
        }

        /// <summary>JSON을 사람이 읽기 쉽게 쓴다: 맵과 그림 번호는 한 줄에 한 행, 나머지는 한 줄씩(export 스크립트와 같은 모양).</summary>
        public static string Pretty(Dictionary<string, object> data)
        {
            var parts = new List<string>();
            foreach (var pair in data)
            {
                if ((pair.Key == "tiles" || pair.Key == "images") && pair.Value is List<object> rows)
                    parts.Add($"  \"{pair.Key}\": [\n{string.Join(",\n", rows.Select(row => "    " + MiniJson.Serialize(row)))}\n  ]");
                else
                    parts.Add($"  \"{pair.Key}\": {MiniJson.Serialize(pair.Value)}");
            }
            return "{\n" + string.Join(",\n", parts) + "\n}\n";
        }
    }
}
