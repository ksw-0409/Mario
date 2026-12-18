using System.Collections.Generic;
using System.Linq;

namespace SturgeonGame.Core
{
    public enum MoveType { Fall, FallSide, Walk, Jump }

    /// <summary>이동 하나 = (도착 칸, 지나는 동안 비어 있어야 할 칸들, 막혀 있어야 할 칸들). 모두 현재 칸 기준 (행, 열) 차이, 행은 아래로 증가.
    /// ai_sturgeon/sturgeon_core/moves.py의 platform_moves()를 그대로 옮겼다. Sturgeon 원본(util_reach.py)의 플랫포머 규칙과 같다.</summary>
    public sealed class Move
    {
        public readonly Cell Dest;
        public readonly Cell[] NeedOpen;
        public readonly Cell[] NeedClosed;
        public readonly MoveType Type;
        public readonly int Arc;        // 점프 궤적 번호(0, 1). 점프가 아니면 -1
        public readonly int Side;       // 1 오른쪽, -1 왼쪽, 0 제자리
        public readonly int ArcIndex;   // 궤적에서 몇 번째 점에 멈추는지(0부터)

        public Move(Cell dest, Cell[] needOpen, Cell[] needClosed, MoveType type, int arc, int side, int arcIndex)
        {
            Dest = dest; NeedOpen = needOpen; NeedClosed = needClosed; Type = type; Arc = arc; Side = side; ArcIndex = arcIndex;
        }

        internal string Key => $"{Dest}|{string.Join(",", NeedOpen)}|{string.Join(",", NeedClosed)}";

        public override string ToString() => Type == MoveType.Jump ? $"Jump{Arc}[{ArcIndex}]→{Dest}" : $"{Type}→{Dest}";
    }

    public static class Moves
    {
        /// <summary>moves.py의 JUMP_ARCS. 0: 높이 점프(위로 4칸, 맨 위에서 옆으로 1칸), 1: 멀리 점프(4칸 오르며 옆으로 4칸).</summary>
        public static readonly Cell[][] JumpArcs =
        {
            new[] { new Cell(-1, 0), new Cell(-2, 0), new Cell(-3, 0), new Cell(-4, 0), new Cell(-4, 1) },
            new[] { new Cell(-1, 0), new Cell(-1, 1), new Cell(-2, 1), new Cell(-2, 2), new Cell(-3, 2), new Cell(-3, 3), new Cell(-4, 3), new Cell(-4, 4) },
        };

        static readonly Cell[] Below = { new Cell(1, 0) };
        static readonly Cell[] None = new Cell[0];

        static List<Move> platform;

        /// <summary>platform_moves()와 같은 순서, 같은 중복 제거. 순서가 같아야 최단 경로도 생성기와 같은 길이 나온다.</summary>
        public static IReadOnlyList<Move> Platform
        {
            get
            {
                if (platform != null) return platform;
                var list = new List<Move>
                {
                    new Move(new Cell(1, 0), None, None, MoveType.Fall, -1, 0, 0),
                    new Move(new Cell(1, 1), new[] { new Cell(1, 0) }, None, MoveType.FallSide, -1, 1, 0),
                    new Move(new Cell(1, -1), new[] { new Cell(1, 0) }, None, MoveType.FallSide, -1, -1, 0),
                    new Move(new Cell(0, 1), None, Below, MoveType.Walk, -1, 1, 0),
                    new Move(new Cell(0, -1), None, Below, MoveType.Walk, -1, -1, 0),
                };
                for (int arc = 0; arc < JumpArcs.Length; arc++)
                {
                    foreach (int side in new[] { 1, -1 })
                    {
                        var points = ArcPoints(arc, side);
                        for (int ii = 0; ii < points.Length; ii++)
                            list.Add(new Move(points[ii], points.Take(ii).ToArray(), Below, MoveType.Jump, arc, points[ii].C == 0 ? 0 : side, ii));
                    }
                }
                var seen = new HashSet<string>();
                platform = list.Where(move => seen.Add(move.Key)).ToList();   // dict.fromkeys: 처음 나온 것을 남긴다
                return platform;
            }
        }

        public static Cell[] ArcPoints(int arc, int side) =>
            JumpArcs[arc].Select(point => new Cell(point.R, side * point.C)).ToArray();

        /// <summary>from에서 move를 쓸 수 있는가. 맵 밖 칸이 하나라도 걸리면 쓸 수 없다(생성기는 그런 간선을 만들지 않는다).</summary>
        public static bool CanUse(IGrid grid, Cell from, Move move, EnemyRule rule = EnemyRule.Passable)
        {
            var dest = new Cell(from.R + move.Dest.R, from.C + move.Dest.C);
            if (!grid.InBounds(dest.R, dest.C) || !grid.IsPassable(dest.R, dest.C, rule)) return false;
            foreach (var d in move.NeedOpen)
            {
                int r = from.R + d.R, c = from.C + d.C;
                if (!grid.InBounds(r, c) || !grid.IsPassable(r, c, rule)) return false;
            }
            foreach (var d in move.NeedClosed)
            {
                int r = from.R + d.R, c = from.C + d.C;
                if (!grid.InBounds(r, c) || grid.IsOpen(r, c)) return false;
            }
            return true;
        }

        public static Cell Apply(Cell from, Move move) => new Cell(from.R + move.Dest.R, from.C + move.Dest.C);

        /// <summary>from → to로 가는, 지금 쓸 수 있는 이동. 없으면 null.</summary>
        public static Move Find(IGrid grid, Cell from, Cell to, EnemyRule rule = EnemyRule.Passable)
        {
            foreach (var move in Platform)
                if (from.R + move.Dest.R == to.R && from.C + move.Dest.C == to.C && CanUse(grid, from, move, rule))
                    return move;
            return null;
        }

        /// <summary>발밑이 맵 안의 막힌 칸인가(서 있는가).</summary>
        public static bool IsStanding(IGrid grid, Cell at) => grid.InBounds(at.R + 1, at.C) && !grid.IsOpen(at.R + 1, at.C);
    }

    /// <summary>적을 어떻게 다루는가.</summary>
    public enum EnemyRule
    {
        /// <summary>생성기 규칙: 적 칸은 빈 칸처럼 지나간다.</summary>
        Passable,
        /// <summary>적 칸에 들어가지 않는다(지나는 칸에도 없어야 함). 적 위에 설 수는 없다.</summary>
        Avoid,
    }

    /// <summary>이동 판정에 쓰는 격자.</summary>
    public interface IGrid
    {
        int Rows { get; }
        int Cols { get; }
        bool InBounds(int r, int c);
        /// <summary>생성기 기준 열린 칸인가('-Eo{}').</summary>
        bool IsOpen(int r, int c);
        /// <summary>규칙에 따라 들어갈 수 있는가.</summary>
        bool IsPassable(int r, int c, EnemyRule rule);
    }
}
