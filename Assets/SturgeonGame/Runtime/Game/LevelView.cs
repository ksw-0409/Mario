using System.Collections.Generic;
using System.Linq;
using SturgeonGame.Core;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace SturgeonGame
{
    /// <summary>맵을 씬에 배치한다. 칸 (행 r, 열 c) → 월드 (c + 0.5, 행수 − 1 − r + 0.5), 1칸 = 1유닛.
    /// 맵에 images + tileset이 있으면 칸마다 생성기가 고른 그림을 그대로 놓는다(웹 편집기의 "이미지 저장"과 같은 그림).</summary>
    public sealed class LevelView : MonoBehaviour
    {
        public const int OrderTiles = 0, OrderMarkers = 10, OrderPath = 20, OrderTrail = 21, OrderActors = 25, OrderPlayer = 30;

        public Level Level { get; private set; }
        public bool UsesPictures { get; private set; }
        public Transform Player { get; private set; }

        SpriteRenderer[,] cells;
        readonly List<GameObject> markers = new List<GameObject>();
        Transform pathRoot, trailRoot, tileRoot, actorRoot;
        SpriteRenderer playerRenderer;
        Sprite[,] cellPictures;   // 칸별 그림(tileset이나 씬에 배치한 Tilemap에서). null이면 단색 그림
        readonly List<Texture2D> pictureTextures = new List<Texture2D>();
        Sprite airPicture;
        Material material;

        public IReadOnlyList<Texture2D> PictureTextures => pictureTextures;

        public static Vector3 CellCenter(Level level, Cell cell) => new Vector3(cell.C + 0.5f, level.Rows - 1 - cell.R + 0.5f, 0);

        /// <summary>맵을 그린다. borrowed가 있으면(맵 자동 배치 툴로 씬에 깐 맵) 칸 그림을 그 Tilemap에서 가져온다.</summary>
        public void Build(Level level, bool showMarkers, Tilemap borrowed = null)
        {
            Clear();
            Level = level;
            material = SpriteMaterial();
            tileRoot = Child("Tiles");
            pathRoot = Child("Generator path");
            trailRoot = Child("Trail");
            actorRoot = Child("Actors");

            UsesPictures = false;
            cellPictures = null;
            airPicture = null;
            pictureTextures.Clear();
            if (borrowed != null)
            {
                cellPictures = new Sprite[level.Rows, level.Cols];
                for (int r = 0; r < level.Rows; r++)
                    for (int c = 0; c < level.Cols; c++)
                        cellPictures[r, c] = borrowed.GetSprite(new Vector3Int(c, level.Rows - 1 - r, 0));
                UsesPictures = true;
            }
            else if (level.HasPictures)
            {
                try
                {
                    var pictures = TileArt.TilesetSprites(level, pictureTextures);
                    cellPictures = new Sprite[level.Rows, level.Cols];
                    for (int r = 0; r < level.Rows; r++)
                        for (int c = 0; c < level.Cols; c++)
                        {
                            int index = level.Images[r, c];
                            cellPictures[r, c] = index >= 0 && index < pictures.Count ? pictures[index] : null;
                        }
                    UsesPictures = true;
                }
                catch (System.Exception err)
                {
                    Debug.LogWarning($"tileset을 읽지 못해 단색 블록으로 그립니다: {err.Message}");
                }
            }
            if (UsesPictures)
            {
                // 밟은 적 자리를 채울 하늘 그림: 빈 칸('-')에 가장 많이 쓰인 그림
                var counts = new Dictionary<Sprite, int>();
                for (int r = 0; r < level.Rows; r++)
                    for (int c = 0; c < level.Cols; c++)
                        if (level.Texts[r, c] == Tiles.Empty && cellPictures[r, c] != null)
                        {
                            counts.TryGetValue(cellPictures[r, c], out int n);
                            counts[cellPictures[r, c]] = n + 1;
                        }
                airPicture = counts.Count == 0 ? null : counts.OrderByDescending(pair => pair.Value).First().Key;
            }

            cells = new SpriteRenderer[level.Rows, level.Cols];
            for (int r = 0; r < level.Rows; r++)
                for (int c = 0; c < level.Cols; c++)
                {
                    var cell = new Cell(r, c);
                    var renderer = NewSprite(tileRoot, $"{r},{c} {level.Texts[r, c]}", CellCenter(level, cell), OrderTiles);
                    cells[r, c] = renderer;
                    SetCellSprite(cell, level.Texts[r, c]);
                }

            // 시작과 끝 표시. 생성기 그림에는 시작과 끝이 하늘로 칠해져 있어서(웹도 깃발을 덧그린다) 따로 올린다
            AddMarker(level.FindStart(), '{');
            AddMarker(level.FindGoal(), '}');
            SetMarkersVisible(showMarkers);

            var player = new GameObject("Player");
            player.transform.SetParent(transform, false);
            playerRenderer = player.AddComponent<SpriteRenderer>();
            playerRenderer.sprite = TileArt.Player();
            playerRenderer.sortingOrder = OrderPlayer;
            if (material != null) playerRenderer.sharedMaterial = material;
            Player = player.transform;
            Player.localPosition = CellCenter(level, level.FindStart());
        }

        void SetCellSprite(Cell cell, char text)
        {
            var renderer = cells[cell.R, cell.C];
            if (UsesPictures)
                renderer.sprite = cellPictures[cell.R, cell.C];
            else
            {
                renderer.sprite = TileArt.Fallback(text, Level.KindOf(text));
            }
        }

        /// <summary>밟은 적, 먹은 동전 자리를 빈 칸으로 바꿔 그린다.</summary>
        public void ClearCell(Cell cell)
        {
            if (!Level.InBounds(cell.R, cell.C)) return;
            var renderer = cells[cell.R, cell.C];
            if (!UsesPictures) { renderer.sprite = null; return; }
            // 바로 위 칸이 빈 칸이면 그 그림(하늘이 이어지게), 아니면 가장 흔한 하늘 그림
            renderer.sprite = cell.R > 0 && Level.Texts[cell.R - 1, cell.C] == Tiles.Empty && cellPictures[cell.R - 1, cell.C] != null
                ? cellPictures[cell.R - 1, cell.C] : airPicture;
        }

        public void SetPlayer(Cell cell)
        {
            Player.localPosition = CellCenter(Level, cell);
            if (playerRenderer == null) return;
            playerRenderer.flipX = false;
            if (playerFrames != null && playerFrames.Count > 0) playerRenderer.sprite = playerFrames[0];
        }

        /// <summary>연속 물리 좌표(픽셀, 한 칸 16, y 아래로, 발밑 가운데)를 월드 좌표(1칸 = 1유닛, 그림 가운데)로.</summary>
        public Vector3 PixelToWorld(float x, float y) => new Vector3(x / ArcadeSim.Tile, Level.Rows - (y + 1) / ArcadeSim.Tile + 0.5f, 0);

        public void SetPlayerPixel(float x, float y, bool faceLeft, int frame = 0)
        {
            Player.localPosition = PixelToWorld(x, y);
            if (playerRenderer == null) return;
            playerRenderer.flipX = faceLeft;
            if (playerFrames != null && playerFrames.Count > 0) playerRenderer.sprite = playerFrames[Mathf.Clamp(frame, 0, playerFrames.Count - 1)];
        }

        List<Sprite> playerFrames;

        /// <summary>플레이어 그림을 시트의 칸들로 바꾼다(0번이 서 있는 그림, 오른쪽을 봄). null이면 기본 그림.</summary>
        public void SetPlayerFrames(List<Sprite> frames)
        {
            playerFrames = frames;
            if (playerRenderer != null) playerRenderer.sprite = frames != null && frames.Count > 0 ? frames[0] : TileArt.Player();
        }

        /// <summary>칸에 지금 그려진 그림. 걷기 시작한 적의 그림으로 쓴다.</summary>
        public Sprite SpriteAt(Cell cell) => cells != null && Level.InBounds(cell.R, cell.C) ? cells[cell.R, cell.C].sprite : null;

        /// <summary>움직이는 적 하나를 그릴 스프라이트. Build/Clear 때 함께 지워진다.</summary>
        public SpriteRenderer AddActor(string name, Sprite sprite)
        {
            var renderer = NewSprite(actorRoot, name, Vector3.zero, OrderActors);
            renderer.sprite = sprite;
            return renderer;
        }

        public void SetPlayerVisible(bool visible) => Player.gameObject.SetActive(visible);

        public void SetMarkersVisible(bool visible)
        {
            foreach (var marker in markers) marker.SetActive(visible);
        }

        public void ShowGeneratorPath(IList<Cell> path, bool visible)
        {
            ClearChildren(pathRoot);
            if (!visible || path == null) return;
            foreach (var cell in path)
            {
                var dot = NewSprite(pathRoot, "path", CellCenter(Level, cell), OrderPath);
                dot.sprite = TileArt.Dot();
                dot.color = new Color(0.17f, 0.56f, 0.48f, 0.85f);
                dot.transform.localScale = Vector3.one * 0.35f;
            }
        }

        public void ClearTrail() => ClearChildren(trailRoot);

        public void AddTrail(Cell cell, Color color)
        {
            var dot = NewSprite(trailRoot, "trail", CellCenter(Level, cell), OrderTrail);
            dot.sprite = TileArt.Dot();
            dot.color = color;
            dot.transform.localScale = Vector3.one * 0.2f;
        }

        public void SetTrailVisible(bool visible) => trailRoot.gameObject.SetActive(visible);

        void AddMarker(Cell cell, char text)
        {
            var renderer = NewSprite(transform, text == '{' ? "Start" : "Goal", CellCenter(Level, cell), OrderMarkers);
            renderer.sprite = TileArt.Fallback(text, Level.KindOf(text));
            markers.Add(renderer.gameObject);
        }

        SpriteRenderer NewSprite(Transform parent, string name, Vector3 position, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            var renderer = go.AddComponent<SpriteRenderer>();
            renderer.sortingOrder = order;
            if (material != null) renderer.sharedMaterial = material;
            return renderer;
        }

        Transform Child(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            return go.transform;
        }

        static void ClearChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--) Destroy(parent.GetChild(i).gameObject);
        }

        public void Clear()
        {
            for (int i = transform.childCount - 1; i >= 0; i--) Destroy(transform.GetChild(i).gameObject);
            markers.Clear();
            foreach (var texture in pictureTextures) if (texture != null) Destroy(texture);
            pictureTextures.Clear();
            cells = null;
        }

        static Material spriteMaterial;

        /// <summary>조명 영향 없이 그림 색을 그대로 내는 URP 2D 스프라이트 재질. 못 찾으면 null(기본 재질 사용).</summary>
        public static Material SpriteMaterial()
        {
            if (spriteMaterial != null) return spriteMaterial;
            var shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
            if (shader != null) spriteMaterial = new Material(shader) { name = "Sturgeon Sprite Unlit" };
            return spriteMaterial;
        }
    }
}
