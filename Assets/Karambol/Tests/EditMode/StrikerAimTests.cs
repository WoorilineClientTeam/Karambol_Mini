using System;
using System.Linq;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    public class StrikerAimTests
    {
        private const double Eps = 1e-9;

        private static CarromSimulation EmptyBoard(params Disc[] discs) => new CarromSimulation(new BoardSpec(), new PhysicsConfig(), discs);

        private static Disc CoinAt(double x, double y) => Disc.Create(DiscKind.White, new Vec2(x, y), new BoardSpec());

        // ---- placement ----

        [TestCase(0.1, 0.1)]
        [TestCase(0.19, 0.18255)]
        [TestCase(0.21, 0.21435)]
        [TestCase(0.5, 0.2191)]
        [TestCase(-0.21, -0.21435)]
        [TestCase(-0.19, -0.18255)]
        public void LegalizeOffset_ClampsAndLeavesThePartlyCoveredBand(double offset, double expected)
        {
            Assert.That(StrikerPlacement.LegalizeOffset(new BoardSpec(), offset), Is.EqualTo(expected).Within(1e-6));
        }

        [TestCase(0.0, true)]
        [TestCase(0.18, true)]
        [TestCase(0.2, false)]
        [TestCase(-0.2, false)]
        [TestCase(0.215, true)]
        [TestCase(0.22, false)]
        public void IsLegalOffset_FollowsTheBaseCircleRule(double offset, bool legal)
        {
            Assert.That(StrikerPlacement.IsLegalOffset(new BoardSpec(), offset), Is.EqualTo(legal));
        }

        [Test]
        public void Striker_CannotBePlacedOnACoin()
        {
            var board = new BoardSpec();
            double lineY = -board.StrikerLineDistance;
            CarromSimulation sim = EmptyBoard(CoinAt(0.05, lineY));
            double touching = board.StrikerRadius + board.CoinRadius;

            Assert.That(StrikerPlacement.IsClear(sim, 0, 0.05), Is.False);
            Assert.That(StrikerPlacement.IsClear(sim, 0, 0.05 + touching - 0.001), Is.False);
            Assert.That(StrikerPlacement.IsClear(sim, 0, 0.05 + touching + 0.001), Is.True);
        }

        [Test]
        public void TryFindClearOffset_MovesToTheNearestFreeSpot()
        {
            var board = new BoardSpec();
            CarromSimulation sim = EmptyBoard(CoinAt(0.04, -board.StrikerLineDistance));
            double touching = board.StrikerRadius + board.CoinRadius;

            Assert.That(StrikerPlacement.TryFindClearOffset(sim, 0, 0.05, out double offset), Is.True);

            Assert.That(offset, Is.EqualTo(0.04 + touching).Within(0.001), "nearest free side is to the right of the coin");
            Assert.That(StrikerPlacement.IsClear(sim, 0, offset), Is.True);
        }

        [Test]
        public void TryFindClearOffset_KeepsAClearSpot()
        {
            CarromSimulation sim = EmptyBoard();

            Assert.That(StrikerPlacement.TryFindClearOffset(sim, 2, 0.07, out double offset), Is.True);
            Assert.That(offset, Is.EqualTo(0.07).Within(Eps));
        }

        [Test]
        public void PlacementCheck_IgnoresTheStrikerItself()
        {
            CarromSimulation sim = EmptyBoard();
            sim.PlaceStriker(0, 0);

            Assert.That(StrikerPlacement.IsClear(sim, 0, 0.01), Is.True);
        }

        // ---- slingshot ----

        [Test]
        public void Pull_StraightBack_AimsStraightAheadAtProportionalPower()
        {
            var board = new BoardSpec();
            Vec2 striker = board.StrikerPosition(0, 0);

            ShotInput shot = AimMath.FromPull(0, 0, striker, striker + new Vec2(0, -0.09), maxPull: 0.18);

            Assert.That(shot.Angle, Is.EqualTo(0).Within(Eps));
            Assert.That(shot.Power, Is.EqualTo(0.5).Within(Eps));
        }

        [Test]
        public void Pull_DownAndRight_AimsLeft()
        {
            Vec2 striker = new BoardSpec().StrikerPosition(0, 0);

            ShotInput shot = AimMath.FromPull(0, 0, striker, striker + new Vec2(0.05, -0.05), maxPull: 0.18);

            Assert.That(shot.Angle, Is.EqualTo(Math.PI / 4).Within(Eps));
        }

        [Test]
        public void Pull_Forward_IsClampedToTheAimLimit()
        {
            Vec2 striker = new BoardSpec().StrikerPosition(0, 0);

            ShotInput shot = AimMath.FromPull(0, 0, striker, striker + new Vec2(0.01, 0.05), maxPull: 0.18);

            Assert.That(Math.Abs(shot.Angle), Is.EqualTo(AimMath.DefaultMaxAngle).Within(Eps));
        }

        [Test]
        public void Pull_PowerCapsAtOne()
        {
            Vec2 striker = new BoardSpec().StrikerPosition(0, 0);

            ShotInput shot = AimMath.FromPull(0, 0, striker, striker + new Vec2(0, -0.5), maxPull: 0.18);

            Assert.That(shot.Power, Is.EqualTo(1));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void Pull_StraightBack_IsStraightAheadForEverySeat(int seat)
        {
            var board = new BoardSpec();
            Vec2 striker = board.StrikerPosition(seat, 0.03);
            Vec2 back = BoardSpec.SeatForward(seat) * -0.05;

            ShotInput shot = AimMath.FromPull(seat, 0.03, striker, striker + back, maxPull: 0.1);

            Assert.That(shot.Angle, Is.EqualTo(0).Within(Eps));
            Assert.That(AimMath.DirectionFromAngle(seat, shot.Angle).X, Is.EqualTo(BoardSpec.SeatForward(seat).X).Within(Eps));
            Assert.That(AimMath.DirectionFromAngle(seat, shot.Angle).Y, Is.EqualTo(BoardSpec.SeatForward(seat).Y).Within(Eps));
        }

        // ---- first-hit guide ----

        [Test]
        public void Guide_StraightAtCoin_StopsTouchingIt()
        {
            var board = new BoardSpec();
            CarromSimulation sim = EmptyBoard(CoinAt(0, 0));
            sim.PlaceStriker(0, 0);

            AimPrediction p = AimGuide.PredictStriker(sim, new Vec2(0, 1));

            Assert.That(p.Kind, Is.EqualTo(AimHitKind.Disc));
            Assert.That(p.Target, Is.EqualTo(0));
            Assert.That(p.Contact.Y, Is.EqualTo(-(board.StrikerRadius + board.CoinRadius)).Within(Eps));
            Assert.That(p.TargetDirection.Y, Is.EqualTo(1).Within(Eps));
        }

        [Test]
        public void Guide_CutShot_MatchesWhatTheSimulationDoes()
        {
            CarromSimulation sim = EmptyBoard(CoinAt(0.02, 0.05));
            var shot = new ShotInput(0, -0.03, -0.1, 0.6);
            sim.PlaceStriker(shot.Seat, shot.Offset);
            Vec2 aim = AimMath.DirectionFromAngle(shot.Seat, shot.Angle);

            AimPrediction p = AimGuide.PredictStriker(sim, aim);
            Assert.That(p.Kind, Is.EqualTo(AimHitKind.Disc), "this shot should clip the coin");

            sim.BeginShot(shot);
            while (!sim.Events.Any(e => e.Type == ShotEventType.DiscHit))
            {
                sim.Step();
            }

            Vec2 coinDir = sim[0].Velocity.Normalized;
            Vec2 strikerDir = sim[sim.StrikerIndex].Velocity.Normalized;
            Assert.That(coinDir.X, Is.EqualTo(p.TargetDirection.X).Within(1e-6));
            Assert.That(coinDir.Y, Is.EqualTo(p.TargetDirection.Y).Within(1e-6));
            Assert.That(strikerDir.X, Is.EqualTo(p.StrikerDirection.X).Within(1e-6));
            Assert.That(strikerDir.Y, Is.EqualTo(p.StrikerDirection.Y).Within(1e-6));
        }

        [Test]
        public void Guide_EmptyBoard_ShowsCushionBounce()
        {
            var physics = new PhysicsConfig();
            CarromSimulation sim = EmptyBoard();
            sim.PlaceStriker(0, 0);
            Vec2 aim = new Vec2(1, 1).Normalized;

            AimPrediction p = AimGuide.PredictStriker(sim, aim);

            Assert.That(p.Kind, Is.EqualTo(AimHitKind.Cushion));
            Assert.That(p.Target, Is.EqualTo(1), "east cushion comes first");

            // Back out at the restitution; along the cushion, friction takes friction x (1 + e) x the run into it.
            double e = physics.CushionRestitution;
            Vec2 expected = new Vec2(-e * aim.X, aim.Y - physics.CushionFriction * (1 + e) * aim.X).Normalized;
            Assert.That(p.StrikerDirection.X, Is.EqualTo(expected.X).Within(Eps));
            Assert.That(p.StrikerDirection.Y, Is.EqualTo(expected.Y).Within(Eps));
        }

        [TestCase(3.0)]
        [TestCase(8.0)]
        [TestCase(25.0)]
        [TestCase(-15.0)]
        public void Guide_CushionBounce_MatchesTheSimulation(double degrees)
        {
            // Off the far cushion at a few angles, steep enough at 3 and 8 degrees for friction to stop the run
            // along it: the guide's direction after the bounce is the one the striker really takes.
            var physics = new PhysicsConfig();
            CarromSimulation sim = EmptyBoard();
            var shot = new ShotInput(0, 0, degrees * Math.PI / 180, 0.6);
            sim.PlaceStriker(0, 0);
            AimPrediction p = AimGuide.PredictStriker(sim, shot.StrikerVelocity(physics));
            Assert.That(p.Kind, Is.EqualTo(AimHitKind.Cushion));

            sim.BeginShot(shot);
            while (!sim.Events.Any(ev => ev.Type == ShotEventType.CushionHit))
            {
                sim.Step();
            }

            Vec2 real = sim[sim.StrikerIndex].Velocity.Normalized;
            Assert.That(real.X, Is.EqualTo(p.StrikerDirection.X).Within(1e-6));
            Assert.That(real.Y, Is.EqualTo(p.StrikerDirection.Y).Within(1e-6));
        }

        [Test]
        public void Guide_AimedIntoPocket_ShowsThePocket()
        {
            var board = new BoardSpec();
            CarromSimulation sim = EmptyBoard();
            sim.PlaceStriker(0, 0);
            Vec2 aim = board.PocketCenter(1) - board.StrikerPosition(0, 0);

            AimPrediction p = AimGuide.PredictStriker(sim, aim);

            Assert.That(p.Kind, Is.EqualTo(AimHitKind.Pocket));
            Assert.That(p.Target, Is.EqualTo(1));
        }
    }
}
