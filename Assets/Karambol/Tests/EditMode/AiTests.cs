using System;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    public class AiTests
    {
        private BoardSpec board;
        private CarromSimulation sim;
        private CarromGame game;

        [SetUp]
        public void SetUp()
        {
            board = new BoardSpec();
            sim = new CarromSimulation(board, new PhysicsConfig(), StandardLayout.Create(board));
            game = new CarromGame();
        }

        private static AiSettings Exact(AiDifficulty difficulty)
        {
            AiSettings s = AiSettings.For(difficulty);
            s.AngleNoise = 0;
            s.PowerNoise = 0;
            return s;
        }

        private int FirstOnBoard(DiscKind kind) => Enumerable.Range(0, sim.DiscCount).First(i => sim[i].Kind == kind && sim[i].IsOnBoard);

        private void MoveDisc(int index, double x, double y)
        {
            Disc d = sim[index];
            d.Position = new Vec2(x, y);
            sim.SetDisc(index, d);
        }

        private StrokeOutcome Play(ShotInput shot)
        {
            sim.BeginShot(shot);
            Assert.That(sim.RunUntilSettled(), Is.True);
            return game.ResolveStroke(sim, sim.Events);
        }

        [TestCase(AiDifficulty.Normal)]
        [TestCase(AiDifficulty.Hard)]
        public void SitterNearAPocket_IsPotted(AiDifficulty difficulty)
        {
            MoveDisc(FirstOnBoard(DiscKind.White), 0.28, 0.28);
            var planner = new AiPlanner(sim, game, Exact(difficulty), seed: 7);

            ShotInput shot = planner.PlanNow();
            StrokeOutcome o = Play(shot);

            Assert.That(o.OwnPocketed, Is.GreaterThanOrEqualTo(1), $"shot {shot} pocketed nothing");
            Assert.That(o.Foul, Is.EqualTo(FoulKind.None));
            Assert.That(o.TurnContinues, Is.True);
        }

        [TestCase(AiDifficulty.Easy)]
        [TestCase(AiDifficulty.Normal)]
        [TestCase(AiDifficulty.Hard)]
        public void BreakShot_IsLegal(AiDifficulty difficulty)
        {
            var planner = new AiPlanner(sim, game, AiSettings.For(difficulty), seed: 3);

            ShotInput shot = planner.PlanNow();

            Assert.That(shot.Seat, Is.EqualTo(0));
            Assert.That(StrikerPlacement.IsClear(sim, shot.Seat, shot.Offset), Is.True);
            Assert.That(Math.Abs(shot.Angle), Is.LessThanOrEqualTo(85 * Math.PI / 180 + 1e-9));
            Assert.That(shot.Power, Is.GreaterThan(0).And.LessThanOrEqualTo(1));
            Assert.That(planner.Simulations, Is.GreaterThan(0));
        }

        [Test]
        public void SameSeed_SameShot()
        {
            ShotInput a = new AiPlanner(sim, game, AiSettings.For(AiDifficulty.Normal), seed: 11).PlanNow();
            ShotInput b = new AiPlanner(sim, game, AiSettings.For(AiDifficulty.Normal), seed: 11).PlanNow();

            Assert.That(b, Is.EqualTo(a));
        }

        [Test]
        public void TimeSlicedPlanning_MatchesPlanningInOneGo()
        {
            var sliced = new AiPlanner(sim, game, AiSettings.For(AiDifficulty.Hard), seed: 5);
            int steps = 0;
            while (!sliced.Step(0))
            {
                steps++;
            }

            ShotInput whole = new AiPlanner(sim, game, AiSettings.For(AiDifficulty.Hard), seed: 5).PlanNow();

            Assert.That(steps, Is.GreaterThan(10), "a zero budget should do one piece of work per step");
            Assert.That(sliced.Result, Is.EqualTo(whole));
        }

        [Test]
        public void PlanningDoesNotTouchTheRealBoardOrMatch()
        {
            Vec2 queenBefore = sim[FirstOnBoard(DiscKind.Queen)].Position;

            new AiPlanner(sim, game, AiSettings.For(AiDifficulty.Normal), seed: 1).PlanNow();

            Assert.That(sim[FirstOnBoard(DiscKind.Queen)].Position, Is.EqualTo(queenBefore));
            Assert.That(sim.StrikerIndex, Is.EqualTo(-1), "the real board never got a striker");
            Assert.That(game.CurrentPlayer, Is.EqualTo(0));
            Assert.That(game.LastOutcome, Is.Null);
        }

        [Test]
        public void SecondPlayer_PlansFromTheirSeat()
        {
            game.ResolveStroke(sim, Array.Empty<ShotEvent>());   // player 0 misses
            Assert.That(game.CurrentPlayer, Is.EqualTo(1));

            ShotInput shot = new AiPlanner(sim, game, AiSettings.For(AiDifficulty.Easy), seed: 2).PlanNow();

            Assert.That(shot.Seat, Is.EqualTo(2));
        }

        [Test]
        public void Scoring_WinningBeatsPottingAndFoulsCost()
        {
            var win = new StrokeOutcome { BoardOver = true, BoardWinner = 0, BoardPoints = 3 };
            var pot = new StrokeOutcome { OwnPocketed = 3, TurnContinues = true, QueenCovered = true };
            var nothing = new StrokeOutcome();
            var foul = new StrokeOutcome { Foul = FoulKind.StrikerPocketed, StrikerPocketed = true };
            var loss = new StrokeOutcome { BoardOver = true, BoardWinner = 1, BoardPoints = 1 };

            double Score(StrokeOutcome o) => AiPlanner.ScoreOutcome(o, sim, 0, DiscKind.White);

            Assert.That(Score(win), Is.GreaterThan(Score(pot)));
            Assert.That(Score(pot), Is.GreaterThan(Score(nothing)));
            Assert.That(Score(nothing), Is.GreaterThan(Score(foul)));
            Assert.That(Score(foul), Is.GreaterThan(Score(loss)));
        }

        [Test]
        public void PlanningCost_IsReported()
        {
            foreach (AiDifficulty d in new[] { AiDifficulty.Easy, AiDifficulty.Normal, AiDifficulty.Hard })
            {
                var watch = Stopwatch.StartNew();
                var planner = new AiPlanner(sim, game, AiSettings.For(d), seed: 1);
                planner.PlanNow();
                TestContext.WriteLine($"{d}: {planner.CandidateCount} candidates, {planner.Simulations} simulations, {watch.ElapsedMilliseconds} ms");
                Assert.That(watch.Elapsed.TotalSeconds, Is.LessThan(10));
            }
        }
    }
}
