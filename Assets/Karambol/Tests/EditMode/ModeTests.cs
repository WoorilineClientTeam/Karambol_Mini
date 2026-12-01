using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    /// <summary>Doubles, points (free-for-all) and the solo challenge.</summary>
    public class ModeTests
    {
        private BoardSpec board;
        private CarromSimulation sim;
        private List<ShotEvent> stroke;

        [SetUp]
        public void SetUp()
        {
            board = new BoardSpec();
            sim = new CarromSimulation(board, new PhysicsConfig(), StandardLayout.Create(board));
            sim.PlaceStriker(0, 0);
            stroke = new List<ShotEvent>();
        }

        private int[] Coins(DiscKind kind) => Enumerable.Range(0, sim.DiscCount).Where(i => sim[i].Kind == kind).ToArray();

        private void Pocket(int index)
        {
            SetPocketed(index);
            stroke.Add(new ShotEvent(stroke.Count * 0.1, ShotEventType.Pocketed, index, 0, sim[index].Position, 1));
        }

        private void SetPocketed(int index)
        {
            Disc d = sim[index];
            d.State = DiscState.Pocketed;
            d.PocketIndex = 0;
            sim.SetDisc(index, d);
        }

        private StrokeOutcome Resolve(IMatch game)
        {
            StrokeOutcome o = game.ResolveStroke(sim, stroke);
            stroke = new List<ShotEvent>();
            sim.PlaceStriker(game.CurrentSeat, 0);
            return o;
        }

        // ---- doubles ----

        [Test]
        public void Doubles_PartnersShareAColourAndPlayGoesRound()
        {
            var game = new CarromGame(null, 4);

            Assert.That(game.Mode, Is.EqualTo(GameMode.Doubles));
            Assert.That(game.ColorOf(0), Is.EqualTo(DiscKind.White));
            Assert.That(game.ColorOf(2), Is.EqualTo(DiscKind.White));
            Assert.That(game.ColorOf(1), Is.EqualTo(DiscKind.Black));
            Assert.That(game.ColorOf(3), Is.EqualTo(DiscKind.Black));
            Assert.That(Enumerable.Range(0, 4).Select(game.SeatOf), Is.EqualTo(new[] { 0, 1, 2, 3 }));

            var order = new List<int>();
            for (int i = 0; i < 5; i++)
            {
                order.Add(game.CurrentPlayer);
                Resolve(game);
            }

            Assert.That(order, Is.EqualTo(new[] { 0, 1, 2, 3, 0 }));
        }

        [Test]
        public void Doubles_PartnerFinishingTheColour_WinsTheBoardForTheTeam()
        {
            var game = new CarromGame(null, 4);
            Resolve(game);                                 // player 0 misses
            Resolve(game);                                 // player 1 misses; player 2 (white, side 0) to play
            int[] whites = Coins(DiscKind.White);
            Pocket(Coins(DiscKind.Queen)[0]);
            Pocket(whites[0]);
            Resolve(game);                                 // queen covered by player 2
            for (int k = 1; k < 8; k++) SetPocketed(whites[k]);
            Pocket(whites[8]);

            StrokeOutcome o = Resolve(game);

            Assert.That(o.Player, Is.EqualTo(2));
            Assert.That(o.BoardOver, Is.True);
            Assert.That(o.BoardWinner, Is.EqualTo(0), "side 0 = players 0 and 2");
            Assert.That(o.QueenBonus, Is.True);
            Assert.That(game.Score(0), Is.EqualTo(9 + 3));
        }

        [Test]
        public void Doubles_TheBreakMovesToTheNextPlayer()
        {
            var game = new CarromGame(null, 4);
            int[] blacks = Coins(DiscKind.Black);
            for (int k = 0; k < 8; k++) SetPocketed(blacks[k]);
            Pocket(blacks[8]);
            Resolve(game);                                 // player 0 hands the board to side 1

            game.StartNextBoard();

            Assert.That(game.CurrentPlayer, Is.EqualTo(1));
            Assert.That(game.ColorOf(1), Is.EqualTo(DiscKind.White));
            Assert.That(game.ColorOf(3), Is.EqualTo(DiscKind.White));
        }

        [Test]
        public void Singles_RefusesOtherPlayerCounts()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new CarromGame(null, 3));
        }

        // ---- points ----

        [Test]
        public void Points_AnyCoinScoresForTheShooterAndKeepsTheTurn()
        {
            var game = new FreestyleGame(3);
            Pocket(Coins(DiscKind.Black)[0]);
            Pocket(Coins(DiscKind.White)[0]);

            StrokeOutcome o = Resolve(game);

            Assert.That(o.PointsScored, Is.EqualTo(30));
            Assert.That(game.Score(0), Is.EqualTo(30));
            Assert.That(o.TurnContinues, Is.True);
            Assert.That(game.CurrentPlayer, Is.EqualTo(0));

            Resolve(game);                                 // a miss passes to player 1
            Assert.That(game.CurrentPlayer, Is.EqualTo(1));
            Assert.That(game.CurrentSeat, Is.EqualTo(1));
        }

        [Test]
        public void Points_StrikerFoul_ReturnsTheStrokesCoinsAndCostsPoints()
        {
            var game = new FreestyleGame(2);
            Pocket(Coins(DiscKind.White)[0]);
            Resolve(game);                                 // 20 points
            int white = Coins(DiscKind.White)[1];
            Pocket(white);
            Pocket(sim.StrikerIndex);

            StrokeOutcome o = Resolve(game);

            Assert.That(o.Foul, Is.EqualTo(FoulKind.StrikerPocketed));
            Assert.That(sim[white].IsOnBoard, Is.True);
            Assert.That(game.Score(0), Is.EqualTo(10));
            Assert.That(game.CurrentPlayer, Is.EqualTo(1));
        }

        [Test]
        public void Points_QueenCountsOnlyWhenCovered()
        {
            var game = new FreestyleGame(2);
            int queen = Coins(DiscKind.Queen)[0];
            Pocket(queen);

            StrokeOutcome first = Resolve(game);
            Assert.That(first.QueenAwaitingCover, Is.True);
            Assert.That(first.PointsScored, Is.Zero);
            Assert.That(first.TurnContinues, Is.True);

            StrokeOutcome miss = Resolve(game);
            Assert.That(miss.QueenReturned, Is.True);
            Assert.That(sim[queen].IsOnBoard, Is.True);
            Assert.That(game.Score(0), Is.Zero);

            // Player 1 pots the queen and a coin together: covered at once.
            Pocket(queen);
            Pocket(Coins(DiscKind.Black)[0]);
            StrokeOutcome covered = Resolve(game);
            Assert.That(covered.QueenCovered, Is.True);
            Assert.That(game.Score(1), Is.EqualTo(50 + 10));
        }

        [Test]
        public void Points_ClearingTheBoard_EndsWithTheHighestScoreWinning()
        {
            var game = new FreestyleGame(2);
            Pocket(Coins(DiscKind.Queen)[0]);
            Pocket(Coins(DiscKind.White)[0]);
            Resolve(game);                                 // player 0: 50 + 20
            foreach (int i in Coins(DiscKind.White).Skip(1).Concat(Coins(DiscKind.Black)).Take(16)) SetPocketed(i);
            int last = Coins(DiscKind.Black).Last();
            Pocket(last);

            StrokeOutcome o = Resolve(game);

            Assert.That(o.BoardOver && o.MatchOver, Is.True);
            Assert.That(o.MatchWinner, Is.EqualTo(0));
            Assert.That(game.MatchOver, Is.True);
        }

        // ---- solo ----

        [Test]
        public void Solo_CountsStrokesAndFoulPenaltiesAndNeverPassesTheTurn()
        {
            var game = new FreestyleGame(1);
            Assert.That(game.Mode, Is.EqualTo(GameMode.Solo));

            Resolve(game);                                 // miss: 1 stroke
            Pocket(sim.StrikerIndex);
            StrokeOutcome foul = Resolve(game);            // foul: +1 stroke +2 penalty

            Assert.That(foul.Strokes, Is.EqualTo(4));
            Assert.That(foul.TurnContinues, Is.True);
            Assert.That(game.CurrentPlayer, Is.EqualTo(0));
        }

        [Test]
        public void Solo_EndsWhenTheBoardIsClear()
        {
            var game = new FreestyleGame(1);
            foreach (int i in Coins(DiscKind.White).Concat(Coins(DiscKind.Black)).Take(17)) SetPocketed(i);
            Pocket(Coins(DiscKind.Black).Last());
            Pocket(Coins(DiscKind.Queen)[0]);

            StrokeOutcome o = Resolve(game);

            Assert.That(o.BoardOver, Is.True);
            Assert.That(o.Strokes, Is.EqualTo(1));
            Assert.That(o.QueenCovered, Is.True);
        }

        [Test]
        public void Solo_LetsThePlayerShootFromAnySide_OtherModesDoNot()
        {
            Assert.That(new FreestyleGame(1).AnySeat, Is.True);
            Assert.That(new FreestyleGame(2).AnySeat, Is.False);
            Assert.That(new FreestyleGame(4).AnySeat, Is.False);
            Assert.That(new CarromGame().AnySeat, Is.False);
            Assert.That(new CarromGame(null, 4).AnySeat, Is.False);
        }

        [Test]
        public void Ai_InSolo_ReachesACoinBehindItsOwnBaseLine_FromAnotherSide()
        {
            // The last coin sits between seat 0's base line and the cushion behind it: from seat 0 only a bank
            // shot could reach it, which used to leave solo boards that never finished.
            Vec2 behind = BoardSpec.SeatForward(0) * -(board.StrikerLineDistance + 0.06) + BoardSpec.SeatRight(0) * 0.1;
            var solo = new CarromSimulation(board, new PhysicsConfig(), new[] { Disc.Create(DiscKind.Black, behind, board) });
            var game = new FreestyleGame(1);
            AiSettings exact = AiSettings.For(AiDifficulty.Normal);
            exact.AngleNoise = 0;
            exact.PowerNoise = 0;

            ShotInput shot = new AiPlanner(solo, game, exact, 3).PlanNow();
            solo.BeginShot(shot);
            Assert.That(solo.RunUntilSettled(), Is.True);
            StrokeOutcome o = game.ResolveStroke(solo, solo.Events);

            Assert.That(shot.Seat, Is.Not.EqualTo(0), "seat 0 cannot hit it straight");
            Assert.That(o.BoardOver, Is.True, $"shot {shot} did not clear the board");
        }

        // ---- snapshots ----

        [Test]
        public void MatchState_RoundTripsForEveryMode()
        {
            IMatch[] games = { new CarromGame(), new CarromGame(null, 4), new FreestyleGame(3), new FreestyleGame(1) };
            foreach (IMatch g in games)
            {
                Pocket(Coins(DiscKind.White).First(i => sim[i].IsOnBoard));
                Resolve(g);
                IMatch copy = g.CloneMatch();
                Resolve(g);

                copy.Restore(g.Capture());

                Assert.That(copy.CurrentPlayer, Is.EqualTo(g.CurrentPlayer), g.Mode.ToString());
                Assert.That(copy.Score(0), Is.EqualTo(g.Score(0)), g.Mode.ToString());
            }
        }

        // ---- AI in the other modes ----

        [Test]
        public void Ai_PlaysFromTheCurrentSeatInDoubles()
        {
            var game = new CarromGame(null, 4);
            Resolve(game);                                 // player 1 (seat 1, east) to play

            ShotInput shot = new AiPlanner(sim, game, AiSettings.For(AiDifficulty.Easy), 4).PlanNow();

            Assert.That(shot.Seat, Is.EqualTo(1));
            Assert.That(StrikerPlacement.IsClear(sim, 1, shot.Offset), Is.True);
        }

        [Test]
        public void Ai_PotsAnyCoinInPointsMode()
        {
            var game = new FreestyleGame(2);
            int black = Coins(DiscKind.Black)[0];
            Disc d = sim[black];
            d.Position = new Vec2(-0.28, 0.28);
            sim.SetDisc(black, d);
            AiSettings exact = AiSettings.For(AiDifficulty.Normal);
            exact.AngleNoise = 0;
            exact.PowerNoise = 0;

            ShotInput shot = new AiPlanner(sim, game, exact, 9).PlanNow();
            sim.BeginShot(shot);
            sim.RunUntilSettled();
            StrokeOutcome o = game.ResolveStroke(sim, sim.Events);

            Assert.That(o.PointsScored, Is.GreaterThan(0), $"shot {shot} scored nothing");
        }

        [TestCase(0.353, 0.15)]      // against the right cushion
        [TestCase(-0.353, 0.15)]     // against the left cushion
        [TestCase(0.10, 0.353)]      // against the far cushion
        public void Ai_PotsACoinLyingAgainstACushion(double x, double y)
        {
            // The striker cannot meet such a coin for a straight shot (it would have to be inside the cushion),
            // so the AI sends it along the cushion instead.
            var rail = new CarromSimulation(board, new PhysicsConfig(), new[] { Disc.Create(DiscKind.Black, new Vec2(x, y), board) });
            var game = new FreestyleGame(2);
            AiSettings exact = AiSettings.For(AiDifficulty.Normal);
            exact.AngleNoise = 0;
            exact.PowerNoise = 0;

            ShotInput shot = new AiPlanner(rail, game, exact, 5).PlanNow();
            rail.BeginShot(shot);
            Assert.That(rail.RunUntilSettled(), Is.True);
            StrokeOutcome o = game.ResolveStroke(rail, rail.Events);

            Assert.That(o.PointsScored, Is.GreaterThan(0), $"shot {shot} did not pot the coin");
        }

        // ---- positions that used to stall a board for good (found at minimum powder) ----

        /// <summary>Plays the AI's intended shot (no execution error) and says whether the striker touched a coin.</summary>
        private bool AiTouchesACoin(IMatch game, params Disc[] coins)
        {
            var sim = new CarromSimulation(board, new PhysicsConfig { TableDeceleration = BoardPowder.ToDeceleration(0) }, coins);
            var planner = new AiPlanner(sim, game, AiSettings.For(AiDifficulty.Normal), 3);
            planner.PlanNow();
            sim.BeginShot(planner.Intended);
            sim.RunUntilSettled();
            return sim.Events.Any(e => e.Type == ShotEventType.DiscHit && (e.Disc == sim.StrikerIndex || e.Other == sim.StrikerIndex));
        }

        [Test]
        public void Ai_Solo_MovesTwoCoinsThatBlockEachOtherByAPocket()
        {
            // Neither can be potted (each is in the other's way); doing nothing kept them "near a pocket" for ever.
            Assert.That(AiTouchesACoin(new FreestyleGame(1),
                Disc.Create(DiscKind.White, new Vec2(0.311, -0.261), board),
                Disc.Create(DiscKind.Black, new Vec2(0.342, -0.295), board)), Is.True);
        }

        [Test]
        public void Ai_Points_DoesNotPlaySafeByTouchingNothing()
        {
            // Two coins left in the centre: every player touched nothing rather than leave the next one a chance.
            Assert.That(AiTouchesACoin(new FreestyleGame(4),
                Disc.Create(DiscKind.Black, new Vec2(0, 0), board),
                Disc.Create(DiscKind.Black, new Vec2(0, 0.032), board)), Is.True);
        }

        [Test]
        public void Ai_Classic_ReachesItsLastCoinBehindItsBaseLine_OffACushion()
        {
            // Each side's last coin lies behind its own base line, where no forward shot reaches it; hitting the
            // other side's coin could hand them the board. Only a bank shot gets out of it.
            var game = new CarromGame();
            MatchState state = game.Capture();
            state.Queen = QueenStatus.Covered;
            state.QueenPlayer = 1;
            game.Restore(state);
            var white = Disc.Create(DiscKind.White, new Vec2(0.053, -0.352), board);
            var black = Disc.Create(DiscKind.Black, new Vec2(0.347, 0.303), board);

            var sim = new CarromSimulation(board, new PhysicsConfig { TableDeceleration = BoardPowder.ToDeceleration(0) }, new[] { white, black });
            var planner = new AiPlanner(sim, game, AiSettings.For(AiDifficulty.Normal), 3);
            planner.PlanNow();
            sim.BeginShot(planner.Intended);
            sim.RunUntilSettled();

            Assert.That(sim.Events.Any(e => e.Type == ShotEventType.DiscHit && (e.Disc == 0 || e.Other == 0) && (e.Disc == sim.StrikerIndex || e.Other == sim.StrikerIndex)),
                Is.True, $"shot {planner.Intended} did not reach the white coin");
            Assert.That(sim.Events.Any(e => e.Type == ShotEventType.CushionHit && e.Disc == sim.StrikerIndex && e.Time < sim.Events.First(h => h.Type == ShotEventType.DiscHit).Time),
                Is.True, "it should get there off a cushion");
        }
    }
}
