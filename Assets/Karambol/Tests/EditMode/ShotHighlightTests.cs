using System.Linq;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    /// <summary>Which shots get a close-up, where the camera looks, and what the slow motion costs.</summary>
    public class ShotHighlightTests
    {
        private BoardSpec board;
        private CarromSimulation sim;
        private IMatch game;

        [SetUp]
        public void SetUp()
        {
            board = new BoardSpec();
        }

        /// <summary>An open ICF board (player 0 plays white), past the break.</summary>
        private void OpenBoard(params (DiscKind kind, Vec2 at)[] discs)
        {
            sim = new CarromSimulation(board, new PhysicsConfig(), discs.Select(d => Disc.Create(d.kind, d.at, board)).ToArray());
            game = new CarromGame(new RulesConfig { LastCoinBeforeQueenIsFoul = false });
            PastTheBreak();
        }

        /// <summary>Two strokes that touch nothing: player 0 is up again, and it is not the break any more.</summary>
        private void PastTheBreak()
        {
            for (int i = 0; i < 2; i++) game.ResolveStroke(sim, System.Array.Empty<ShotEvent>());
            Assert.That(game.IsBreak, Is.False);
            Assert.That(game.CurrentPlayer, Is.EqualTo(0));
        }

        /// <summary>Seat 0 aims the striker at the spot that sends <paramref name="coin"/> straight at <paramref name="pocket"/>.</summary>
        private ShotInput Aim(int coin, int pocket, double offset, double power)
        {
            Vec2 c = sim[coin].Position;
            Vec2 u = (board.PocketCenter(pocket) - c).Normalized;
            Vec2 ghost = c - u * (sim[coin].Radius + board.StrikerRadius);
            Vec2 from = board.StrikerPosition(0, offset);
            return new ShotInput(0, offset, AimMath.AngleFromDirection(0, (ghost - from).Normalized), power);
        }

        /// <summary>Fires <paramref name="shot"/>, finds its highlight, then plays it out for real.</summary>
        private ShotHighlight Fire(ShotInput shot)
        {
            sim.BeginShot(shot);
            ShotHighlight h = ShotHighlight.Find(sim, game);
            Assert.That(sim.Time, Is.Zero, "finding the highlight leaves the shot alone");
            Assert.That(sim.RunUntilSettled(), Is.True);
            return h;
        }

        private static AiSettings Exact(AiDifficulty difficulty)
        {
            AiSettings s = AiSettings.For(difficulty);
            s.AngleNoise = 0;
            s.PowerNoise = 0;
            return s;
        }

        [Test]
        public void ShortStraightPot_IsNotAHighlight()
        {
            OpenBoard((DiscKind.White, new Vec2(-0.26, 0.26)), (DiscKind.White, new Vec2(0.25, -0.05)), (DiscKind.Black, new Vec2(0.1, 0.15)));

            ShotHighlight h = Fire(Aim(0, 3, -0.1, 0.6));

            Assert.That(sim[0].State, Is.EqualTo(DiscState.Pocketed), "the coin went in");
            Assert.That(h, Is.Null);
        }

        [Test]
        public void LongPotOnItsOwn_IsNotAHighlight()
        {
            // Nice, but alone it would come up too often: it needs something else with it.
            OpenBoard((DiscKind.White, new Vec2(0.15, -0.12)), (DiscKind.White, new Vec2(0.3, 0.05)), (DiscKind.Black, new Vec2(0.25, 0.28)));
            Assert.That((sim[0].Position - board.PocketCenter(3)).Length, Is.GreaterThan(ShotHighlight.LongDistance));

            ShotHighlight h = Fire(Aim(0, 3, 0.2, 0.9));

            Assert.That(sim[0].State, Is.EqualTo(DiscState.Pocketed), "the coin went in");
            Assert.That(h, Is.Null);
        }

        [Test]
        public void LastCoin_IsAFinish_WithTheCameraOnItsPocket()
        {
            // Player 0's only white sits below their base line: the planner taps it in off the far cushion. A tap
            // off the pocket's lip is not a bank, but the coin wins the board.
            OpenBoard((DiscKind.White, new Vec2(-0.30, -0.30)), (DiscKind.Black, new Vec2(0.05, 0.05)), (DiscKind.Black, new Vec2(0.2, 0.15)));

            ShotHighlight h = Fire(new AiPlanner(sim, game, Exact(AiDifficulty.Normal), seed: 7).PlanNow());

            Assert.That(sim[0].State, Is.EqualTo(DiscState.Pocketed), "the coin went in");
            Assert.That(h, Is.Not.Null);
            Assert.That(h.Reasons, Is.EqualTo(HighlightReason.Finish));
            Assert.That(h.Main, Is.EqualTo(HighlightReason.Finish));
            Assert.That(h.Worth, Is.GreaterThanOrEqualTo(3));
            Assert.That(h.Disc, Is.EqualTo(0));
            Assert.That(h.Pocket, Is.EqualTo(0));
            Assert.That((h.Focus - board.PocketCenter(0)).Length, Is.LessThan(1e-9));
            Assert.That(h.Zoom, Is.GreaterThan(1.5));
            Assert.That(h.Time, Is.EqualTo(sim.Events.First(e => e.Type == ShotEventType.Pocketed && e.Disc == 0).Time));
            Assert.That(h.ExtraSeconds, Is.GreaterThan(0.3).And.LessThan(1.0));
        }

        [Test]
        public void CoinOffACushion_IsABank()
        {
            // White 0 is behind the base line; white 1 is screened by the blacks from a straight pot. Hard sends
            // white 1 in off a cushion, into the top-left pocket.
            OpenBoard((DiscKind.White, new Vec2(-0.15, -0.31)), (DiscKind.White, new Vec2(0.05, 0.12)),
                (DiscKind.Black, new Vec2(0.05, 0.05)), (DiscKind.Black, new Vec2(0.2, 0.15)));

            ShotHighlight h = Fire(new AiPlanner(sim, game, Exact(AiDifficulty.Hard), seed: 7).PlanNow());

            Assert.That(sim[1].State, Is.EqualTo(DiscState.Pocketed), "the coin went in");
            Assert.That(h, Is.Not.Null);
            Assert.That(h.Main, Is.EqualTo(HighlightReason.Bank));
            Assert.That(h.Disc, Is.EqualTo(1));
            Assert.That(h.Pocket, Is.EqualTo(3));
            int bounce = sim.Events.ToList().FindIndex(e => e.Type == ShotEventType.CushionHit && e.Disc == 1);
            int drop = sim.Events.ToList().FindIndex(e => e.Type == ShotEventType.Pocketed && e.Disc == 1);
            Assert.That(bounce, Is.GreaterThanOrEqualTo(0).And.LessThan(drop), "the coin came off a cushion into the pocket");
        }

        [Test]
        public void Queen_IsAHighlight_EvenOnABreakAndUpClose()
        {
            sim = new CarromSimulation(board, new PhysicsConfig(), new[]
            {
                Disc.Create(DiscKind.Queen, new Vec2(-0.26, 0.26), board),
                Disc.Create(DiscKind.White, new Vec2(0.25, -0.05), board),
                Disc.Create(DiscKind.Black, new Vec2(0.1, 0.15), board),
            });
            game = new FreestyleGame(2);
            Assert.That(game.IsBreak, Is.True);

            ShotHighlight h = Fire(Aim(0, 3, -0.1, 0.6));

            Assert.That(sim[0].State, Is.EqualTo(DiscState.Pocketed), "the queen went in");
            Assert.That(h, Is.Not.Null);
            Assert.That(h.Main, Is.EqualTo(HighlightReason.Queen));
        }

        [Test]
        public void SlowMotion_EasesInAndOut_AndItsCostIsKnown()
        {
            var h = new ShotHighlight(HighlightReason.Long, HighlightReason.Long, 0, 0, time: 1.0, shotLength: 3.0, Vec2.Zero, 1.8, 1);

            Assert.That(h.PlaybackScale(0.5), Is.EqualTo(1));
            Assert.That(h.PlaybackScale(0.7), Is.EqualTo(1 + (ShotHighlight.SlowScale - 1) * 0.5).Within(1e-9), "halfway down the ramp");
            Assert.That(h.PlaybackScale(1.0), Is.EqualTo(ShotHighlight.SlowScale));
            Assert.That(h.PlaybackScale(1.2), Is.EqualTo((1 + ShotHighlight.SlowScale) * 0.5).Within(1e-9), "halfway back up");
            Assert.That(h.PlaybackScale(1.3), Is.EqualTo(1));
            Assert.That(h.CameraStart, Is.EqualTo(1.0 - ShotHighlight.Lead).Within(1e-9));

            // 0.4 s at 0.35x, plus two 0.1 s ramps: ∫ (1/s - 1) = 0.4 (1/0.35 - 1) + 2 · 0.1 (ln(1/0.35)/0.65 - 1).
            double ramp = 0.1 * (System.Math.Log(1 / 0.35) / 0.65 - 1);
            Assert.That(h.ExtraSeconds, Is.EqualTo(0.4 * (1 / 0.35 - 1) + 2 * ramp).Within(0.005));

            // A shot that stops just after the drop only pays for the part it plays.
            var shortShot = new ShotHighlight(HighlightReason.Long, HighlightReason.Long, 0, 0, time: 1.0, shotLength: 1.05, Vec2.Zero, 1.8, 1);
            Assert.That(shortShot.ExtraSeconds, Is.LessThan(h.ExtraSeconds - 0.2));
        }
    }
}
