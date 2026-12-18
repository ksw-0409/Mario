using System.Collections.Generic;

namespace SturgeonGame.Core
{
    public enum Phase { Ground, Jump, Air, Dead, Clear }

    public enum EndReason { None, Goal, Pit, Enemy, Stuck, MoveLimit, BadPath }

    public enum GameEventType { Coin, Stomp, ItemHit, Clear, Death }

    public readonly struct GameEvent
    {
        public readonly GameEventType Type;
        public readonly Cell Cell;
        public readonly int TrailIndex;   // 이 일이 일어난 Trail 위치. 애니메이션이 이 칸에 왔을 때 보여 준다
        public GameEvent(GameEventType type, Cell cell, int trailIndex) { Type = type; Cell = cell; TrailIndex = trailIndex; }
    }

    /// <summary>플레이어 한 명의 칸 단위 움직임. 모든 움직임은 Sturgeon 플랫포머 이동 규칙(Moves.Platform) 중 하나로 끝난다.
    ///
    /// 사람 조작(Tick):
    /// - 서 있을 때: 좌우 = 걷기 1칸. 점프 키 = 점프 시작(방향 없이 누르면 궤적 0 높이 점프, 방향과 같이 누르면 궤적 1 멀리 점프)
    /// - 점프 중: 키를 누르고 있으면 궤적의 다음 점으로. 떼거나 막히면 거기서 멈춘다(궤적의 앞부분까지만 가는 것도 규칙의 이동 하나)
    ///   궤적 0은 맨 위(4칸)에서 방향 키를 누르고 있으면 옆으로 1칸 더 간다
    /// - 공중: 아래로 1칸. 방향 키를 누르고 있고 바로 아래와 대각선 아래가 비었으면 대각선으로
    /// - 맨 아래 줄에서 발밑이 없으면 구멍에 빠진 것(규칙상 더 갈 곳이 없다)
    /// </summary>
    public sealed class PlayerSim
    {
        public readonly Board Board;
        public readonly Cell Goal;
        /// <summary>true면 적에게 옆이나 아래에서 닿으면 죽고, 위에서 떨어지면 밟아 없앤다. false면 생성기처럼 지나간다.</summary>
        public readonly bool EnemiesHurt;

        public Cell Pos { get; private set; }
        public Phase Phase { get; private set; }
        public EndReason Reason { get; private set; }

        public readonly List<Cell> Trail = new List<Cell>();
        public readonly List<Move> MoveLog = new List<Move>();
        public readonly List<GameEvent> Events = new List<GameEvent>();

        public int Jumps, Coins, Stomps, ItemHits, RuleViolations, Ticks;

        // 점프 중 상태
        int jumpArc, jumpSide, jumpIndex;
        Cell jumpOrigin;

        public PlayerSim(Level level, bool enemiesHurt) : this(new Board(level), level.FindStart(), level.FindGoal(), enemiesHurt) { }

        public PlayerSim(Board board, Cell start, Cell goal, bool enemiesHurt)
        {
            Board = board;
            Goal = goal;
            EnemiesHurt = enemiesHurt;
            Pos = start;
            Trail.Add(start);
            Phase = Moves.IsStanding(board, start) ? Phase.Ground : Phase.Air;
        }

        public bool IsOver => Phase == Phase.Dead || Phase == Phase.Clear;
        public bool IsStanding => Moves.IsStanding(Board, Pos);

        // ---- 사람 조작

        /// <summary>한 틱. dir은 -1/0/1. 움직였으면 true.</summary>
        public bool Tick(int dir, bool jumpHeld, bool jumpPressed)
        {
            if (IsOver) return false;
            Ticks++;
            switch (Phase)
            {
                case Phase.Ground:
                    if (!IsStanding) { Phase = Phase.Air; return Fall(dir); }
                    if (jumpPressed && StartJump(dir)) return true;
                    if (dir != 0)
                    {
                        var walk = Moves.Platform[dir > 0 ? 3 : 4];
                        if (Moves.CanUse(Board, Pos, walk)) { Finish(walk, Pos, Moves.Apply(Pos, walk), false); return true; }
                    }
                    return false;
                case Phase.Jump:
                    if (jumpHeld && AdvanceJump(dir)) return true;
                    EndJump();
                    return true;
                case Phase.Air:
                    return Fall(dir);
                default:
                    return false;
            }
        }

        bool StartJump(int dir)
        {
            jumpArc = dir == 0 ? 0 : 1;
            jumpSide = dir;
            jumpIndex = -1;
            jumpOrigin = Pos;
            Phase = Phase.Jump;
            if (AdvanceJump(dir)) { Jumps++; return true; }
            Phase = Phase.Ground;   // 머리 위가 막혀 뛸 수 없다
            return false;
        }

        bool AdvanceJump(int dir)
        {
            var arc = Moves.JumpArcs[jumpArc];
            int next = jumpIndex + 1;
            if (next >= arc.Length) return false;
            var point = arc[next];
            if (point.C != 0 && jumpSide == 0)
            {
                if (dir == 0) return false;   // 높이 점프 맨 위에서 방향 키를 안 눌렀으면 거기서 끝
                jumpSide = dir;
            }
            var target = new Cell(jumpOrigin.R + point.R, jumpOrigin.C + jumpSide * point.C);
            if (!Board.InBounds(target.R, target.C) || !Board.IsOpen(target.R, target.C))
            {
                if (point.C == 0 && Board.InBounds(target.R, target.C) && Board.Level.KindOf(Board[target]) == TileKind.Item)
                {
                    ItemHits++;
                    Events.Add(new GameEvent(GameEventType.ItemHit, target, Trail.Count - 1));
                }
                return false;
            }
            jumpIndex = next;
            Pos = target;
            Trail.Add(Pos);
            ArriveAt(false);
            if (IsOver) EndJump();
            return true;
        }

        void EndJump()
        {
            if (jumpIndex >= 0)
            {
                var move = Moves.Find(Board, jumpOrigin, Pos);
                if (move == null || move.Type != MoveType.Jump) RuleViolations++;
                MoveLog.Add(move);
            }
            jumpIndex = -1;
            if (!IsOver) Phase = IsStanding ? Phase.Ground : Phase.Air;
        }

        bool Fall(int dir)
        {
            if (!Board.InBounds(Pos.R + 1, Pos.C)) { Die(EndReason.Pit); return true; }
            if (IsStanding) { Phase = Phase.Ground; return false; }
            Move move = null;
            if (dir != 0)
            {
                var side = Moves.Platform[dir > 0 ? 1 : 2];
                if (Moves.CanUse(Board, Pos, side)) move = side;
            }
            if (move == null) move = Moves.Platform[0];
            Finish(move, Pos, Moves.Apply(Pos, move), true);
            return true;
        }

        void Finish(Move move, Cell from, Cell to, bool falling)
        {
            if (!Moves.CanUse(Board, from, move)) RuleViolations++;
            MoveLog.Add(move);
            Pos = to;
            Trail.Add(Pos);
            ArriveAt(falling);
            if (!IsOver) Phase = IsStanding ? Phase.Ground : Phase.Air;
        }

        // ---- 봇: 규칙의 이동 하나를 통째로

        /// <summary>규칙의 이동 하나를 쓴다. 지금 쓸 수 없는 이동이면 false(아무것도 안 바뀜).</summary>
        public bool ApplyMove(Move move)
        {
            if (IsOver || move == null || !Moves.CanUse(Board, Pos, move)) return false;
            var from = Pos;
            MoveLog.Add(move);
            if (move.Type == MoveType.Jump)
            {
                Jumps++;
                foreach (var d in move.NeedOpen)   // 궤적의 앞 점들을 차례로 지난다
                {
                    Pos = new Cell(from.R + d.R, from.C + d.C);
                    Trail.Add(Pos);
                    ArriveAt(false);
                    if (IsOver) return true;
                }
            }
            Pos = Moves.Apply(from, move);
            Trail.Add(Pos);
            ArriveAt(move.Type == MoveType.Fall || move.Type == MoveType.FallSide);
            if (!IsOver)
            {
                if (Moves.IsStanding(Board, Pos)) Phase = Phase.Ground;
                else if (!Board.InBounds(Pos.R + 1, Pos.C)) Die(EndReason.Pit);
                else Phase = Phase.Air;
            }
            return true;
        }

        // ---- 칸에 들어갔을 때

        void ArriveAt(bool fromAbove)
        {
            char text = Board[Pos];
            if (Pos == Goal || text == Tiles.Goal)
            {
                Phase = Phase.Clear;
                Reason = EndReason.Goal;
                Events.Add(new GameEvent(GameEventType.Clear, Pos, Trail.Count - 1));
            }
            else if (text == Tiles.Enemy && EnemiesHurt)
            {
                if (fromAbove)
                {
                    Board.Clear(Pos);
                    Stomps++;
                    Events.Add(new GameEvent(GameEventType.Stomp, Pos, Trail.Count - 1));
                }
                else Die(EndReason.Enemy);
            }
            else if (text == Tiles.Coin)
            {
                Board.Clear(Pos);
                Coins++;
                Events.Add(new GameEvent(GameEventType.Coin, Pos, Trail.Count - 1));
            }
            if (!IsOver && Phase != Phase.Jump && !Board.InBounds(Pos.R + 1, Pos.C)) Die(EndReason.Pit);
        }

        public void Die(EndReason reason)
        {
            if (IsOver) return;
            Phase = Phase.Dead;
            Reason = reason;
            Events.Add(new GameEvent(GameEventType.Death, Pos, Trail.Count - 1));
        }

        public void Stop(EndReason reason)
        {
            if (IsOver) return;
            Phase = Phase.Dead;
            Reason = reason;
        }
    }
}
