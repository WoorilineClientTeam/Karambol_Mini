using System.Collections.Generic;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    /// <summary>The trick shots: laid out on the board, every solution makes its shot, attempts and stars.</summary>
    public class TrickShotTests
    {
        private BoardSpec board;
        private PhysicsConfig physics;

        [SetUp]
        public void SetUp()
        {
            board = new BoardSpec();
            physics = TrickShots.Physics(new PhysicsConfig());
        }

        [Test]
        public void Layouts_AreOnTheBoard_ApartAndSolved()
        {
            Assert.That(TrickShots.All.Length, Is.GreaterThanOrEqualTo(18));
            var ids = new HashSet<string>();
            for (int t = 0; t < TrickShots.All.Length; t++)
            {
                TrickShot shot = TrickShots.All[t];
                Assert.IsTrue(ids.Add(shot.Id), $"trick shot {t + 1}: id {shot.Id} twice");
                Disc[] discs = shot.Layout(board);
                Assert.That(discs[0].Kind, Is.EqualTo(DiscKind.Striker), $"trick shot {t + 1}");
                if (shot.FixedOffset.HasValue)
                {
                    Assert.IsTrue(shot.OneStroke, $"trick shot {t + 1}: a set spot is for one-stroke goals");
                    Assert.IsTrue(StrikerPlacement.IsLegalOffset(board, shot.FixedOffset.Value), $"trick shot {t + 1}: spot");
                    Assert.That(discs[0].Position.X, Is.EqualTo(board.StrikerPosition(0, shot.FixedOffset.Value).X).Within(1e-9), $"trick shot {t + 1}");
                    foreach (ShotInput stroke in shot.Solution) Assert.That(stroke.Offset, Is.EqualTo(shot.FixedOffset.Value), $"trick shot {t + 1}: solution from the set spot");
                }

                if (shot.Goal == TrickGoal.Queen) Assert.That(shot.Coins, Has.Some.Matches<(DiscKind kind, double x, double y)>(c => c.kind == DiscKind.Queen), $"trick shot {t + 1}");
                for (int i = 1; i < discs.Length; i++)
                {
                    Assert.IsTrue(board.IsInsidePlayingArea(discs[i].Position, board.CoinRadius), $"trick shot {t + 1}, coin {i}");
                    for (int j = i + 1; j < discs.Length; j++)
                    {
                        Assert.That((discs[i].Position - discs[j].Position).Length, Is.GreaterThanOrEqualTo(board.CoinRadius * 2 - 1e-9), $"trick shot {t + 1}, coins {i} and {j}");
                    }
                }

                Assert.That(shot.Solution.Count, Is.GreaterThan(0), $"trick shot {t + 1}");
                if (shot.OneStroke) Assert.That(shot.Solution.Count, Is.EqualTo(1), $"trick shot {t + 1}");
                else Assert.That(shot.Par, Is.GreaterThan(shot.Best), $"trick shot {t + 1}");
            }
        }

        [Test]
        public void EverySolution_MakesItsTrickShot_ForThreeStars()
        {
            for (int t = 0; t < TrickShots.All.Length; t++)
            {
                TrickShot shot = TrickShots.All[t];
                var sim = new CarromSimulation(board, physics, shot.Layout(board));
                var game = new TrickShotGame(shot, board);
                foreach (ShotInput stroke in shot.Solution)
                {
                    Assert.IsFalse(game.BoardOver, $"trick shot {t + 1}: over before its last stroke");
                    Assert.IsTrue(StrikerPlacement.IsClear(sim, 0, stroke.Offset), $"trick shot {t + 1}: striker spot {stroke.Offset}");
                    sim.BeginShot(stroke);
                    if (!sim.RunUntilSettled()) sim.StopAllDiscs();
                    game.ResolveStroke(sim, sim.Events);
                }

                Assert.IsTrue(game.MatchOver, $"trick shot {t + 1} ({shot.Goal}) is not made by its solution");
                Assert.That(shot.Stars(game.Count), Is.EqualTo(3), $"trick shot {t + 1}");
            }
        }

        [Test]
        public void AMiss_EndsTheAttempt_AndTheNextOneStartsAgain()
        {
            TrickShot shot = System.Array.Find(TrickShots.All, s => s.Goal == TrickGoal.Bank);
            var sim = new CarromSimulation(board, physics, shot.Layout(board));
            var game = new TrickShotGame(shot, board);
            Assert.IsFalse(game.AnySeat);

            sim.BeginShot(new ShotInput(0, 0, 0, 0.05));   // a nudge that reaches nothing
            sim.RunUntilSettled();
            StrokeOutcome o = game.ResolveStroke(sim, sim.Events);
            Assert.IsTrue(o.BoardOver);
            Assert.IsFalse(o.MatchOver);
            Assert.IsFalse(game.MatchOver);

            game.StartNextBoard();
            Assert.That(game.Attempt, Is.EqualTo(2));
            Assert.IsFalse(game.BoardOver);
            Assert.IsTrue(game.IsBreak);
        }

        [Test]
        public void Stars_GoByStrokesForAClear_AndAttemptsOtherwise()
        {
            var clear = new TrickShot("test-clear", TrickGoal.Clear, 5, new[] { (DiscKind.White, 0.0, 0.1) },
                new ShotInput(0, 0, 0, 0.5), new ShotInput(0, 0, 0, 0.5), new ShotInput(0, 0, 0, 0.5));
            Assert.That(clear.Stars(3), Is.EqualTo(3));
            Assert.That(clear.Stars(5), Is.EqualTo(2));
            Assert.That(clear.Stars(6), Is.EqualTo(1));

            var bank = new TrickShot("test-bank", TrickGoal.Bank, 0, new[] { (DiscKind.White, 0.0, 0.1) }, new ShotInput(0, 0, 0, 0.5));
            Assert.That(bank.Stars(1), Is.EqualTo(3));
            Assert.That(bank.Stars(3), Is.EqualTo(2));
            Assert.That(bank.Stars(4), Is.EqualTo(1));
        }

        [Test]
        public void AMiss_SaysWhy()
        {
            Disc[] before =
            {
                Disc.Create(DiscKind.Striker, board.StrikerPosition(0, 0), board),
                Disc.Create(DiscKind.White, new Vec2(0.2, 0.2), board),
                Disc.Create(DiscKind.Queen, new Vec2(-0.2, 0.2), board),
            };
            ShotEvent Drop(int disc, double time) => new ShotEvent(time, ShotEventType.Pocketed, disc, disc, board.PocketCenter(disc % 4), 1);
            var none = new List<ShotEvent>();
            var coin = new List<ShotEvent> { Drop(1, 0.5) };
            var queen = new List<ShotEvent> { Drop(2, 0.5) };
            var both = new List<ShotEvent> { Drop(1, 0.5), Drop(2, 0.6) };
            var striker = new List<ShotEvent> { Drop(1, 0.5), Drop(2, 0.6), Drop(0, 0.7) };

            Assert.That(TrickShot.Judge(TrickGoal.Queen, before, both, 0, board), Is.EqualTo(TrickMiss.None));
            Assert.That(TrickShot.Judge(TrickGoal.Queen, before, queen, 0, board), Is.EqualTo(TrickMiss.QueenAlone));
            Assert.That(TrickShot.Judge(TrickGoal.Queen, before, coin, 0, board), Is.EqualTo(TrickMiss.NoQueen));
            Assert.That(TrickShot.Judge(TrickGoal.Queen, before, striker, 0, board), Is.EqualTo(TrickMiss.Striker));
            Assert.That(TrickShot.Judge(TrickGoal.Double, before, coin, 0, board), Is.EqualTo(TrickMiss.OnlyOne));
            Assert.That(TrickShot.Judge(TrickGoal.Bank, before, none, 0, board), Is.EqualTo(TrickMiss.Nothing));
            Assert.That(TrickShot.Judge(TrickGoal.Bank, before, coin, 0, board), Is.EqualTo(TrickMiss.NoBank));
            Assert.That(TrickShot.Judge(TrickGoal.Combination, before, coin, 0, board), Is.EqualTo(TrickMiss.NoCombination));
        }

        [Test]
        public void APocketedStriker_NeverMakesTheGoal()
        {
            Disc[] before =
            {
                Disc.Create(DiscKind.Striker, board.StrikerPosition(0, 0), board),
                Disc.Create(DiscKind.White, new Vec2(0.2, 0.2), board),
                Disc.Create(DiscKind.Black, new Vec2(-0.2, 0.2), board),
            };
            var two = new List<ShotEvent>
            {
                new ShotEvent(0.5, ShotEventType.Pocketed, 1, 1, board.PocketCenter(1), 1),
                new ShotEvent(0.6, ShotEventType.Pocketed, 2, 2, board.PocketCenter(2), 1),
            };
            Assert.IsTrue(TrickShot.Achieves(TrickGoal.Double, before, two, 0, board));

            two.Add(new ShotEvent(0.9, ShotEventType.Pocketed, 0, 0, board.PocketCenter(0), 1));
            Assert.IsFalse(TrickShot.Achieves(TrickGoal.Double, before, two, 0, board));
        }
    }
}
