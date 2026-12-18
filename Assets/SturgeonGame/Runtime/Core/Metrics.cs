using System.Collections.Generic;
using System.Linq;

namespace SturgeonGame.Core
{
    /// <summary>맵 하나의 정적·동적 검증 지표.</summary>
    public sealed class LevelReport
    {
        public string Name = "";
        public int Rows, Cols;
        public Dictionary<TileKind, int> Counts = new Dictionary<TileKind, int>();
        public int GapCells, Pits, EnemiesInAir;

        // 도달성
        public bool ReachableIgnoringEnemies;   // 생성기가 보장하는 것
        public bool ReachableAvoidingEnemies;   // 적에 한 번도 닿지 않고
        public int ShortestMoves = -1, ShortestJumps = -1, EnemiesOnShortestPath = -1;
        public int RiskyChoices;                // 최단 경로의 각 칸에서, 고르면 끝에 못 가게 되는 다른 이동의 수 합
        public double DeadEndShare;             // 시작에서 갈 수 있는 칸 중 끝에 못 가는 칸의 비율

        // 생성기 경로(JSON에 path가 있을 때)
        public bool HasGeneratorPath;
        public bool GeneratorPathLegal;
        public int GeneratorPathMoves = -1;
        public bool GeneratorPathSameAsShortest;
        public string GeneratorPathNote = "";

        // 봇
        public RunResult Replay, Search, SearchWithEnemies;
        public Bots.Summary Noisy;
        public double NoiseRate;

        public static readonly string[] CsvHeader =
        {
            "name", "rows", "cols", "seed", "difficulty", "params", "ground", "brick", "item", "pipe_cells", "enemy", "coin", "gap_cells", "pits", "enemies_in_air",
            "reachable", "reachable_avoiding_enemies", "shortest_moves", "shortest_jumps", "enemies_on_path", "risky_choices", "dead_end_share",
            "generator_path", "generator_path_legal", "generator_path_moves", "generator_path_same",
            "replay_clear", "search_clear", "search_enemies_clear", "search_enemies_reason",
            "noise_rate", "noise_trials", "noise_clear_rate", "noise_mean_moves", "noise_pit", "noise_enemy", "noise_stuck", "rule_violations",
        };
    }

    public static class Metrics
    {
        public static LevelReport Analyze(Level level, double noiseRate = 0.15, int noiseTrials = 100)
        {
            var report = new LevelReport { Name = level.Name, Rows = level.Rows, Cols = level.Cols, NoiseRate = noiseRate };
            var grid = new LevelGrid(level);
            for (int r = 0; r < level.Rows; r++)
                for (int c = 0; c < level.Cols; c++)
                {
                    var kind = level.KindOf(level.Texts[r, c]);
                    report.Counts.TryGetValue(kind, out int count);
                    report.Counts[kind] = count + 1;
                    if (level.Texts[r, c] == Tiles.Enemy && r + 1 < level.Rows && Tiles.IsOpenText(level.Texts[r + 1, c]))
                        report.EnemiesInAir++;
                }
            int floor = level.Rows - 1;
            bool inPit = false;
            for (int c = 0; c < level.Cols; c++)
            {
                bool open = Tiles.IsOpenText(level.Texts[floor, c]);
                if (open) report.GapCells++;
                if (open && !inPit) report.Pits++;
                inPit = open;
            }

            var start = level.FindStart();
            var goal = level.FindGoal();
            var moves = Pathfinder.ShortestMoves(grid, start, goal, EnemyRule.Passable);
            report.ReachableIgnoringEnemies = moves != null;
            report.ReachableAvoidingEnemies = Pathfinder.ShortestMoves(grid, start, goal, EnemyRule.Avoid) != null;
            var shortest = moves == null ? null : Pathfinder.ShortestPath(grid, start, goal);
            if (moves != null)
            {
                report.ShortestMoves = moves.Count;
                report.ShortestJumps = moves.Count(move => move.Type == MoveType.Jump);
                report.EnemiesOnShortestPath = CellsTouched(start, moves).Count(cell => level.Texts[cell.R, cell.C] == Tiles.Enemy);

                var good = Pathfinder.CanReach(grid, goal);
                var reachable = Pathfinder.Reachable(grid, start);
                report.DeadEndShare = reachable.Count == 0 ? 0 : (double)reachable.Count(cell => !good.Contains(cell)) / reachable.Count;
                var at = start;
                foreach (var move in moves)
                {
                    foreach (var other in Moves.Platform)
                        if (other != move && Moves.CanUse(grid, at, other) && !good.Contains(Moves.Apply(at, other)))
                            report.RiskyChoices++;
                    at = Moves.Apply(at, move);
                }
            }

            if (level.GeneratorPath != null)
            {
                report.HasGeneratorPath = true;
                var path = level.GeneratorPath;
                report.GeneratorPathMoves = path.Count - 1;
                report.GeneratorPathLegal = path.Count > 0 && path[0] == start && path[path.Count - 1] == goal;
                if (!report.GeneratorPathLegal) report.GeneratorPathNote = $"경로의 처음/끝 {(path.Count > 0 ? path[0].ToString() : "-")}/{(path.Count > 0 ? path[path.Count - 1].ToString() : "-")}이 시작 {start}/끝 {goal}과 다릅니다.";
                for (int i = 0; i + 1 < path.Count && report.GeneratorPathLegal; i++)
                    if (Moves.Find(grid, path[i], path[i + 1]) == null)
                    {
                        report.GeneratorPathLegal = false;
                        report.GeneratorPathNote = $"{i + 1}번째 이동 {path[i]}→{path[i + 1]}은 이동 규칙에 없습니다.";
                    }
                report.GeneratorPathSameAsShortest = shortest != null && shortest.SequenceEqual(path);
                report.Replay = Bots.ReplayPath(level, path, false);
            }
            else if (shortest != null)
            {
                report.Replay = Bots.ReplayPath(level, shortest, false);
            }

            report.Search = Bots.Search(level, false);
            report.SearchWithEnemies = Bots.Search(level, true);
            if (noiseTrials > 0) report.Noisy = Bots.RunNoisy(level, noiseRate, noiseTrials, true);
            return report;
        }

        /// <summary>이동들이 지나는 모든 칸(점프 궤적의 중간 점 포함, 시작 제외).</summary>
        public static IEnumerable<Cell> CellsTouched(Cell start, IEnumerable<Move> moves)
        {
            var at = start;
            foreach (var move in moves)
            {
                if (move.Type == MoveType.Jump)
                    foreach (var d in move.NeedOpen)
                        yield return new Cell(at.R + d.R, at.C + d.C);
                at = Moves.Apply(at, move);
                yield return at;
            }
        }

        public static string[] CsvRow(LevelReport report, Level level)
        {
            string B(bool value) => value ? "1" : "0";
            string F(double value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            int Count(TileKind kind) => report.Counts.TryGetValue(kind, out int n) ? n : 0;
            int Reason(EndReason reason) => report.Noisy != null && report.Noisy.Reasons.TryGetValue(reason, out int n) ? n : 0;
            int violations = (report.Replay?.Sim.RuleViolations ?? 0) + (report.Search?.Sim.RuleViolations ?? 0) + (report.SearchWithEnemies?.Sim.RuleViolations ?? 0);
            return new[]
            {
                report.Name, report.Rows.ToString(), report.Cols.ToString(), level.Seed?.ToString() ?? "", level.Difficulty?.ToString() ?? "", Level.ParamsText(level.Params),
                Count(TileKind.Ground).ToString(), Count(TileKind.Brick).ToString(), Count(TileKind.Item).ToString(), Count(TileKind.Pipe).ToString(),
                Count(TileKind.Enemy).ToString(), Count(TileKind.Coin).ToString(), report.GapCells.ToString(), report.Pits.ToString(), report.EnemiesInAir.ToString(),
                B(report.ReachableIgnoringEnemies), B(report.ReachableAvoidingEnemies), report.ShortestMoves.ToString(), report.ShortestJumps.ToString(),
                report.EnemiesOnShortestPath.ToString(), report.RiskyChoices.ToString(), F(report.DeadEndShare),
                B(report.HasGeneratorPath), report.HasGeneratorPath ? B(report.GeneratorPathLegal) : "", report.GeneratorPathMoves.ToString(),
                report.HasGeneratorPath ? B(report.GeneratorPathSameAsShortest) : "",
                report.Replay == null ? "" : B(report.Replay.Cleared), B(report.Search?.Cleared ?? false), B(report.SearchWithEnemies?.Cleared ?? false),
                report.SearchWithEnemies?.Reason.ToString() ?? "",
                F(report.NoiseRate), (report.Noisy?.Trials ?? 0).ToString(), F(report.Noisy?.ClearRate ?? 0), F(report.Noisy?.MeanMoves ?? 0),
                Reason(EndReason.Pit).ToString(), Reason(EndReason.Enemy).ToString(), (Reason(EndReason.Stuck) + Reason(EndReason.MoveLimit)).ToString(),
                violations.ToString(),
            };
        }

        public static string CsvLine(IEnumerable<string> cells) =>
            string.Join(",", cells.Select(cell => cell.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + cell.Replace("\"", "\"\"") + "\"" : cell));
    }
}
