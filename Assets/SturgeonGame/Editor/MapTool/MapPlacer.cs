using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SturgeonGame.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

namespace SturgeonGame.EditorTools.MapTool
{
    /// <summary>만든 맵을 씬에 Tilemap으로 깐다.
    /// 그림: 생성기가 칸마다 고른 그림 번호(images)의 타일 그림(tileset)을 그대로 쓴다. 이웃에 맞춰 고른 연결 그림도 번호에 들어 있어서 생성기 결과 그림과 픽셀까지 같다.
    /// 종류: lvl 글자(tiles)를 PlacedMap에 담고, 막힌 칸은 충돌용 Tilemap에도 칠한다.</summary>
    public static class MapPlacer
    {
        public const string DefaultFolder = "Assets/SturgeonGenerated";

        public sealed class Options
        {
            public string AssetFolder = DefaultFolder;
            public bool Collision = true;
            public bool ReplacePrevious = true;
        }

        public sealed class Placed
        {
            public PlacedMap Map;
            public int NewTiles;
            public string TileFolder;
        }

        public static Placed Place(Made made, Options options)
        {
            var level = made.ToLevel();
            var placed = new Placed();
            Dictionary<int, TileBase> byPicture = null;
            Dictionary<char, TileBase> byText = null;
            if (made.HasPictures) byPicture = PictureTiles(made, options.AssetFolder, placed);
            else byText = PlainTiles(level, options.AssetFolder, placed);
            TileBase solid = options.Collision ? SolidTile(options.AssetFolder) : null;

            Vector3 position = Vector3.zero;
            var previous = FindPlaced();
            if (options.ReplacePrevious && previous.Count > 0)
            {
                position = previous[0].transform.position;
                foreach (var old in previous) Undo.DestroyObjectImmediate(old.gameObject);
            }
            else if (previous.Count > 0)
            {
                float lowest = previous.Min(map => map.transform.position.y);
                position = new Vector3(0, lowest - level.Rows - 2, 0);   // 이전 맵 아래에 둔다
            }

            var root = new GameObject($"Sturgeon Map {made.Number} (seed {made.Seed}, {level.Cols}x{level.Rows})");
            root.transform.position = position;
            root.AddComponent<Grid>().cellSize = Vector3.one;
            var map = root.AddComponent<PlacedMap>();
            map.mapJson = MiniJson.Serialize(made.ToExport(false));

            var picturesGo = new GameObject("Pictures");
            picturesGo.transform.SetParent(root.transform, false);
            map.pictures = picturesGo.AddComponent<Tilemap>();
            picturesGo.AddComponent<TilemapRenderer>();

            var cells = new List<Vector3Int>();
            var tiles = new List<TileBase>();
            var solidCells = new List<Vector3Int>();
            for (int r = 0; r < level.Rows; r++)
                for (int c = 0; c < level.Cols; c++)
                {
                    var at = new Vector3Int(c, level.Rows - 1 - r, 0);
                    char text = level.TextAt(r, c);
                    TileBase tile = byPicture != null ? byPicture[level.Images[r, c]] : byText.TryGetValue(text, out var plain) ? plain : null;
                    if (tile != null) { cells.Add(at); tiles.Add(tile); }
                    if (!Tiles.IsOpenText(text)) solidCells.Add(at);
                }
            map.pictures.SetTiles(cells.ToArray(), tiles.ToArray());

            if (solid != null)
            {
                var collisionGo = new GameObject("Collision");
                collisionGo.transform.SetParent(root.transform, false);
                map.collision = collisionGo.AddComponent<Tilemap>();
                map.collision.SetTiles(solidCells.ToArray(), Enumerable.Repeat(solid, solidCells.Count).ToArray());
                collisionGo.AddComponent<TilemapCollider2D>();
            }

            var startCell = made.Path.Count > 0 ? made.Path[0] : level.FindStart();
            var goalCell = made.Path.Count > 0 ? made.Path[made.Path.Count - 1] : level.FindGoal();
            map.start = Marker(root.transform, "Start", startCell, level.Rows);
            map.goal = Marker(root.transform, "Goal", goalCell, level.Rows);

            Undo.RegisterCreatedObjectUndo(root, "Sturgeon 맵 배치");
            EditorSceneManager.MarkSceneDirty(root.scene);
            Selection.activeGameObject = root;
            placed.Map = map;
            return placed;
        }

        static Transform Marker(Transform parent, string name, Cell cell, int rows)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(cell.C + 0.5f, rows - 1 - cell.R + 0.5f, 0);
            return go.transform;
        }

        public static List<PlacedMap> FindPlaced()
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded) return new List<PlacedMap>();
            return scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<PlacedMap>(true)).ToList();
        }

        // ---- 타일 에셋

        /// <summary>샘플의 그림 번호마다 PNG + Tile 에셋. 샘플(타일 그림 묶음)마다 폴더 하나이고, 이미 있으면 다시 쓰지 않는다.</summary>
        static Dictionary<int, TileBase> PictureTiles(Made made, string folder, Placed placed)
        {
            var sample = made.Sample;
            string stem = Safe(Path.GetFileNameWithoutExtension(sample.ImageFile ?? ""));
            string dir = $"{folder}/Tiles/{(stem.Length > 0 ? stem + "-" : "")}{Hash(sample.Tileset)}";
            placed.TileFolder = dir;
            EnsureFolder(dir);
            var used = new SortedSet<int>(made.Images.SelectMany(row => row));
            var fresh = new List<int>();
            foreach (int index in used)
            {
                string png = $"{dir}/pic_{index:000}.png";
                if (AssetDatabase.LoadAssetAtPath<Sprite>(png) != null) continue;
                File.WriteAllBytes(FullPath(png), Base64Png(sample.Tileset[index]));
                fresh.Add(index);
            }
            ImportSprites(fresh.Select(index => $"{dir}/pic_{index:000}.png"), sample.Size);
            var result = new Dictionary<int, TileBase>();
            foreach (int index in used)
                result[index] = TileFor($"{dir}/pic_{index:000}", ref placed.NewTiles);
            return result;
        }

        /// <summary>그림 없이 만든 맵: 웹 편집기와 같은 색의 단색 타일. 빈칸은 칠하지 않는다.</summary>
        static Dictionary<char, TileBase> PlainTiles(Level level, string folder, Placed placed)
        {
            string dir = $"{folder}/Tiles/plain";
            placed.TileFolder = dir;
            EnsureFolder(dir);
            var texts = Enumerable.Range(0, level.Rows).SelectMany(r => Enumerable.Range(0, level.Cols).Select(c => level.TextAt(r, c)))
                .Distinct().Where(text => text != '-').ToList();
            var fresh = new List<string>();
            foreach (char text in texts)
            {
                string png = $"{dir}/text_{(int)text:X4}.png";
                if (AssetDatabase.LoadAssetAtPath<Sprite>(png) != null) continue;
                var sprite = TileArt.Fallback(text, level.KindOf(text));
                if (sprite == null) continue;     // 빈칸 종류는 칠하지 않는다
                File.WriteAllBytes(FullPath(png), CopyPixels(sprite).EncodeToPNG());
                fresh.Add(png);
            }
            ImportSprites(fresh, TileArt.FallbackSize);
            var result = new Dictionary<char, TileBase>();
            foreach (char text in texts)
                if (AssetDatabase.LoadAssetAtPath<Sprite>($"{dir}/text_{(int)text:X4}.png") != null)
                    result[text] = TileFor($"{dir}/text_{(int)text:X4}", ref placed.NewTiles);
            return result;
        }

        static Texture2D CopyPixels(Sprite sprite)
        {
            var rect = sprite.textureRect;
            var copy = new Texture2D((int)rect.width, (int)rect.height, TextureFormat.RGBA32, false);
            copy.SetPixels(sprite.texture.GetPixels((int)rect.x, (int)rect.y, (int)rect.width, (int)rect.height));
            copy.Apply();
            return copy;
        }

        /// <summary>막힌 칸 충돌용 타일(그림 없음, 칸 모양 충돌).</summary>
        static TileBase SolidTile(string folder)
        {
            string path = $"{folder}/Tiles/solid-collision.asset";
            EnsureFolder($"{folder}/Tiles");
            var tile = AssetDatabase.LoadAssetAtPath<Tile>(path);
            if (tile != null) return tile;
            tile = ScriptableObject.CreateInstance<Tile>();
            tile.colliderType = Tile.ColliderType.Grid;
            tile.color = new Color(1, 1, 1, 0);
            AssetDatabase.CreateAsset(tile, path);
            return tile;
        }

        static TileBase TileFor(string stem, ref int created)
        {
            string assetPath = stem + ".asset";
            var tile = AssetDatabase.LoadAssetAtPath<Tile>(assetPath);
            if (tile != null) return tile;
            tile = ScriptableObject.CreateInstance<Tile>();
            tile.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(stem + ".png");
            if (tile.sprite == null) throw new InvalidOperationException($"{stem}.png를 스프라이트로 불러오지 못했습니다.");
            tile.colliderType = Tile.ColliderType.None;
            AssetDatabase.CreateAsset(tile, assetPath);
            created++;
            return tile;
        }

        /// <summary>점 필터, 압축 없음, 1칸 = 1유닛(픽셀 수 = tileSize). 그림이 바뀌지 않게 가져온다.</summary>
        static void ImportSprites(IEnumerable<string> paths, int pixelsPerUnit)
        {
            var list = paths.ToList();
            if (list.Count == 0) return;
            foreach (string path in list) AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string path in list)
                {
                    if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) continue;
                    importer.textureType = TextureImporterType.Sprite;
                    importer.spriteImportMode = SpriteImportMode.Single;
                    importer.spritePixelsPerUnit = Math.Max(1, pixelsPerUnit);
                    importer.filterMode = FilterMode.Point;
                    importer.textureCompression = TextureImporterCompression.Uncompressed;
                    importer.mipmapEnabled = false;
                    importer.npotScale = TextureImporterNPOTScale.None;
                    importer.wrapMode = TextureWrapMode.Clamp;
                    importer.alphaIsTransparency = true;
                    importer.isReadable = true;     // 배치 확인(픽셀 비교)에 쓴다
                    var settings = new TextureImporterSettings();
                    importer.ReadTextureSettings(settings);
                    settings.spriteMeshType = SpriteMeshType.FullRect;
                    settings.spriteAlignment = (int)SpriteAlignment.Center;
                    importer.SetTextureSettings(settings);
                    importer.SaveAndReimport();
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }

        // ---- 배치 확인

        /// <summary>씬에 깐 그림이 생성기 결과 그림과 같은지 칸마다 픽셀로 비교한다. 다른 칸 수(0이면 같음)와 설명.</summary>
        public static (int diffCells, string text) Verify(PlacedMap map, Made made)
        {
            if (map == null || map.pictures == null) return (-1, "배치된 맵을 찾지 못했습니다.");
            var level = made.ToLevel();
            int diff = 0, missing = 0, kinds = 0;
            for (int r = 0; r < level.Rows; r++)
                for (int c = 0; c < level.Cols; c++)
                {
                    var at = new Vector3Int(c, level.Rows - 1 - r, 0);
                    bool blocked = map.collision != null && map.collision.GetTile(at) != null;
                    if (map.collision != null && blocked == Tiles.IsOpenText(level.TextAt(r, c))) kinds++;
                    if (!made.HasPictures) continue;
                    var sprite = map.pictures.GetSprite(at);
                    if (sprite == null) { missing++; continue; }
                    if (!SamePixels(sprite, made.Sample.Pictures[level.Images[r, c]])) diff++;
                }
            if (!made.HasPictures)
                return (kinds, kinds == 0 ? "그림 없는 맵: 블록 종류(충돌)가 lvl과 모두 같습니다." : $"충돌 칸이 lvl과 다른 곳 {kinds}칸");
            int bad = diff + missing + kinds;
            string text = bad == 0
                ? $"생성기 결과와 같습니다: {level.Cols}×{level.Rows}칸 모두 같은 그림(픽셀 일치), 막힌 칸도 lvl과 같습니다."
                : $"다른 칸이 있습니다: 그림 다름 {diff}, 그림 없음 {missing}, 충돌 다름 {kinds}";
            return (bad, text);
        }

        static bool SamePixels(Sprite sprite, Texture2D expected)
        {
            var rect = sprite.textureRect;
            if ((int)rect.width != expected.width || (int)rect.height != expected.height) return false;
            Color32[] got;
            try { got = sprite.texture.GetPixels32(); }
            catch (UnityException) { return false; }     // 읽을 수 없는 텍스처
            var want = expected.GetPixels32();
            if (got.Length != want.Length) return false;
            for (int i = 0; i < got.Length; i++)
                if (Math.Abs(got[i].r - want[i].r) > 1 || Math.Abs(got[i].g - want[i].g) > 1 || Math.Abs(got[i].b - want[i].b) > 1 || Math.Abs(got[i].a - want[i].a) > 1)
                    return false;
            return true;
        }

        // ---- 파일

        public static void EnsureFolder(string assetPath)
        {
            string[] parts = assetPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        public static string FullPath(string assetPath) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", assetPath));

        static byte[] Base64Png(string dataUri)
        {
            int comma = dataUri.IndexOf(',');
            return Convert.FromBase64String(dataUri.StartsWith("data:", StringComparison.Ordinal) && comma >= 0 ? dataUri.Substring(comma + 1) : dataUri);
        }

        static string Hash(IEnumerable<string> items)
        {
            using (var md5 = MD5.Create())
            {
                var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", items)));
                return string.Concat(bytes.Take(5).Select(b => b.ToString("x2")));
            }
        }

        static string Safe(string name) => new string((name ?? "").Where(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_').ToArray());
    }
}
