using System;
using System.Collections.Generic;

namespace SturgeonGame.Core
{
    /// <summary>한 틱의 키 입력. MarioActions(LEFT, RIGHT, DOWN, SPEED, JUMP)와 같다.</summary>
    public struct ArcadeInput
    {
        public bool Left, Right, Down, Run, Jump;
    }

    public enum ActorKind { Walker, Bullet }

    /// <summary>움직이는 적 하나. 좌표는 픽셀(한 칸 16), y는 아래로 증가, (X, Y)는 발밑 가운데.</summary>
    public sealed class Actor
    {
        public readonly int Id;
        public readonly ActorKind Kind;
        public readonly Cell Origin;   // 생겨난 칸('E' 칸이나 대포 칸)
        public float X, Y, Xa, Ya, PrevX, PrevY;
        public int Facing;
        public float Width = 4, Height = 12;
        public bool Alive = true, OnGround;

        public Actor(int id, ActorKind kind, Cell origin, float x, float y, int facing)
        {
            Id = id; Kind = kind; Origin = origin; X = PrevX = x; Y = PrevY = y; Facing = facing;
        }
    }

    /// <summary>사람이 하는 판의 연속 물리. Mario AI Framework(사람 플레이 버전, MarioHuman)의 Mario.java, Enemy.java,
    /// BulletBill.java, MarioWorld.update()의 움직임을 그대로 옮겼다. 한 칸 = 16픽셀, 1틱 = 1/30초.
    ///
    /// 막힌 칸은 생성기와 같은 규칙(글자가 "-Eo{}"가 아니면 막힘)으로 정한다. 'E' 칸은 화면에 들어오면 걷는 적이 되고,
    /// 'B'/'b' 칸(대포)은 100틱마다 플레이어 쪽으로 총알을 쏜다. 버섯·꽃·등껍질은 Sturgeon 맵 글자에 없어서 넣지 않았다.</summary>
    public sealed class ArcadeSim
    {
        public const float Tile = 16f;
        public const int TicksPerSecond = 30;

        // Mario.java
        const float GroundInertia = 0.89f, AirInertia = 0.89f;
        const int JumpBufferTicks = 4, CoyoteTicks = 3;
        // Enemy.java, BulletBill.java, MarioWorld
        const float WalkerSpeed = 1.75f, BulletSpeed = 4f;
        const int CannonEvery = 100;

        public readonly Board Board;
        public readonly Cell Start, Goal;
        public readonly bool EnemiesHurt;
        public readonly List<Actor> Actors = new List<Actor>();
        public readonly List<GameEvent> Events = new List<GameEvent>();
        public readonly List<Cell> Trail = new List<Cell>();

        /// <summary>화면 가로 반폭(칸). 적은 이 안(+1칸)에 들어올 때 생기고, 밖으로 4칸 넘게 나가면 멈춘다. 게임이 카메라에 맞춰 넣는다.</summary>
        public float ViewHalfTiles = 8;

        public float X, Y, Xa, Ya, PrevX, PrevY;
        public int Facing = 1;
        public float Width = 4, Height = 12;
        public bool OnGround, WasOnGround;
        public Phase Phase { get; private set; } = Phase.Ground;
        public EndReason Reason { get; private set; }
        public int Ticks, Jumps, Coins, Stomps, ItemHits, Kills;
        /// <summary>작은 마리오 그림 번호(smallmariosheet.png 16×16 칸). Mario.updateGraphics()와 같은 규칙: 0·1 걷기, 2·3 달리기, 4·5 점프, 7 방향 전환.</summary>
        public int Frame;
        float frameSpeed;
        public bool IsOver => Phase == Phase.Dead || Phase == Phase.Clear;

        bool mayJump, prevJumpKey;
        int jumpTime, jumpBuffer, coyoteTime, invulnerableTime, nextId;
        float xJumpSpeed, yJumpSpeed;
        ArcadeInput input;

        readonly bool[,] spawned;
        readonly HashSet<Cell> bumped = new HashSet<Cell>();
        readonly List<Cell> cannons = new List<Cell>();

        public ArcadeSim(Level level, bool enemiesHurt)
        {
            Board = new Board(level);
            Start = level.FindStart();
            Goal = level.FindGoal();
            EnemiesHurt = enemiesHurt;
            spawned = new bool[Board.Rows, Board.Cols];
            for (int r = 0; r < Board.Rows; r++)
                for (int c = 0; c < Board.Cols; c++)
                    if (IsCannon(Board[r, c])) cannons.Add(new Cell(r, c));
            // new Mario(x * 16, y * 16) → (x + 8, y + 15): 시작 칸의 발밑 가운데
            X = PrevX = Start.C * Tile + 8;
            Y = PrevY = Start.R * Tile + 15;
            Trail.Add(Start);
        }

        static bool IsCannon(char text) => text == 'B' || text == 'b';

        /// <summary>플레이어 몸 가운데가 있는 칸.</summary>
        public Cell PlayerCell => new Cell((int)Math.Floor((Y - Height / 2) / Tile), (int)Math.Floor(X / Tile));

        // ---- 한 틱 (MarioWorld.update)

        public void Tick(ArcadeInput keys)
        {
            if (IsOver) return;
            Ticks++;
            input = keys;
            PrevX = X; PrevY = Y;
            foreach (var actor in Actors) { actor.PrevX = actor.X; actor.PrevY = actor.Y; }

            Spawn();
            UpdatePlayer();
            UpdateFrame();
            if (IsOver) return;
            foreach (var actor in Actors.ToArray())
                if (actor.Alive && Awake(actor)) UpdateActor(actor);
            if (EnemiesHurt)
                foreach (var actor in Actors.ToArray())
                    if (actor.Alive && !IsOver) CollideCheck(actor);
            Actors.RemoveAll(actor => !actor.Alive);
            if (!IsOver) CheckGoal();
            var cell = PlayerCell;
            if (Board.InBounds(cell.R, cell.C) && cell != Trail[Trail.Count - 1]) Trail.Add(cell);
        }

        bool Awake(Actor actor) => Math.Abs(actor.X - X) <= (ViewHalfTiles + 4) * Tile;

        void Spawn()
        {
            if (!EnemiesHurt) return;   // 적이 해롭지 않으면 생성기 규칙처럼 그 자리에 둔다(지나갈 수 있는 칸)
            int from = (int)Math.Floor(X / Tile - ViewHalfTiles) - 1, to = (int)Math.Ceiling(X / Tile + ViewHalfTiles) + 1;
            for (int c = Math.Max(0, from); c <= Math.Min(Board.Cols - 1, to); c++)
            {
                int dir = 0;
                if (c * Tile + 8 > X + 16) dir = -1;
                if (c * Tile + 8 < X - 16) dir = 1;
                for (int r = 0; r < Board.Rows; r++)
                {
                    if (!spawned[r, c] && Board.Level.KindOf(Board[r, c]) == TileKind.Enemy && Board.IsOpen(r, c))
                    {
                        spawned[r, c] = true;
                        Board.Clear(new Cell(r, c));
                        Actors.Add(new Actor(nextId++, ActorKind.Walker, new Cell(r, c), c * Tile + 8, r * Tile + 15, dir == 0 ? 1 : dir));
                    }
                }
            }
            foreach (var cannon in cannons)
            {
                int dir = 0;
                if (cannon.C * Tile + 8 > X + 16) dir = -1;
                if (cannon.C * Tile + 8 < X - 16) dir = 1;
                if (dir == 0 || cannon.C < from || cannon.C > to || Ticks % CannonEvery != 0) continue;
                var bullet = new Actor(nextId++, ActorKind.Bullet, cannon, cannon.C * Tile + 8 + dir * 8, cannon.R * Tile + 15, dir);
                Actors.Add(bullet);
            }
        }

        // ---- 플레이어 (Mario.update)

        void UpdatePlayer()
        {
            if (invulnerableTime > 0) invulnerableTime--;
            WasOnGround = OnGround;
            float sideWaysSpeed = input.Run ? 1.2f : 0.6f;

            if (Xa > 2) Facing = 1;
            if (Xa < -2) Facing = -1;

            bool jumpKey = input.Jump;
            if (jumpKey && !prevJumpKey) jumpBuffer = JumpBufferTicks;
            prevJumpKey = jumpKey;
            if (OnGround) coyoteTime = CoyoteTicks;
            // 점프 버퍼: 내려앉기 직전에 누른 점프도 뛴다. 코요테 타임: 발판에서 걸어 나간 직후에 누른 점프도 뛴다
            bool startJump = jumpTime >= 0 && ((OnGround && mayJump && jumpKey) || ((OnGround || coyoteTime > 0) && jumpBuffer > 0));

            if (startJump)
            {
                xJumpSpeed = 0;
                yJumpSpeed = -1.9f;
                jumpTime = 7;
                Ya = jumpTime * yJumpSpeed;
                OnGround = false;
                jumpBuffer = 0;
                coyoteTime = 0;
                if (!(IsBlocking(X, Y - 4 - Height, 0, -4) || IsBlocking(X - Width, Y - 4 - Height, 0, -4) || IsBlocking(X + Width, Y - 4 - Height, 0, -4)))
                    Jumps++;
            }
            else if (jumpKey || (jumpTime < 0 && !OnGround))
            {
                if (jumpTime < 0)
                {
                    Xa = xJumpSpeed;
                    Ya = -jumpTime * yJumpSpeed;
                    jumpTime++;
                }
                else if (jumpTime > 0)
                {
                    Xa += xJumpSpeed;
                    Ya = jumpTime * yJumpSpeed;
                    jumpTime--;
                }
            }
            else
            {
                jumpTime = 0;
            }

            if (input.Left) { Xa -= sideWaysSpeed; if (jumpTime >= 0) Facing = -1; }
            if (input.Right) { Xa += sideWaysSpeed; if (jumpTime >= 0) Facing = 1; }

            mayJump = OnGround && !input.Jump;
            if (jumpBuffer > 0) jumpBuffer--;
            if (!OnGround && coyoteTime > 0) coyoteTime--;

            if (Math.Abs(Xa) < 0.5f) Xa = 0;

            OnGround = false;
            MovePlayer(Xa, 0);
            MovePlayer(0, Ya);

            if (X < 0) { X = 0; Xa = 0; }
            float right = Board.Cols * Tile - 1;
            if (X > right) { X = right; Xa = 0; }

            Ya *= 0.85f;
            Xa *= OnGround ? GroundInertia : AirInertia;
            if (!OnGround) Ya += 3;

            // MarioWorld: 화면 아래로 32픽셀 넘게 떨어지면 진다
            if (Y > Board.Rows * Tile + 32) Die(EndReason.Pit);
        }

        bool MovePlayer(float xa, float ya)
        {
            while (xa > 8) { if (!MovePlayer(8, 0)) return false; xa -= 8; }
            while (xa < -8) { if (!MovePlayer(-8, 0)) return false; xa += 8; }
            while (ya > 8) { if (!MovePlayer(0, 8)) return false; ya -= 8; }
            while (ya < -8) { if (!MovePlayer(0, -8)) return false; ya += 8; }

            bool collide = false;
            if (ya > 0)
            {
                if (IsBlocking(X + xa - Width, Y + ya, xa, 0)) collide = true;
                else if (IsBlocking(X + xa + Width, Y + ya, xa, 0)) collide = true;
                else if (IsBlocking(X + xa - Width, Y + ya + 1, xa, ya)) collide = true;
                else if (IsBlocking(X + xa + Width, Y + ya + 1, xa, ya)) collide = true;
            }
            if (ya < 0)
            {
                if (IsBlocking(X + xa, Y + ya - Height, xa, ya)) collide = true;
                else if (IsBlocking(X + xa - Width, Y + ya - Height, xa, ya)) collide = true;
                else if (IsBlocking(X + xa + Width, Y + ya - Height, xa, ya)) collide = true;
            }
            if (xa > 0)
            {
                if (IsBlocking(X + xa + Width, Y + ya - Height, xa, ya)) collide = true;
                if (IsBlocking(X + xa + Width, Y + ya - Height / 2, xa, ya)) collide = true;
                if (IsBlocking(X + xa + Width, Y + ya, xa, ya)) collide = true;
            }
            if (xa < 0)
            {
                if (IsBlocking(X + xa - Width, Y + ya - Height, xa, ya)) collide = true;
                if (IsBlocking(X + xa - Width, Y + ya - Height / 2, xa, ya)) collide = true;
                if (IsBlocking(X + xa - Width, Y + ya, xa, ya)) collide = true;
            }
            if (collide)
            {
                if (xa < 0) { X = (int)((X - Width) / 16) * 16 + Width; Xa = 0; }
                if (xa > 0) { X = (int)((X + Width) / 16 + 1) * 16 - Width - 1; Xa = 0; }
                if (ya < 0) { Y = (int)((Y - Height) / 16) * 16 + Height; jumpTime = 0; Ya = 0; }
                if (ya > 0) { Y = (int)((Y - 1) / 16 + 1) * 16 - 1; OnGround = true; }
                return false;
            }
            X += xa;
            Y += ya;
            return true;
        }

        bool IsBlocking(float px, float py, float xa, float ya)
        {
            int xTile = (int)(px / 16), yTile = (int)(py / 16);
            if (xTile == (int)(X / 16) && yTile == (int)(Y / 16)) return false;
            bool blocking = BlockAt(xTile, yTile);
            var cell = ClampCell(xTile, yTile);
            if (cell.HasValue && Board[cell.Value] == Tiles.Coin)
            {
                Board.Clear(cell.Value);
                Coins++;
                Events.Add(new GameEvent(GameEventType.Coin, cell.Value, Ticks));
            }
            if (blocking && ya < 0 && cell.HasValue) Bump(cell.Value);
            return blocking;
        }

        /// <summary>머리로 친 블록. 아이템 블록이면 센다(한 번만). 블록 위에 선 적은 튕겨 나가 없어진다(Enemy.bumpCheck).</summary>
        void Bump(Cell cell)
        {
            if (Board.Level.KindOf(Board[cell]) == TileKind.Item && bumped.Add(cell))
            {
                ItemHits++;
                Events.Add(new GameEvent(GameEventType.ItemHit, cell, Ticks));
            }
            foreach (var actor in Actors)
            {
                if (!actor.Alive || actor.Kind != ActorKind.Walker) continue;
                if (actor.X + actor.Width > cell.C * 16 && actor.X - actor.Width < cell.C * 16 + 16 && cell.R == (int)((actor.Y - 1) / 16))
                    Kill(actor, GameEventType.Stomp);
            }
        }

        /// <summary>MarioLevel.getBlock: 가로는 맵 끝 열이 계속 이어지고, 세로로 맵 밖은 빈 칸.</summary>
        Cell? ClampCell(int xTile, int yTile)
        {
            if (yTile < 0 || yTile >= Board.Rows) return null;
            return new Cell(yTile, Math.Max(0, Math.Min(Board.Cols - 1, xTile)));
        }

        bool BlockAt(int xTile, int yTile)
        {
            var cell = ClampCell(xTile, yTile);
            return cell.HasValue && !Board.IsOpen(cell.Value.R, cell.Value.C);
        }

        void UpdateFrame()
        {
            frameSpeed += Math.Abs(Xa) + 5;
            if (Math.Abs(Xa) < 0.5f) frameSpeed = 0;
            int frame = (int)(frameSpeed / 20) % 2;
            if (Math.Abs(Xa) > 10) frame += 2;
            if (!OnGround) frame = Math.Abs(Xa) > 10 ? 5 : 4;
            if (OnGround && ((Facing == -1 && Xa > 1) || (Facing == 1 && Xa < -1))) frame = 7;
            Frame = frame;
        }

        void CheckGoal()
        {
            int c0 = (int)Math.Floor((X - Width) / Tile), c1 = (int)Math.Floor((X + Width) / Tile);
            int r0 = (int)Math.Floor((Y - Height) / Tile), r1 = (int)Math.Floor(Y / Tile);
            if (Goal.C >= c0 && Goal.C <= c1 && Goal.R >= r0 && Goal.R <= r1)
            {
                Phase = Phase.Clear;
                Reason = EndReason.Goal;
                Events.Add(new GameEvent(GameEventType.Clear, Goal, Ticks));
            }
            else
            {
                Phase = OnGround ? Phase.Ground : jumpTime > 0 ? Phase.Jump : Phase.Air;
            }
        }

        void Die(EndReason reason)
        {
            if (IsOver) return;
            Phase = Phase.Dead;
            Reason = reason;
            Events.Add(new GameEvent(GameEventType.Death, PlayerCell, Ticks));
        }

        void Stomped(Actor actor)
        {
            // Mario.stomp: 적 머리 위로 올라서서 다시 튀어 오른다
            float targetY = actor.Y - actor.Height / 2;
            MovePlayer(0, targetY - Y);
            xJumpSpeed = 0;
            yJumpSpeed = -1.9f;
            jumpTime = 8;
            Ya = jumpTime * yJumpSpeed;
            OnGround = false;
            invulnerableTime = 1;
        }

        void GetHurt()
        {
            if (invulnerableTime > 0) return;
            Die(EndReason.Enemy);   // 버섯이 없으니 늘 작은 상태: 한 번 닿으면 진다
        }

        void Kill(Actor actor, GameEventType type)
        {
            if (!actor.Alive) return;
            actor.Alive = false;
            Kills++;
            if (type == GameEventType.Stomp) Stomps++;
            Events.Add(new GameEvent(type, actor.Origin, Ticks));
        }

        // ---- 적 (Enemy.update, BulletBill.update)

        void UpdateActor(Actor actor)
        {
            if (actor.Kind == ActorKind.Bullet)
            {
                actor.X += actor.Facing * BulletSpeed;
                if (Math.Abs(actor.X - X) > (ViewHalfTiles + 4) * Tile) actor.Alive = false;
                return;
            }
            if (actor.Xa > 2) actor.Facing = 1;
            if (actor.Xa < -2) actor.Facing = -1;
            actor.Xa = actor.Facing * WalkerSpeed;
            if (!MoveActor(actor, actor.Xa, 0)) actor.Facing = -actor.Facing;
            actor.OnGround = false;
            MoveActor(actor, 0, actor.Ya);
            actor.Ya *= 0.85f;
            actor.Xa *= actor.OnGround ? GroundInertia : AirInertia;
            if (!actor.OnGround) actor.Ya += 2;
            if (actor.Y > Board.Rows * Tile + 32) actor.Alive = false;   // 구멍에 빠졌다
        }

        bool MoveActor(Actor a, float xa, float ya)
        {
            while (xa > 8) { if (!MoveActor(a, 8, 0)) return false; xa -= 8; }
            while (xa < -8) { if (!MoveActor(a, -8, 0)) return false; xa += 8; }
            while (ya > 8) { if (!MoveActor(a, 0, 8)) return false; ya -= 8; }
            while (ya < -8) { if (!MoveActor(a, 0, -8)) return false; ya += 8; }

            bool collide = false;
            if (ya > 0)
            {
                if (ActorBlocking(a, a.X + xa - a.Width, a.Y + ya)) collide = true;
                else if (ActorBlocking(a, a.X + xa + a.Width, a.Y + ya)) collide = true;
                else if (ActorBlocking(a, a.X + xa - a.Width, a.Y + ya + 1)) collide = true;
                else if (ActorBlocking(a, a.X + xa + a.Width, a.Y + ya + 1)) collide = true;
            }
            if (ya < 0)
            {
                if (ActorBlocking(a, a.X + xa, a.Y + ya - a.Height)) collide = true;
                else if (ActorBlocking(a, a.X + xa - a.Width, a.Y + ya - a.Height)) collide = true;
                else if (ActorBlocking(a, a.X + xa + a.Width, a.Y + ya - a.Height)) collide = true;
            }
            if (xa > 0)
            {
                if (ActorBlocking(a, a.X + xa + a.Width, a.Y + ya - a.Height)) collide = true;
                if (ActorBlocking(a, a.X + xa + a.Width, a.Y + ya - a.Height / 2)) collide = true;
                if (ActorBlocking(a, a.X + xa + a.Width, a.Y + ya)) collide = true;
            }
            if (xa < 0)
            {
                if (ActorBlocking(a, a.X + xa - a.Width, a.Y + ya - a.Height)) collide = true;
                if (ActorBlocking(a, a.X + xa - a.Width, a.Y + ya - a.Height / 2)) collide = true;
                if (ActorBlocking(a, a.X + xa - a.Width, a.Y + ya)) collide = true;
            }
            if (collide)
            {
                if (xa < 0) { a.X = (int)((a.X - a.Width) / 16) * 16 + a.Width; a.Xa = 0; }
                if (xa > 0) { a.X = (int)((a.X + a.Width) / 16 + 1) * 16 - a.Width - 1; a.Xa = 0; }
                if (ya < 0) { a.Y = (int)((a.Y - a.Height) / 16) * 16 + a.Height; a.Ya = 0; }
                if (ya > 0) { a.Y = (int)(a.Y / 16 + 1) * 16 - 1; a.OnGround = true; }
                return false;
            }
            a.X += xa;
            a.Y += ya;
            return true;
        }

        bool ActorBlocking(Actor a, float px, float py)
        {
            int x = (int)(px / 16), y = (int)(py / 16);
            if (x == (int)(a.X / 16) && y == (int)(a.Y / 16)) return false;
            return BlockAt(x, y);
        }

        // ---- 부딪힘 (Enemy.collideCheck, BulletBill.collideCheck)

        void CollideCheck(Actor actor)
        {
            float xD = X - actor.X, yD = Y - actor.Y;
            float reach = actor.Kind == ActorKind.Walker ? actor.Width * 2 + 4 : 16;
            if (xD <= -reach || xD >= reach) return;
            if (yD <= -actor.Height || yD >= Height) return;
            if (Ya > 0 && yD <= 0 && (!OnGround || !WasOnGround))
            {
                Stomped(actor);
                Kill(actor, GameEventType.Stomp);
            }
            else
            {
                GetHurt();
            }
        }
    }
}
