using System;
using System.Collections.Generic;
using System.Linq;
using SturgeonGame.Core;
using UnityEngine;

namespace SturgeonGame.EditorTools.MapTool
{
    /// <summary>맵의 타일 그림 묶음: 생성기가 샘플 이미지에서 잘라 낸 그림(tileset, data URI PNG)과 한 칸 크기.</summary>
    public sealed class Sample
    {
        public int Size;
        public List<string> Tileset = new List<string>();
        public string Name = "";
        List<Texture2D> pictures;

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

        public bool SameTiles(Sample other) => other != null && other.Size == Size && other.Tileset.SequenceEqual(Tileset);

        public void Release()
        {
            if (pictures == null) return;
            foreach (var texture in pictures) if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
            pictures = null;
        }
    }

    /// <summary>웹 편집기에서 보낸 맵 하나(또는 sturgeon-map/1 JSON 파일).</summary>
    public sealed class Made
    {
        public int Number, WebNumber, WebId, Seed, Width, Height;
        public string Source = "";       // "웹" 또는 파일 이름
        public Sample Sample;
        public List<string> Tiles = new List<string>();
        public List<List<int>> Images;
        public List<Cell> Path = new List<Cell>();
        public List<object> Locks;
        public Dictionary<string, object> Params;
        public DateTime Received = DateTime.Now;

        public static readonly Dictionary<char, string> Legend = new Dictionary<char, string>
        {
            ['-'] = "air", ['X'] = "ground", ['S'] = "brick", ['Q'] = "item", ['?'] = "item",
            ['<'] = "pipe", ['>'] = "pipe", ['['] = "pipe", [']'] = "pipe",
            ['E'] = "enemy", ['o'] = "coin", ['{'] = "start", ['}'] = "goal",
        };

        /// <summary>GET /api/unity의 답, 또는 sturgeon-map/1 JSON. 같은 타일 그림을 쓰는 맵이면 reuse의 그림을 그대로 쓴다.</summary>
        public static Made FromData(Dictionary<string, object> data, int number, string source, Sample reuse = null)
        {
            if (!(data.TryGetValue("tiles", out var tiles) && tiles is List<object> rows) || rows.Count == 0)
                throw new FormatException("맵에 tiles가 없습니다.");
            var made = new Made
            {
                Number = number,
                Source = source,
                Tiles = rows.Select(row => row as string ?? throw new FormatException("tiles의 줄이 문자열이 아닙니다.")).ToList(),
                Seed = Int(data, "seed", 0),
                WebNumber = Int(data, "number", 0),
                Locks = data.TryGetValue("locks", out var locks) ? locks as List<object> : null,
                Params = data.TryGetValue("params", out var values) ? values as Dictionary<string, object> : null,
            };
            made.Height = made.Tiles.Count;
            made.Width = made.Tiles[0].Length;
            if (made.Tiles.Any(row => row.Length != made.Width)) throw new FormatException("tiles의 줄 길이가 서로 다릅니다.");
            if (data.TryGetValue("images", out var images) && images is List<object> imageRows)
            {
                made.Images = imageRows.Select(row => ((List<object>)row).Select(value => (int)(double)value).ToList()).ToList();
                if (made.Images.Count != made.Height || made.Images.Any(row => row.Count != made.Width))
                    throw new FormatException("images의 크기가 tiles와 다릅니다.");
            }
            if (data.TryGetValue("path", out var path) && path is List<object> cells)
                made.Path = cells.OfType<List<object>>().Where(cell => cell.Count == 2).Select(cell => new Cell((int)(double)cell[0], (int)(double)cell[1])).ToList();
            var sample = new Sample
            {
                Size = Int(data, "tileSize", Int(data, "size", 0)),
                Tileset = data.TryGetValue("tileset", out var tileset) && tileset is List<object> list ? list.Select(item => item as string ?? "").ToList() : new List<string>(),
                Name = data.TryGetValue("sample", out var name) ? name as string ?? "" : "",
            };
            made.Sample = sample.SameTiles(reuse) ? reuse : sample;
            if (made.Images != null && made.Sample.Tileset.Count > 0 && made.Images.SelectMany(row => row).Max() >= made.Sample.Tileset.Count)
                throw new FormatException("그림 번호가 타일 그림 수보다 큽니다.");
            return made;
        }

        static int Int(Dictionary<string, object> data, string key, int fallback) =>
            data.TryGetValue(key, out var value) && value is double number ? (int)number : fallback;

        public bool HasPictures => Images != null && Sample != null && Sample.Tileset.Count > 0 && Sample.Size > 0;

        public string Title => $"{Number}번 맵 ({Source}{(WebNumber > 0 ? $" {WebNumber}번" : "")}, seed {Seed}, {Width}×{Height})";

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
                Params = Params,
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
                ["params"] = Params ?? new Dictionary<string, object>(),
                ["sample"] = Sample?.Name ?? "",
            };
            if (Locks != null && Locks.Count > 0) data["locks"] = Locks;
            if (HasPictures)
            {
                data["images"] = Images.Select(row => (object)row.Cast<object>().ToList()).ToList();
                data["tileSize"] = Sample.Size;
                if (withTileset) data["tileset"] = Sample.Tileset.Cast<object>().ToList();
            }
            return data;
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
