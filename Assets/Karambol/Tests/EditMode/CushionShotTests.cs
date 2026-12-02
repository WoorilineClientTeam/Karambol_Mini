using System.Linq;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    /// <summary>Pots off a cushion: the striker first (a coin behind the base line) and the coin first (a "double").</summary>
    public class CushionShotTests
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

        private int[] OnBoard(DiscKind kind) => Enumerable.Range(0, sim.DiscCount).Where(i => sim[i].Kind == kind && sim[i].IsOnBoard).ToArray();

        private void Move(int index, Vec2 position)
        {
            Disc d = sim[index];
            d.Position = position;
            sim.SetDisc(index, d);
        }

        private void Play(ShotInput shot)
        {
            sim.BeginShot(shot);
            Assert.That(sim.RunUntilSettled(), Is.True);
        }

        /// <summary>Index of the first event of <paramref name="type"/> for <paramref name="disc"/>, or -1.</summary>
        private int FirstEvent(ShotEventType type, int disc)
        {
            for (int i = 0; i < sim.Events.Count; i++)
            {
                ShotEvent e = sim.Events[i];
                if (e.Type == type && (e.Disc == disc || (type == ShotEventType.DiscHit && e.Other == disc))) return i;
            }

            return -1;
        }

        /// <summary>An open board: <paramref name="whiteAt"/> plus black coins, and no last-coin foul.</summary>
        private void OpenBoard(Vec2 whiteAt, params Vec2[] blacksAt)
        {
            var discs = new[] { Disc.Create(DiscKind.White, whiteAt, board) }
                .Concat(blacksAt.Select(b => Disc.Create(DiscKind.Black, b, board)))
                .ToArray();
            sim = new CarromSimulation(board, new PhysicsConfig(), discs);
            game = new CarromGame(new RulesConfig { LastCoinBeforeQueenIsFoul = false });
        }

        [TestCase(AiDifficulty.Normal)]
        [TestCase(AiDifficulty.Hard)]
        public void CoinBehindTheBaseLine_IsPottedOffACushion(AiDifficulty difficulty)
        {
            // Below player 0's base line (y = -0.25), near the bottom-left pocket: the striker would have to go
            // backwards to meet it straight, so it goes up and comes back down off the far cushion.
            OpenBoard(new Vec2(-0.30, -0.30), new Vec2(0.05, 0.05), new Vec2(0.2, 0.15));
            int white = 0;

            ShotInput shot = new AiPlanner(sim, game, Exact(difficulty), seed: 7).PlanNow();
            Play(shot);

            Assert.That(sim[white].State, Is.EqualTo(DiscState.Pocketed), $"shot {shot} left the coin");
            int cushion = FirstEvent(ShotEventType.CushionHit, sim.StrikerIndex);
            int touch = FirstEvent(ShotEventType.DiscHit, sim.StrikerIndex);
            Assert.That(cushion, Is.GreaterThanOrEqualTo(0).And.LessThan(touch), "the striker came off a cushion first");
        }

        [Test]
        public void ScreenedCoin_IsPottedOffACushion_OnHard()
        {
            // An open board: one white by the left cushion, its straight lines to both top pockets blocked by black
            // coins; the bottom pockets are behind it (the striker comes from below). Only a double pots it: off
            // the left cushion and across into the top-right pocket.
            var at = new Vec2(-0.25, 0);
            OpenBoard(at, at + (board.PocketCenter(2) - at).Normalized * 0.04, at + (board.PocketCenter(3) - at).Normalized * 0.04);
            int white = 0;
            foreach (int p in new[] { 2, 3 })
            {
                AimPrediction straight = AimGuide.Predict(sim, at, (board.PocketCenter(p) - at).Normalized, sim[white].Radius, sim[white].Mass, white);
                Assert.That(straight.Kind, Is.EqualTo(AimHitKind.Disc), $"pocket {p} should be screened");
            }

            ShotInput shot = new AiPlanner(sim, game, Exact(AiDifficulty.Hard), seed: 7).PlanNow();
            Play(shot);

            Assert.That(sim[white].State, Is.EqualTo(DiscState.Pocketed), $"shot {shot} left the coin");
            int cushion = FirstEvent(ShotEventType.CushionHit, white);
            int pocketed = FirstEvent(ShotEventType.Pocketed, white);
            Assert.That(cushion, Is.GreaterThanOrEqualTo(0).And.LessThan(pocketed), "the coin came off a cushion into the pocket");
        }

        [Test]
        public void CushionPots_ByLevel()
        {
            Assert.That(AiSettings.For(AiDifficulty.Easy).StrikerBanks, Is.False);
            Assert.That(AiSettings.For(AiDifficulty.Easy).MaxBankShots, Is.EqualTo(0));
            Assert.That(AiSettings.For(AiDifficulty.Normal).StrikerBanks, Is.True);
            Assert.That(AiSettings.For(AiDifficulty.Normal).CoinBanks, Is.False);
            Assert.That(AiSettings.For(AiDifficulty.Hard).StrikerBanks, Is.True);
            Assert.That(AiSettings.For(AiDifficulty.Hard).CoinBanks, Is.True);
        }
    }
}
