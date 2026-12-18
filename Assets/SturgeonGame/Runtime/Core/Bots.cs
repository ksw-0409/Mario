using System;
using System.Collections.Generic;
using System.Linq;

namespace SturgeonGame.Core
{
    public sealed class RunResult
    {
        public string Bot = "";
        public bool Cleared;
        public EndReason Reason;
        public PlayerSim Sim;
        public int Mistakes;     // 노이즈 봇이 일부러 틀린 횟수
        public string Note = "";

        public int MoveCount => Sim?.MoveLog.Count ?? 0;
        public Cell End => Sim?.Pos ?? default;
    }

    /// <summary>자동 플레이. 모두 Moves.Platform의 이동만 쓴다.</summary>
    public static class Bots
    {
        public const int MaxMoves = 1000;

        /// <summary>경로 재생 봇: 칸 목록(생성기 path 또는 최단 경로)을 그대로 따라간다. 이어진 두 칸 사이에 규칙의 이동이 없으면 BadPath.</summary>
        public static RunResult ReplayPath(Level level, IList<Cell> path, bool enemiesHurt)
        {
            var sim = new PlayerSim(level, enemiesHurt);
            var result = new RunResult { Bot = "경로 재생", Sim = sim };
            if (path == null || path.Count == 0) { sim.Stop(EndReason.BadPath); result.Reason = EndReason.BadPath; result.Note = "경로가 없습니다."; return result; }
            if (path[0] != sim.Pos)
            {
                sim.Stop(EndReason.BadPath);
                result.Reason = EndReason.BadPath;
                result.Note = $"경로의 첫 칸 {path[0]}이 시작 {sim.Pos}과 다릅니다.";
                return result;
            }
            for (int i = 0; i + 1 < path.Count && !sim.IsOver; i++)
            {
                var move = Moves.Find(sim.Board, path[i], path[i + 1]);
                if (move == null)
                {
                    sim.Stop(EndReason.BadPath);
                    result.Note = $"{i + 1}번째 이동 {path[i]}→{path[i + 1]}은 이동 규칙에 없습니다.";
                    break;
                }
                sim.ApplyMove(move);
            }
            if (!sim.IsOver) sim.Stop(EndReason.Stuck);
            result.Cleared = sim.Phase == Phase.Clear;
            result.Reason = sim.Reason;
            return result;
        }

        /// <summary>탐색 봇: 생성기 경로를 모른 채 지금 위치에서 끝까지의 최단 이동을 매번 다시 찾아 간다.
        /// 적이 해로우면 먼저 적을 피하는 길을 찾고, 없으면 적을 무시한 길로 간다(밟거나 죽는다).</summary>
        public static RunResult Search(Level level, bool enemiesHurt) => Noisy(level, 0, 1, enemiesHurt, "탐색");

        /// <summary>노이즈 봇: 탐색 봇과 같지만, 점프를 errorRate 확률로 한 점 짧게/길게, 낙하 방향을 errorRate 확률로 다르게 고른다.
        /// 사람의 타이밍 실수를 흉내 낸 것으로, 여러 번 돌린 클리어율을 난이도 지표로 쓴다.</summary>
        public static RunResult Noisy(Level level, double errorRate, int seed, bool enemiesHurt, string name = "노이즈")
        {
            var sim = new PlayerSim(level, enemiesHurt);
            var rng = new Random(seed);
            var result = new RunResult { Bot = name, Sim = sim };
            List<Move> plan = null;
            int step = 0;
            while (!sim.IsOver)
            {
                if (sim.MoveLog.Count >= MaxMoves) { sim.Stop(EndReason.MoveLimit); break; }
                // 계획대로 가는 동안은 다시 찾지 않는다. 실수했거나 맵이 바뀌었거나(밟은 적) 계획이 안 맞으면 다시 찾는다
                if (plan == null || step >= plan.Count || !Moves.CanUse(sim.Board, sim.Pos, plan[step]))
                {
                    plan = Plan(sim, enemiesHurt);
                    step = 0;
                    if (plan == null || plan.Count == 0)
                    {
                        // 끝에 갈 길이 없다. 공중이면 떨어지는 데까지 떨어진다(구멍이면 거기서 죽는다)
                        while (!sim.IsOver && !Moves.IsStanding(sim.Board, sim.Pos) && sim.ApplyMove(Moves.Platform[0])) { }
                        sim.Stop(EndReason.Stuck);
                        break;
                    }
                }
                var move = plan[step];
                bool mistake = false;
                if (errorRate > 0 && rng.NextDouble() < errorRate)
                {
                    var wrong = Alternatives(sim.Board, sim.Pos, move).ToList();
                    if (wrong.Count > 0)
                    {
                        move = wrong[rng.Next(wrong.Count)];
                        mistake = true;
                        result.Mistakes++;
                    }
                }
                int events = sim.Events.Count;
                if (!sim.ApplyMove(move)) { sim.Stop(EndReason.Stuck); break; }
                if (mistake || sim.Events.Count != events) plan = null;
                else step++;
            }
            result.Cleared = sim.Phase == Phase.Clear;
            result.Reason = sim.Reason;
            return result;
        }

        static List<Move> Plan(PlayerSim sim, bool enemiesHurt)
        {
            if (enemiesHurt)
            {
                var safe = Pathfinder.ShortestMoves(sim.Board, sim.Pos, sim.Goal, EnemyRule.Avoid);
                if (safe != null) return safe;
            }
            return Pathfinder.ShortestMoves(sim.Board, sim.Pos, sim.Goal, EnemyRule.Passable);
        }

        /// <summary>move 대신 실수로 쓸 수 있는 이동: 같은 궤적의 한 점 앞/뒤, 또는 다른 낙하 방향.</summary>
        public static IEnumerable<Move> Alternatives(IGrid grid, Cell at, Move move)
        {
            foreach (var other in Moves.Platform)
            {
                if (other == move || !Moves.CanUse(grid, at, other)) continue;
                if (move.Type == MoveType.Jump)
                {
                    if (other.Type != MoveType.Jump || other.Arc != move.Arc || Math.Abs(other.ArcIndex - move.ArcIndex) != 1) continue;
                    if (other.Side != 0 && move.Side != 0 && other.Side != move.Side) continue;
                    if (other.Side != 0 && move.Side == 0 && move.Arc == 1) continue;
                    yield return other;
                }
                else if (move.Type == MoveType.Fall || move.Type == MoveType.FallSide)
                {
                    if (other.Type == MoveType.Fall || other.Type == MoveType.FallSide) yield return other;
                }
            }
        }

        // ---- 여러 번 돌린 결과

        public sealed class Summary
        {
            public int Trials, Clears;
            public double MeanMoves, MeanMistakes;
            public Dictionary<EndReason, int> Reasons = new Dictionary<EndReason, int>();
            public List<int> FailColumns = new List<int>();
            public double ClearRate => Trials == 0 ? 0 : (double)Clears / Trials;
        }

        public static Summary RunNoisy(Level level, double errorRate, int trials, bool enemiesHurt, int firstSeed = 1)
        {
            var summary = new Summary { Trials = trials };
            long moves = 0, mistakes = 0;
            for (int i = 0; i < trials; i++)
            {
                var run = Noisy(level, errorRate, firstSeed + i, enemiesHurt);
                moves += run.MoveCount;
                mistakes += run.Mistakes;
                if (run.Cleared) summary.Clears++;
                else summary.FailColumns.Add(run.End.C);
                summary.Reasons.TryGetValue(run.Reason, out int count);
                summary.Reasons[run.Reason] = count + 1;
            }
            summary.MeanMoves = trials == 0 ? 0 : (double)moves / trials;
            summary.MeanMistakes = trials == 0 ? 0 : (double)mistakes / trials;
            return summary;
        }
    }
}
