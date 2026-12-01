using System;
using System.Linq;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    public class BoardSetupTests
    {
        private const double Eps = 1e-9;

        [Test]
        public void StandardLayout_HasNineOfEachColourAndOneQueen()
        {
            Disc[] discs = StandardLayout.Create(new BoardSpec());

            Assert.That(discs.Length, Is.EqualTo(19));
            Assert.That(discs.Count(d => d.Kind == DiscKind.White), Is.EqualTo(9));
            Assert.That(discs.Count(d => d.Kind == DiscKind.Black), Is.EqualTo(9));
            Assert.That(discs.Count(d => d.Kind == DiscKind.Queen), Is.EqualTo(1));
            Assert.That(discs.Single(d => d.Kind == DiscKind.Queen).Position, Is.EqualTo(Vec2.Zero));
        }

        [Test]
        public void ForBreaker_EverySeatSeesExactlyThePackSeatZeroSees()
        {
            var board = new BoardSpec();
            Disc[] south = StandardLayout.ForBreaker(board, 0);
            Assert.That(south.Select(d => d.Position), Is.EqualTo(StandardLayout.Create(board).Select(d => d.Position)));

            for (int seat = 1; seat < BoardSpec.SeatCount; seat++)
            {
                Disc[] turned = StandardLayout.ForBreaker(board, seat);
                for (int i = 0; i < south.Length; i++)
                {
                    Assert.That(turned[i].Kind, Is.EqualTo(south[i].Kind));
                    // Exactly, not nearly: the break amplifies the smallest difference.
                    Assert.That(Vec2.Dot(turned[i].Position, BoardSpec.SeatForward(seat)), Is.EqualTo(Vec2.Dot(south[i].Position, BoardSpec.SeatForward(0))));
                    Assert.That(Vec2.Dot(turned[i].Position, BoardSpec.SeatRight(seat)), Is.EqualTo(Vec2.Dot(south[i].Position, BoardSpec.SeatRight(0))));
                }
            }
        }

        [Test]
        public void TheSameBreak_FromEverySeat_PlaysOutTheSame()
        {
            var board = new BoardSpec();
            (int[] pocketed, Vec2[] seen) Break(int seat)
            {
                var sim = new CarromSimulation(board, new PhysicsConfig(), StandardLayout.ForBreaker(board, seat));
                sim.BeginShot(new ShotInput(seat, 0.04, 0.03, 1));
                sim.RunUntilSettled();
                int[] pocketed = Enumerable.Range(0, sim.DiscCount).Where(i => !sim[i].IsOnBoard).ToArray();
                // Where each disc ended up, as the breaker sees it.
                Vec2[] seen = Enumerable.Range(0, sim.DiscCount)
                    .Select(i => new Vec2(Vec2.Dot(sim[i].Position, BoardSpec.SeatRight(seat)), Vec2.Dot(sim[i].Position, BoardSpec.SeatForward(seat))))
                    .ToArray();
                return (pocketed, seen);
            }

            var first = Break(0);
            Assert.That(first.seen.Count(p => p.Length > 0.1), Is.GreaterThan(3), "the break should spread the pack");
            for (int seat = 1; seat < BoardSpec.SeatCount; seat++)
            {
                var other = Break(seat);
                Assert.That(other.pocketed, Is.EqualTo(first.pocketed), $"seat {seat}");
                for (int i = 0; i < first.seen.Length; i++)
                {
                    Assert.That(Vec2.Distance(other.seen[i], first.seen[i]), Is.LessThan(Eps), $"seat {seat}, disc {i}");
                }
            }
        }

        [Test]
        public void StandardLayout_CoinsDoNotOverlapAndFitInsideOuterCircle()
        {
            var board = new BoardSpec();
            Disc[] discs = StandardLayout.Create(board, rotation: 0.3);

            for (int i = 0; i < discs.Length; i++)
            {
                Assert.That(discs[i].Position.Length + discs[i].Radius, Is.LessThanOrEqualTo(board.OuterCircleRadius),
                    $"disc {i} sticks out of the outer circle");

                for (int j = i + 1; j < discs.Length; j++)
                {
                    double gap = Vec2.Distance(discs[i].Position, discs[j].Position) - discs[i].Radius - discs[j].Radius;
                    Assert.That(gap, Is.GreaterThan(0), $"discs {i} and {j} overlap");
                }
            }
        }

        [Test]
        public void StandardLayout_InnerRingTouchesQueen()
        {
            var board = new BoardSpec();
            Disc[] discs = StandardLayout.Create(board);
            double pitch = board.CoinRadius * 2 + board.LayoutGap;

            int touching = discs.Count(d => d.Kind != DiscKind.Queen && Math.Abs(d.Position.Length - pitch) < Eps);
            Assert.That(touching, Is.EqualTo(6));
        }

        [TestCase(0, 0.0, 0.0, -0.2526)]
        [TestCase(2, 0.0, 0.0, 0.2526)]
        [TestCase(1, 0.1, 0.2526, 0.1)]
        [TestCase(3, 0.1, -0.2526, -0.1)]
        [TestCase(0, 1.0, 0.2191, -0.2526)]
        [TestCase(0, -1.0, -0.2191, -0.2526)]
        public void StrikerPosition_IsOnTheSeatsBaseLineAndClamped(int seat, double offset, double x, double y)
        {
            Vec2 p = new BoardSpec().StrikerPosition(seat, offset);

            Assert.That(p.X, Is.EqualTo(x).Within(Eps));
            Assert.That(p.Y, Is.EqualTo(y).Within(Eps));
        }

        [Test]
        public void PocketCenters_SitInTheCornersCounterClockwiseFromSouthWest()
        {
            var board = new BoardSpec();
            double d = board.HalfSize - board.PocketRadius;

            Assert.That(board.PocketCenter(0), Is.EqualTo(new Vec2(-d, -d)));
            Assert.That(board.PocketCenter(1), Is.EqualTo(new Vec2(d, -d)));
            Assert.That(board.PocketCenter(2), Is.EqualTo(new Vec2(d, d)));
            Assert.That(board.PocketCenter(3), Is.EqualTo(new Vec2(-d, d)));
        }

        [TestCase(0, 0.0, 0.0, 1.0)]
        [TestCase(1, 0.0, -1.0, 0.0)]
        [TestCase(2, 0.0, 0.0, -1.0)]
        [TestCase(0, Math.PI / 2, -1.0, 0.0)]
        public void ShotInput_TurnsSeatAimIntoWorldDirection(int seat, double angle, double dx, double dy)
        {
            var physics = new PhysicsConfig();
            Vec2 v = new ShotInput(seat, 0, angle, 1).StrikerVelocity(physics);

            Assert.That(v.Length, Is.EqualTo(physics.MaxStrikerSpeed).Within(Eps));
            Assert.That(v.X / v.Length, Is.EqualTo(dx).Within(Eps));
            Assert.That(v.Y / v.Length, Is.EqualTo(dy).Within(Eps));
        }

        [Test]
        public void ShotInput_ClampsPower()
        {
            var physics = new PhysicsConfig();

            Assert.That(new ShotInput(0, 0, 0, 2).StrikerVelocity(physics).Length, Is.EqualTo(physics.MaxStrikerSpeed).Within(Eps));
            Assert.That(new ShotInput(0, 0, 0, -1).StrikerVelocity(physics).Length, Is.EqualTo(0));
        }
    }
}
