using System;
using System.Collections.Generic;
using SturgeonGame.Core;
using UnityEngine;

namespace SturgeonGame
{
    /// <summary>"Unity에 배치한 맵이 생성기 결과 그림과 같은가" 검사.
    /// 기준 그림은 웹 편집기의 "이미지 저장" PNG(격자·경로 없이 tileSize 원본 크기)다.</summary>
    public static class PictureCheck
    {
        public struct Result
        {
            public bool SizeMatches;
            public int Width, Height, ExpectedWidth, ExpectedHeight;
            public double SameShare;     // 색 차이가 tolerance 이하인 픽셀 비율
            public int MaxDiff;          // 가장 큰 채널 차이(0~255)
            public int DiffCells;        // 다른 픽셀이 하나라도 있는 칸 수
            public string Text => !SizeMatches
                ? $"크기가 다름: 기준 {ExpectedWidth}×{ExpectedHeight}, 비교 {Width}×{Height}"
                : $"같은 픽셀 {SameShare * 100:0.###}%, 다른 칸 {DiffCells}개, 최대 차이 {MaxDiff}";
        }

        /// <summary>tileset과 images로 맵 그림을 픽셀 단위로 합성한다(씬과 무관하게 데이터만으로).</summary>
        public static Texture2D Compose(Level level, IReadOnlyList<Texture2D> pictures = null)
        {
            if (!level.HasPictures) throw new InvalidOperationException("이 맵에는 images와 tileset이 없어 합성할 수 없습니다.");
            var owned = pictures == null;
            var list = new List<Texture2D>();
            if (owned) foreach (var item in level.Tileset) list.Add(TileArt.DecodePng(item));
            else list.AddRange(pictures);
            try
            {
                int size = level.TileSize, width = level.Cols * size, height = level.Rows * size;
                var result = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                var pixels = new Color32[width * height];
                var cache = new Dictionary<int, Color32[]>();
                for (int r = 0; r < level.Rows; r++)
                    for (int c = 0; c < level.Cols; c++)
                    {
                        int index = level.Images[r, c];
                        if (!cache.TryGetValue(index, out var source)) cache[index] = source = list[index].GetPixels32();
                        int baseY = (level.Rows - 1 - r) * size;   // 텍스처의 y는 아래에서 위로
                        for (int y = 0; y < size; y++)
                            Array.Copy(source, y * size, pixels, (baseY + y) * width + c * size, size);
                    }
                result.SetPixels32(pixels);
                result.Apply();
                return result;
            }
            finally
            {
                if (owned) foreach (var texture in list) Kill(texture);
            }
        }

        /// <summary>씬에 놓인 스프라이트를 맵 크기 그대로(1칸 = tileSize 픽셀) 카메라로 찍는다. 표시(깃발, 경로, 플레이어)는 잠시 숨긴다.</summary>
        public static Texture2D RenderScene(LevelView view, int tileSize)
        {
            var level = view.Level;
            int width = level.Cols * tileSize, height = level.Rows * tileSize;
            var go = new GameObject("Picture check camera");
            var camera = go.AddComponent<Camera>();
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previous = RenderTexture.active;
            try
            {
                go.transform.position = new Vector3(view.transform.position.x + level.Cols / 2f, view.transform.position.y + level.Rows / 2f, -10);
                camera.orthographic = true;
                camera.orthographicSize = level.Rows / 2f;
                camera.aspect = (float)level.Cols / level.Rows;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = TileArt.Background;
                camera.targetTexture = rt;
                camera.enabled = false;
                camera.Render();
                RenderTexture.active = rt;
                var shot = new Texture2D(width, height, TextureFormat.RGBA32, false);
                shot.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                shot.Apply();
                return shot;
            }
            finally
            {
                RenderTexture.active = previous;
                camera.targetTexture = null;
                rt.Release();
                Kill(rt);
                Kill(go);
            }
        }

        public static void Kill(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        public static Texture2D LoadPng(byte[] bytes)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!texture.LoadImage(bytes)) throw new FormatException("PNG를 읽을 수 없습니다.");
            return texture;
        }

        public static Result Compare(Texture2D expected, Texture2D actual, int tileSize, int tolerance = 2)
        {
            var result = new Result { ExpectedWidth = expected.width, ExpectedHeight = expected.height, Width = actual.width, Height = actual.height };
            result.SizeMatches = expected.width == actual.width && expected.height == actual.height;
            if (!result.SizeMatches) return result;
            var a = expected.GetPixels32();
            var b = actual.GetPixels32();
            int same = 0, width = expected.width;
            var diffCells = new HashSet<int>();
            for (int i = 0; i < a.Length; i++)
            {
                // 투명 픽셀은 색이 의미 없으니 둘 다 투명이면 같다고 본다
                int diff = a[i].a == 0 && b[i].a == 0 ? 0 : Math.Max(Math.Max(Math.Abs(a[i].r - b[i].r), Math.Abs(a[i].g - b[i].g)), Math.Max(Math.Abs(a[i].b - b[i].b), Math.Abs(a[i].a - b[i].a)));
                result.MaxDiff = Math.Max(result.MaxDiff, diff);
                if (diff <= tolerance) same++;
                else if (tileSize > 0) diffCells.Add((i / width / tileSize) * 100000 + (i % width) / tileSize);
            }
            result.SameShare = a.Length == 0 ? 1 : (double)same / a.Length;
            result.DiffCells = diffCells.Count;
            return result;
        }
    }
}
