using System;
using System.Collections.Generic;
using SturgeonGame.Core;
using UnityEngine;

namespace SturgeonGame
{
    /// <summary>타일 그림. 맵에 tileset이 있으면 그 PNG를 그대로(점 필터, 1칸 = 1유닛) 쓰고, 없으면 웹 편집기와 같은 색의 단색 그림을 만든다.</summary>
    public static class TileArt
    {
        public const int FallbackSize = 16;
        public static readonly Color Background = Hex("#fbfcfe");

        public static Texture2D DecodePng(string dataUriOrBase64)
        {
            string text = dataUriOrBase64 ?? "";
            int comma = text.IndexOf(',');
            if (text.StartsWith("data:", StringComparison.Ordinal) && comma >= 0) text = text.Substring(comma + 1);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!texture.LoadImage(Convert.FromBase64String(text)))
                throw new FormatException("tileset의 그림을 PNG로 읽을 수 없습니다.");
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            return texture;
        }

        public static Sprite MakeSprite(Texture2D texture, float pixelsPerUnit) =>
            Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), pixelsPerUnit, 0, SpriteMeshType.FullRect);

        /// <summary>tileset을 그림 번호 순서대로 스프라이트로 만든다.</summary>
        public static List<Sprite> TilesetSprites(Level level, List<Texture2D> texturesOut = null)
        {
            var sprites = new List<Sprite>();
            foreach (string item in level.Tileset)
            {
                var texture = DecodePng(item);
                if (texture.width != level.TileSize || texture.height != level.TileSize)
                    Debug.LogWarning($"tileset 그림 크기 {texture.width}×{texture.height}가 tileSize {level.TileSize}와 다릅니다.");
                texturesOut?.Add(texture);
                sprites.Add(MakeSprite(texture, level.TileSize));
            }
            return sprites;
        }

        // ---- 그림이 없을 때 (web/index.html drawTile과 같은 색)

        static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();

        public static Sprite Fallback(char text, TileKind kind)
        {
            string key = text + "/" + kind;
            if (cache.TryGetValue(key, out var sprite) && sprite != null) return sprite;
            var painter = new PixelPainter(FallbackSize);
            switch (text)
            {
                case 'X': painter.Box("#3d5a73", 0, 0, 1, 1); painter.Box("#54748f", 0, 0, 1, .16f); break;
                case 'S':
                    painter.Box("#b4694a", 0, 0, 1, 1); painter.Box("#8f4f36", 0, .46f, 1, .08f); painter.Box("#8f4f36", .46f, 0, .08f, .46f);
                    painter.Box("#8f4f36", .2f, .54f, .08f, .46f); painter.Box("#8f4f36", .72f, .54f, .08f, .46f);
                    break;
                case 'Q': case '?':
                    painter.Box("#f0b429", 0, 0, 1, 1); painter.Box("#c98a0c", 0, .88f, 1, .12f); painter.Diamond("#fff6da", .5f, .45f, .24f, .27f);
                    break;
                case '<': case '>': painter.Box("#6f62b5", 0, 0, 1, 1); painter.Box("#9488d4", 0, 0, 1, .22f); break;
                case '[': painter.Box("#6f62b5", .12f, 0, .88f, 1); painter.Box("#9488d4", .26f, 0, .12f, 1); break;
                case ']': painter.Box("#6f62b5", 0, 0, .88f, 1); break;
                case '{': case '}':
                    painter.Box("#22304f", .24f, .06f, .1f, .94f);
                    painter.Flag(text == '{' ? "#2c8f7b" : "#c2286b", .34f, .06f, .92f, .5f);
                    break;
                case 'E': painter.Circle("#b3261e", .5f, .58f, .4f); painter.Box("#ffffff", .28f, .42f, .14f, .2f); painter.Box("#ffffff", .58f, .42f, .14f, .2f); break;
                case 'o': painter.Circle("#e8a500", .5f, .5f, .3f); painter.Box("#fff6da", .44f, .3f, .12f, .4f); break;
                case '-': return null;
                default:
                    if (kind == TileKind.Air) return null;
                    painter.Box("#7a8696", 0, 0, 1, 1); painter.Box("#9aa5b4", 0, 0, 1, .16f);
                    break;
            }
            sprite = MakeSprite(painter.Finish(), FallbackSize);
            cache[key] = sprite;
            return sprite;
        }

        static Sprite player;

        public static Sprite Player()
        {
            if (player != null) return player;
            var painter = new PixelPainter(FallbackSize);
            painter.Box("#1f7a5c", .18f, .12f, .64f, .88f);
            painter.Box("#ffffff", .3f, .3f, .14f, .2f);
            painter.Box("#ffffff", .56f, .3f, .14f, .2f);
            painter.Box("#22304f", .34f, .36f, .07f, .1f);
            painter.Box("#22304f", .6f, .36f, .07f, .1f);
            painter.Box("#145641", .18f, .86f, .64f, .14f);
            player = MakeSprite(painter.Finish(), FallbackSize);
            return player;
        }

        /// <summary>가로로 이어 붙인 그림 시트(PNG 파일)를 size×size 칸으로 잘라 스프라이트로. 없거나 못 읽으면 null.</summary>
        public static List<Sprite> SheetFrames(string path, int size)
        {
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return null;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!texture.LoadImage(System.IO.File.ReadAllBytes(path))) return null;
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            var frames = new List<Sprite>();
            for (int x = 0; x + size <= texture.width; x += size)
                frames.Add(Sprite.Create(texture, new Rect(x, texture.height - size, size, size), new Vector2(0.5f, 0.5f), size, 0, SpriteMeshType.FullRect));
            return frames;
        }

        static Sprite bullet;

        /// <summary>대포 총알. 오른쪽을 본다(왼쪽으로 갈 때는 flipX).</summary>
        public static Sprite Bullet()
        {
            if (bullet != null) return bullet;
            var painter = new PixelPainter(FallbackSize);
            painter.Box("#22304f", .12f, .25f, .62f, .5f);
            painter.Circle("#22304f", .72f, .5f, .25f);
            painter.Box("#ffffff", .52f, .36f, .1f, .12f);
            painter.Box("#3d5a73", .06f, .2f, .1f, .6f);
            bullet = MakeSprite(painter.Finish(), FallbackSize);
            return bullet;
        }

        static Sprite dot;

        /// <summary>경로 표시용 흰 사각형. 색은 SpriteRenderer.color로 입힌다.</summary>
        public static Sprite Dot()
        {
            if (dot != null) return dot;
            var painter = new PixelPainter(4);
            painter.Box("#ffffff", 0, 0, 1, 1);
            dot = MakeSprite(painter.Finish(), 4);
            return dot;
        }

        public static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out var color) ? color : Color.magenta;

        /// <summary>칸 비율(0~1, 위에서부터)로 도형을 칠하는 작은 그림판.</summary>
        sealed class PixelPainter
        {
            readonly int size;
            readonly Color32[] pixels;

            public PixelPainter(int size)
            {
                this.size = size;
                pixels = new Color32[size * size];
            }

            void Set(int x, int yFromTop, Color color)
            {
                if (x < 0 || x >= size || yFromTop < 0 || yFromTop >= size) return;
                pixels[(size - 1 - yFromTop) * size + x] = color;
            }

            public void Box(string hex, float a, float b, float w, float h)
            {
                var color = Hex(hex);
                int x0 = Mathf.RoundToInt(a * size), x1 = Mathf.RoundToInt((a + w) * size);
                int y0 = Mathf.RoundToInt(b * size), y1 = Mathf.RoundToInt((b + h) * size);
                if (x1 == x0) x1++;
                if (y1 == y0) y1++;
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                        Set(x, y, color);
            }

            public void Circle(string hex, float cx, float cy, float radius)
            {
                var color = Hex(hex);
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float dx = (x + .5f) / size - cx, dy = (y + .5f) / size - cy;
                        if (dx * dx + dy * dy <= radius * radius) Set(x, y, color);
                    }
            }

            public void Diamond(string hex, float cx, float cy, float rx, float ry)
            {
                var color = Hex(hex);
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        if (Mathf.Abs((x + .5f) / size - cx) / rx + Mathf.Abs((y + .5f) / size - cy) / ry <= 1) Set(x, y, color);
            }

            public void Flag(string hex, float left, float topY, float right, float bottomY)
            {
                var color = Hex(hex);
                float mid = (topY + bottomY) / 2, half = (bottomY - topY) / 2;
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float u = (x + .5f) / size, v = (y + .5f) / size;
                        if (u < left || u > right || half <= 0) continue;
                        float t = (u - left) / (right - left);
                        if (Mathf.Abs(v - mid) <= half * (1 - t)) Set(x, y, color);
                    }
            }

            public Texture2D Finish()
            {
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                texture.SetPixels32(pixels);
                texture.Apply();
                return texture;
            }
        }
    }
}
