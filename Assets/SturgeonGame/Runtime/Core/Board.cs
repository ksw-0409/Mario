using System.Collections.Generic;

namespace SturgeonGame.Core
{
    /// <summary>게임 중의 맵. 밟은 적과 먹은 동전은 빈 칸('-')으로 바뀐다. 셋 다 열린 칸이라 도달성은 변하지 않는다.</summary>
    public sealed class Board : IGrid
    {
        public readonly Level Level;
        readonly char[,] texts;

        public Board(Level level)
        {
            Level = level;
            texts = (char[,])level.Texts.Clone();
        }

        public int Rows => Level.Rows;
        public int Cols => Level.Cols;
        public char this[int r, int c] => texts[r, c];
        public char this[Cell cell] => texts[cell.R, cell.C];

        public void Clear(Cell cell) => texts[cell.R, cell.C] = Tiles.Empty;

        public bool InBounds(int r, int c) => r >= 0 && r < Rows && c >= 0 && c < Cols;
        public bool IsOpen(int r, int c) => Tiles.IsOpenText(texts[r, c]);

        public bool IsPassable(int r, int c, EnemyRule rule) =>
            IsOpen(r, c) && !(rule == EnemyRule.Avoid && texts[r, c] == Tiles.Enemy);
    }

    public static class Pathfinder
    {
        /// <summary>시작에서 끝까지 가장 적은 이동으로 가는 칸 목록. generator.py get_path()와 같은 너비 우선 탐색이다. 없으면 null.</summary>
        public static List<Cell> ShortestPath(IGrid grid, Cell begin, Cell end, EnemyRule rule = EnemyRule.Passable)
        {
            var moves = ShortestMoves(grid, begin, end, rule);
            if (moves == null) return null;
            var path = new List<Cell> { begin };
            var at = begin;
            foreach (var move in moves)
            {
                at = Moves.Apply(at, move);
                path.Add(at);
            }
            return path;
        }

        /// <summary>최단 경로의 이동 목록. 시작이 곧 끝이면 빈 목록, 길이 없으면 null.</summary>
        public static List<Move> ShortestMoves(IGrid grid, Cell begin, Cell end, EnemyRule rule = EnemyRule.Passable)
        {
            var cameFrom = new Dictionary<Cell, (Cell from, Move move)>();
            var queue = new Queue<Cell>();
            cameFrom[begin] = (begin, null);
            queue.Enqueue(begin);
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                if (node == end)
                {
                    var moves = new List<Move>();
                    while (node != begin)
                    {
                        var step = cameFrom[node];
                        moves.Add(step.move);
                        node = step.from;
                    }
                    moves.Reverse();
                    return moves;
                }
                foreach (var move in Moves.Platform)
                {
                    var dest = Moves.Apply(node, move);
                    if (cameFrom.ContainsKey(dest) || !Moves.CanUse(grid, node, move, rule)) continue;
                    cameFrom[dest] = (node, move);
                    queue.Enqueue(dest);
                }
            }
            return null;
        }

        /// <summary>begin에서 갈 수 있는 모든 칸.</summary>
        public static HashSet<Cell> Reachable(IGrid grid, Cell begin, EnemyRule rule = EnemyRule.Passable)
        {
            var seen = new HashSet<Cell> { begin };
            var queue = new Queue<Cell>();
            queue.Enqueue(begin);
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                foreach (var move in Moves.Platform)
                {
                    var dest = Moves.Apply(node, move);
                    if (!seen.Contains(dest) && Moves.CanUse(grid, node, move, rule))
                    {
                        seen.Add(dest);
                        queue.Enqueue(dest);
                    }
                }
            }
            return seen;
        }

        /// <summary>end에 갈 수 있는 모든 칸(거꾸로 탐색). "여기서 실수하면 끝장인가"를 볼 때 쓴다.</summary>
        public static HashSet<Cell> CanReach(IGrid grid, Cell end, EnemyRule rule = EnemyRule.Passable)
        {
            // 칸 수가 1000개 안팎이라 모든 칸에서 한 번씩 이동을 확인해 역방향 간선을 만든다
            var incoming = new Dictionary<Cell, List<Cell>>();
            for (int r = 0; r < grid.Rows; r++)
                for (int c = 0; c < grid.Cols; c++)
                {
                    var from = new Cell(r, c);
                    if (!grid.IsPassable(r, c, rule)) continue;
                    foreach (var move in Moves.Platform)
                    {
                        if (!Moves.CanUse(grid, from, move, rule)) continue;
                        var dest = Moves.Apply(from, move);
                        if (!incoming.TryGetValue(dest, out var list)) incoming[dest] = list = new List<Cell>();
                        list.Add(from);
                    }
                }
            var seen = new HashSet<Cell> { end };
            var queue = new Queue<Cell>();
            queue.Enqueue(end);
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                if (!incoming.TryGetValue(node, out var sources)) continue;
                foreach (var from in sources)
                    if (seen.Add(from)) queue.Enqueue(from);
            }
            return seen;
        }

    }

    /// <summary>바뀌지 않는 원래 맵을 격자로 볼 때.</summary>
    public sealed class LevelGrid : IGrid
    {
        public readonly Level Level;
        public LevelGrid(Level level) { Level = level; }
        public int Rows => Level.Rows;
        public int Cols => Level.Cols;
        public bool InBounds(int r, int c) => Level.InBounds(r, c);
        public bool IsOpen(int r, int c) => Tiles.IsOpenText(Level.Texts[r, c]);
        public bool IsPassable(int r, int c, EnemyRule rule) =>
            IsOpen(r, c) && !(rule == EnemyRule.Avoid && Level.Texts[r, c] == Tiles.Enemy);
    }
}
