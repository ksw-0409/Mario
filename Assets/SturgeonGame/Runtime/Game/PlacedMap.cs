using System;
using SturgeonGame.Core;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace SturgeonGame
{
    /// <summary>맵 자동 배치 툴이 씬에 깐 맵. 칸마다 블록 종류를 물어볼 수 있다.
    /// 좌표: lvl의 (행 r, 열 c)는 Tilemap 칸 (c, 행 수 - 1 - r)이다. 1칸 = 1유닛이고, 검증 게임(LevelView)과 같은 자리다.</summary>
    [DisallowMultipleComponent]
    public sealed class PlacedMap : MonoBehaviour
    {
        [Tooltip("배치한 맵(sturgeon-map/1 JSON). 타일 그림(tileset)은 빼고 tiles, legend, images, path, seed 등을 담는다.")]
        [TextArea(3, 12)] public string mapJson = "";
        [Tooltip("그림을 칠한 Tilemap")] public Tilemap pictures;
        [Tooltip("막힌 칸(생성기가 지나갈 수 없다고 보는 칸)만 칠한 충돌용 Tilemap")] public Tilemap collision;
        public Transform start, goal;

        [NonSerialized] Level cached;
        [NonSerialized] string cachedJson;

        public Level Level
        {
            get
            {
                if (cached == null || !ReferenceEquals(cachedJson, mapJson))
                {
                    cached = string.IsNullOrEmpty(mapJson) ? null : Level.FromJson(mapJson);
                    cachedJson = mapJson;
                }
                return cached;
            }
        }

        public int Rows => Level?.Rows ?? 0;
        public int Cols => Level?.Cols ?? 0;

        /// <summary>Tilemap 칸 좌표 → lvl 칸.</summary>
        public Cell CellOf(Vector3Int tileCell) => new Cell(Rows - 1 - tileCell.y, tileCell.x);

        /// <summary>lvl 칸 → Tilemap 칸 좌표.</summary>
        public Vector3Int TileCellOf(Cell cell) => new Vector3Int(cell.C, Rows - 1 - cell.R, 0);

        /// <summary>lvl 칸의 월드 좌표 중심.</summary>
        public Vector3 WorldCenter(Cell cell) => transform.TransformPoint(new Vector3(cell.C + 0.5f, Rows - 1 - cell.R + 0.5f, 0));

        /// <summary>월드 좌표가 있는 lvl 칸. 맵 밖이면 false.</summary>
        public bool TryCellAt(Vector3 world, out Cell cell)
        {
            var local = transform.InverseTransformPoint(world);
            cell = new Cell(Rows - 1 - Mathf.FloorToInt(local.y), Mathf.FloorToInt(local.x));
            return Level != null && Level.InBounds(cell.R, cell.C);
        }

        public char TextAt(Cell cell) => Level.TextAt(cell.R, cell.C);

        /// <summary>블록 종류(땅, 벽돌, 아이템, 파이프, 적, 코인, 시작, 끝, 빈칸, 기타 막힘).</summary>
        public TileKind KindAt(Cell cell) => Level.KindOf(Level.TextAt(cell.R, cell.C));

        /// <summary>생성기 규칙으로 지나갈 수 있는 칸인지('-Eo{}'만 열린 칸).</summary>
        public bool IsOpen(Cell cell) => Tiles.IsOpenText(Level.TextAt(cell.R, cell.C));

        /// <summary>칸의 그림 번호(tileset 순서). 그림 없이 만든 맵이면 -1.</summary>
        public int PictureAt(Cell cell) => Level.Images != null ? Level.Images[cell.R, cell.C] : -1;

        [Tooltip("씬 뷰에 생성기가 확인한 시작→끝 경로를 그린다")] public bool showPath;

        // 생성기 그림에는 시작·끝 깃발이 없다(하늘로 칠한다). 웹 편집기처럼 씬 뷰에만 표시한다
        void OnDrawGizmos()
        {
            if (start != null) Flag(start.position, new Color(0.1f, 0.7f, 0.3f));
            if (goal != null) Flag(goal.position, new Color(0.85f, 0.2f, 0.2f));
            var path = showPath ? Level?.GeneratorPath : null;
            if (path == null) return;
            Gizmos.color = new Color(1f, 0.55f, 0f, 0.9f);
            for (int i = 1; i < path.Count; i++) Gizmos.DrawLine(WorldCenter(path[i - 1]), WorldCenter(path[i]));
        }

        static void Flag(Vector3 center, Color color)
        {
            Gizmos.color = color;
            Gizmos.DrawWireCube(center, new Vector3(0.9f, 0.9f, 0));
            Gizmos.DrawLine(center + new Vector3(-0.2f, -0.4f), center + new Vector3(-0.2f, 0.4f));
            Gizmos.DrawLine(center + new Vector3(-0.2f, 0.4f), center + new Vector3(0.3f, 0.2f));
            Gizmos.DrawLine(center + new Vector3(0.3f, 0.2f), center + new Vector3(-0.2f, 0f));
        }
    }
}
