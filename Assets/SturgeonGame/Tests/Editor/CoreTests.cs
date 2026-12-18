using System.Linq;
using NUnit.Framework;
using SturgeonGame.Core;

namespace SturgeonGame.Tests
{
    /// <summary>Unity 메뉴 Window > General > Test Runner > EditMode에서 돌린다.</summary>
    public class CoreTests
    {
        // ai_sturgeon으로 만든 맵(python generate.py --sample samples/mario-1-1-clean.lvl --seed 1)의 tiles와 path 그대로
        const string GeneratedJson = @"{
  ""tiles"": [
    ""--------------------------------"",
    ""--------------------------------"",
    ""-------------------Q-------SS---"",
    ""--------------------------------"",
    ""------------------------S-------"",
    ""---------------S--S-------------"",
    ""--------------------------------"",
    ""---------------------X---S------"",
    ""--------------------XX------SQ--"",
    ""---Q---------------XXX----------"",
    ""---------S--------XXXX--X-------"",
    ""--------------<>-XXXXX--XX---}--"",
    ""--{--E--------[]XXXXXX--XXX--X--"",
    ""XXXXXXXX---XXXXXXXXXXXXXXXXXXXXX""
  ],
  ""width"": 32, ""height"": 14, ""seed"": 1,
  ""path"": [[12, 2], [12, 3], [12, 4], [8, 8], [9, 9], [5, 12], [6, 13], [7, 14], [8, 15], [9, 16], [10, 17], [6, 21], [6, 22], [7, 23], [8, 24], [9, 25], [10, 26], [11, 27], [12, 28], [11, 29]]
}";

        static Level Flat(params string[] rows) => new Level(rows);

        [Test]
        public void MovesMatchPythonPlatformMoves()
        {
            // moves.py platform_moves(): 낙하 3 + 걷기 2 + 궤적0 (5 + 오른쪽 맨 위 1개만 다름) + 궤적1 (첫 점 공유) → 5 + 6 + 14 = 25
            Assert.AreEqual(25, Moves.Platform.Count);
            Assert.AreEqual(new Cell(1, 0), Moves.Platform[0].Dest);
            Assert.AreEqual(new Cell(0, 1), Moves.Platform[3].Dest);
            Assert.IsTrue(Moves.Platform.Any(m => m.Dest == new Cell(-4, 4) && m.NeedOpen.Length == 7));
            Assert.IsTrue(Moves.Platform.Any(m => m.Dest == new Cell(-4, -1) && m.NeedOpen.Length == 4));
        }

        [Test]
        public void ShortestPathEqualsGeneratorPath()
        {
            var level = Level.Load(GeneratedJson, "seed1");
            var path = Pathfinder.ShortestPath(new LevelGrid(level), level.FindStart(), level.FindGoal());
            CollectionAssert.AreEqual(level.GeneratorPath, path);
        }

        [Test]
        public void GeneratorPathReplaysToGoal()
        {
            var level = Level.Load(GeneratedJson, "seed1");
            var run = Bots.ReplayPath(level, level.GeneratorPath, false);
            Assert.IsTrue(run.Cleared, run.Note);
            Assert.AreEqual(0, run.Sim.RuleViolations);
            Assert.AreEqual(level.GeneratorPath.Count - 1, run.MoveCount);
        }

        [Test]
        public void WalkNeedsGroundAndJumpArcStopsAtCeiling()
        {
            var level = Flat(
                "-----",
                "--X--",
                "-----",
                "-----",
                "-{---",
                "XXXXX");
            var sim = new PlayerSim(level, false);
            Assert.AreEqual(Phase.Ground, sim.Phase);
            Assert.IsTrue(sim.Tick(1, false, false));          // 걷기
            Assert.AreEqual(new Cell(4, 2), sim.Pos);
            Assert.IsTrue(sim.Tick(0, true, true));            // 높이 점프 시작
            while (sim.Phase == Phase.Jump) sim.Tick(0, true, false);
            Assert.AreEqual(new Cell(2, 2), sim.Pos);          // (1,2)의 X에 막혀 2칸만
            Assert.AreEqual(Phase.Air, sim.Phase);
            while (sim.Phase == Phase.Air) sim.Tick(0, false, false);
            Assert.AreEqual(new Cell(4, 2), sim.Pos);
            Assert.AreEqual(0, sim.RuleViolations);
        }

        [Test]
        public void LongJumpCrossesFourCells()
        {
            var level = Flat(
                "----------",
                "----------",
                "----------",
                "----------",
                "----------",
                "-{-------}",
                "XX----XXXX");
            var sim = new PlayerSim(level, false);
            sim.Tick(1, true, true);
            while (sim.Phase == Phase.Jump) sim.Tick(1, true, false);
            Assert.AreEqual(new Cell(1, 5), sim.Pos);          // (-4, +4)
            int guard = 0;
            while (!sim.IsOver && guard++ < 50) sim.Tick(1, false, false);
            Assert.AreEqual(Phase.Clear, sim.Phase);
            Assert.AreEqual(0, sim.RuleViolations);
        }

        [Test]
        public void FallingIntoPitKills()
        {
            var level = Flat(
                "-----",
                "-{---",
                "XX--X");
            var sim = new PlayerSim(level, false);
            sim.Tick(1, false, false);
            sim.Tick(0, false, false);
            Assert.AreEqual(Phase.Dead, sim.Phase);
            Assert.AreEqual(EndReason.Pit, sim.Reason);
        }

        [Test]
        public void EnemyRules()
        {
            var level = Flat(
                "-----",
                "-----",
                "-{E-}",
                "XXXXX");
            Assert.IsTrue(Bots.Search(level, false).Cleared, "생성기 규칙: 적은 지나간다");
            var walkIn = new PlayerSim(level, true);
            walkIn.Tick(1, false, false);
            Assert.AreEqual(EndReason.Enemy, walkIn.Reason);
            var report = Metrics.Analyze(level, 0.1, 5);
            Assert.IsTrue(report.ReachableIgnoringEnemies);
            Assert.IsTrue(report.ReachableAvoidingEnemies, "점프로 넘어갈 수 있다");
            Assert.IsTrue(report.SearchWithEnemies.Cleared);
        }

        [Test]
        public void LvlParsingSkipsMetaAndBom()
        {
            var level = Level.Load("\uFEFFMETA x\n-{-}\r\nXXXX\n\n");
            Assert.AreEqual(2, level.Rows);
            Assert.AreEqual(4, level.Cols);
            Assert.AreEqual(new Cell(0, 1), level.FindStart());
        }

        [Test]
        public void JsonWithPicturesAndLegend()
        {
            var level = Level.Load(@"{""format"":""sturgeon-map/1"",""tiles"":[""-{"",""XZ""],""images"":[[0,0],[1,2]],""tileSize"":16,
                ""tileset"":[""a"",""b"",""c""],""legend"":{""Z"":""solid""},""params"":{""enemy"":3},""difficulty"":2}");
            Assert.IsTrue(level.HasPictures);
            Assert.AreEqual(2, level.Images[1, 1]);
            Assert.AreEqual(TileKind.Solid, level.KindOf('Z'));
            Assert.AreEqual(2, level.Difficulty);
            Assert.AreEqual("enemy=3", Level.ParamsText(level.Params));
        }

        [Test]
        public void NoisyBotIsDeterministicPerSeed()
        {
            var level = Level.Load(GeneratedJson);
            var a = Bots.Noisy(level, 0.3, 7, true);
            var b = Bots.Noisy(level, 0.3, 7, true);
            CollectionAssert.AreEqual(a.Sim.Trail, b.Sim.Trail);
            Assert.IsTrue(Bots.Noisy(level, 0, 1, false).Cleared);
        }

        // ---- Mario AI 물리 조작 (ArcadeSim)

        static Level FlatArcade(int cols, System.Action<char[][]> edit = null)
        {
            const int rows = 14;
            var grid = Enumerable.Range(0, rows).Select(r => Enumerable.Repeat(r == rows - 1 ? 'X' : '-', cols).ToArray()).ToArray();
            grid[rows - 2][2] = '{';
            grid[rows - 2][cols - 2] = '}';
            edit?.Invoke(grid);
            return new Level(grid.Select(row => new string(row)).ToList());
        }

        [Test]
        public void ArcadeJumpReachesFourTilesLikeSturgeonArcs()
        {
            var sim = new ArcadeSim(FlatArcade(40), true);
            for (int i = 0; i < 3; i++) sim.Tick(new ArcadeInput());
            float ground = sim.Y, top = sim.Y;
            for (int i = 0; i < 30; i++) { sim.Tick(new ArcadeInput { Jump = true }); top = System.Math.Min(top, sim.Y); }
            Assert.AreEqual(4.16f, (ground - top) / ArcadeSim.Tile, 0.05f);   // 끝까지 누르면 4칸 남짓(궤적 0, 1의 높이 4칸)
            Assert.AreEqual(1, sim.Jumps);
        }

        [Test]
        public void ArcadeWalkerHurtsAndCanBeStomped()
        {
            var hit = new ArcadeSim(FlatArcade(40, g => g[12][12] = 'E'), true) { ViewHalfTiles = 12 };
            for (int i = 0; i < 300 && !hit.IsOver; i++) hit.Tick(new ArcadeInput { Right = true });
            Assert.AreEqual(EndReason.Enemy, hit.Reason);

            var stomp = new ArcadeSim(FlatArcade(40, g => g[12][12] = 'E'), true) { ViewHalfTiles = 12 };
            for (int i = 0; i < 200 && !stomp.IsOver && stomp.Stomps == 0; i++)
            {
                bool near = stomp.Actors.Any(a => a.X - stomp.X > 0 && a.X - stomp.X < 30);
                stomp.Tick(new ArcadeInput { Jump = (near && stomp.Jumps == 0) || (stomp.Jumps > 0 && !stomp.OnGround) });
            }
            Assert.AreEqual(1, stomp.Stomps);
            Assert.IsFalse(stomp.IsOver);

            var harmless = new ArcadeSim(FlatArcade(40, g => g[12][12] = 'E'), false);
            for (int i = 0; i < 300 && !harmless.IsOver; i++) harmless.Tick(new ArcadeInput { Right = true });
            Assert.AreEqual(EndReason.Goal, harmless.Reason);
        }

        [Test]
        public void ArcadePitCoinAndItemBlock()
        {
            var pit = new ArcadeSim(FlatArcade(40, g => { for (int c = 8; c < 12; c++) g[13][c] = '-'; }), true);
            for (int i = 0; i < 300 && !pit.IsOver; i++) pit.Tick(new ArcadeInput { Right = true });
            Assert.AreEqual(EndReason.Pit, pit.Reason);

            var bump = new ArcadeSim(FlatArcade(40, g => { g[9][5] = 'Q'; g[12][4] = 'o'; }), true);
            for (int i = 0; i < 60; i++) bump.Tick(new ArcadeInput { Right = bump.X < 5 * 16 + 8, Jump = bump.X >= 5 * 16 + 4 });
            Assert.AreEqual(1, bump.ItemHits);
            Assert.AreEqual(1, bump.Coins);
        }
    }
}
