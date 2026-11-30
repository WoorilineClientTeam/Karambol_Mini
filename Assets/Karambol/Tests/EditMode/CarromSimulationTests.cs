using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    public class CarromSimulationTests
    {
        private const double Eps = 1e-9;

        private static PhysicsConfig NoFriction() => new PhysicsConfig { TableDeceleration = 0, StopSpeed = 0 };

        private static Disc Coin(BoardSpec board, double x, double y, double vx = 0, double vy = 0, DiscKind kind = DiscKind.White)
        {
            Disc d = Disc.Create(kind, new Vec2(x, y), board);
            d.Velocity = new Vec2(vx, vy);
            return d;
        }

        private static Disc Striker(BoardSpec board, double x, double y, double vx, double vy)
        {
            Disc d = Disc.Create(DiscKind.Striker, new Vec2(x, y), board);
            d.Velocity = new Vec2(vx, vy);
            return d;
        }

        private static void StepFor(CarromSimulation sim, double seconds)
        {
            int steps = (int)Math.Ceiling(seconds / sim.Physics.TimeStep);
            for (int i = 0; i < steps; i++)
            {
                sim.Step();
            }
        }

        private static CarromSimulation BreakShot(double offset = 0, double angle = 0, double power = 1)
        {
            var board = new BoardSpec();
            var sim = new CarromSimulation(board, new PhysicsConfig(), StandardLayout.Create(board));
            sim.BeginShot(new ShotInput(0, offset, angle, power));
            return sim;
        }

        // ---- collisions ----

        [Test]
        public void HeadOnCoinHit_SplitsVelocityByRestitution()
        {
            var board = new BoardSpec();
            var physics = NoFriction();
            var sim = new CarromSimulation(board, physics, new[]
            {
                Coin(board, -0.1, 0, vx: 1),
                Coin(board, 0, 0),
            });

            StepFor(sim, 0.2);

            double e = physics.DiscRestitution;
            Assert.That(sim[0].Velocity.X, Is.EqualTo((1 - e) / 2).Within(Eps));
            Assert.That(sim[1].Velocity.X, Is.EqualTo((1 + e) / 2).Within(Eps));
            Assert.That(sim[0].Velocity.Y, Is.EqualTo(0).Within(Eps));
            Assert.That(sim[1].Velocity.Y, Is.EqualTo(0).Within(Eps));

            ShotEvent hit = sim.Events.Single();
            Assert.That(hit.Type, Is.EqualTo(ShotEventType.DiscHit));
            Assert.That(hit.ImpactSpeed, Is.EqualTo(1).Within(Eps));
            Assert.That(hit.Time, Is.EqualTo((0.1 - 2 * board.CoinRadius) / 1.0).Within(1e-9));
        }

        [Test]
        public void ObliqueStrikerHit_ConservesMomentumAndLosesEnergy()
        {
            var board = new BoardSpec();
            var sim = new CarromSimulation(board, NoFriction(), new[]
            {
                Striker(board, 0, -0.2, 0, 2),
                Coin(board, 0.012, 0),
            });

            Vec2 momentumBefore = TotalMomentum(sim);
            double energyBefore = sim.TotalKineticEnergy();

            StepFor(sim, 0.15);

            Assert.That(sim.Events.Count(e => e.Type == ShotEventType.DiscHit), Is.EqualTo(1));
            Vec2 momentumAfter = TotalMomentum(sim);
            Assert.That(momentumAfter.X, Is.EqualTo(momentumBefore.X).Within(1e-12));
            Assert.That(momentumAfter.Y, Is.EqualTo(momentumBefore.Y).Within(1e-12));
            Assert.That(sim.TotalKineticEnergy(), Is.LessThan(energyBefore));
            Assert.That(sim[1].Velocity.X, Is.GreaterThan(0), "a hit on the coin's left side should push it right");
        }

        [Test]
        public void CushionBounce_WithoutFriction_ReflectsWithRestitution()
        {
            var board = new BoardSpec();
            var physics = NoFriction();
            physics.CushionFriction = 0;
            var sim = new CarromSimulation(board, physics, new[] { Coin(board, 0.3, 0, vx: 1, vy: 0.5) });

            StepFor(sim, 0.1);

            Assert.That(sim[0].Velocity.X, Is.EqualTo(-physics.CushionRestitution).Within(Eps));
            Assert.That(sim[0].Velocity.Y, Is.EqualTo(0.5).Within(Eps));
            ShotEvent hit = sim.Events.Single();
            Assert.That(hit.Type, Is.EqualTo(ShotEventType.CushionHit));
            Assert.That(hit.Other, Is.EqualTo(1), "east cushion");
        }

        [Test]
        public void CushionBounce_WithFriction_LosesSidewaysSpeed()
        {
            var board = new BoardSpec();
            var physics = NoFriction();
            var sim = new CarromSimulation(board, physics, new[] { Coin(board, 0.3, 0, vx: 1, vy: 0.5) });

            StepFor(sim, 0.1);

            double e = physics.CushionRestitution;
            double expectedVy = 0.5 - physics.CushionFriction * (1 + e) * 1;
            Assert.That(sim[0].Velocity.X, Is.EqualTo(-e).Within(Eps));
            Assert.That(sim[0].Velocity.Y, Is.EqualTo(expectedVy).Within(Eps));
        }

        [Test]
        public void FastStriker_DoesNotTunnelThroughCoin()
        {
            var board = new BoardSpec();
            var sim = new CarromSimulation(board, NoFriction(), new[]
            {
                Striker(board, 0, -0.2, 0, 50),
                Coin(board, 0, 0),
            });

            // One step moves the striker about 0.21 m: from 0.2 m away it would end up past the coin's centre
            // if collisions were only checked at the end of the step.
            sim.Step();

            Assert.That(sim.Events.Any(e => e.Type == ShotEventType.DiscHit), Is.True);
            Assert.That(sim[1].Velocity.Y, Is.GreaterThan(0));
            Assert.That(sim[0].Position.Y, Is.LessThan(sim[1].Position.Y), "striker must stay behind the coin");
        }

        // ---- friction ----

        [Test]
        public void SlidingCoin_StopsAtConstantDecelerationDistance()
        {
            var board = new BoardSpec();
            var physics = new PhysicsConfig();
            var sim = new CarromSimulation(board, physics, new[] { Coin(board, -0.3, 0, vx: 0.8) });

            Assert.That(sim.RunUntilSettled(), Is.True);

            double expected = -0.3 + 0.8 * 0.8 / (2 * physics.TableDeceleration);
            Assert.That(sim[0].Position.X, Is.EqualTo(expected).Within(1e-3));
            Assert.That(sim.Time, Is.EqualTo(0.8 / physics.TableDeceleration).Within(2 * physics.TimeStep));
        }

        // ---- pockets ----

        [Test]
        public void CoinSlidingAlongCushion_DropsIntoCornerPocket()
        {
            var board = new BoardSpec();
            double alongCushion = -(board.HalfSize - board.CoinRadius);
            var sim = new CarromSimulation(board, new PhysicsConfig(), new[] { Coin(board, 0, alongCushion, vx: 1.5) });

            sim.RunUntilSettled();

            Assert.That(sim[0].State, Is.EqualTo(DiscState.Pocketed));
            Assert.That(sim[0].PocketIndex, Is.EqualTo(1), "south-east pocket");
            ShotEvent pocketed = sim.Events.Last();
            Assert.That(pocketed.Type, Is.EqualTo(ShotEventType.Pocketed));
            Assert.That(pocketed.Other, Is.EqualTo(1));
        }

        [Test]
        public void CoinAimedAtPocket_IsPocketed()
        {
            var board = new BoardSpec();
            Vec2 start = new Vec2(0.1, 0.1);
            Vec2 dir = (board.PocketCenter(2) - start).Normalized;
            var sim = new CarromSimulation(board, new PhysicsConfig(), new[] { Coin(board, start.X, start.Y, dir.X, dir.Y) });

            sim.RunUntilSettled();

            Assert.That(sim[0].State, Is.EqualTo(DiscState.Pocketed));
            Assert.That(sim[0].PocketIndex, Is.EqualTo(2));
            Assert.That(sim.Events.Count(e => e.Type == ShotEventType.CushionHit), Is.Zero);
        }

        [Test]
        public void TooSlowCoin_StopsShortOfPocket()
        {
            var board = new BoardSpec();
            Vec2 start = new Vec2(0.1, 0.1);
            Vec2 dir = (board.PocketCenter(2) - start).Normalized;
            var sim = new CarromSimulation(board, new PhysicsConfig(), new[] { Coin(board, start.X, start.Y, dir.X * 0.3, dir.Y * 0.3) });

            sim.RunUntilSettled();

            Assert.That(sim[0].State, Is.EqualTo(DiscState.OnBoard));
            Assert.That(sim.Events, Is.Empty);
        }

        // ---- full break shot ----

        [Test]
        public void BreakShot_SettlesWithEveryDiscInsideAndNoOverlap()
        {
            CarromSimulation sim = BreakShot();

            Assert.That(sim.RunUntilSettled(), Is.True, "break shot did not settle");
            Assert.That(sim.Events.Count(e => e.Type == ShotEventType.DiscHit), Is.GreaterThan(10));

            for (int i = 0; i < sim.DiscCount; i++)
            {
                Disc a = sim[i];
                if (!a.IsOnBoard)
                {
                    continue;
                }

                Assert.That(sim.Board.IsInsidePlayingArea(a.Position, a.Radius, 1e-9), Is.True, $"disc {i} left the board: {a}");
                for (int j = i + 1; j < sim.DiscCount; j++)
                {
                    Disc b = sim[j];
                    if (!b.IsOnBoard)
                    {
                        continue;
                    }

                    double gap = Vec2.Distance(a.Position, b.Position) - a.Radius - b.Radius;
                    Assert.That(gap, Is.GreaterThan(-1e-6), $"discs {i} and {j} overlap by {-gap}");
                }
            }
        }

        [Test]
        public void BreakShot_EnergyNeverIncreases()
        {
            CarromSimulation sim = BreakShot(offset: 0.03, angle: 0.02);
            double previous = sim.TotalKineticEnergy();

            while (!sim.IsSettled && sim.Time < sim.Physics.MaxShotDuration)
            {
                sim.Step();
                double energy = sim.TotalKineticEnergy();
                Assert.That(energy, Is.LessThanOrEqualTo(previous + 1e-12), $"energy went up at t={sim.Time}");
                previous = energy;
            }
        }

        [Test]
        public void SameShot_GivesBitIdenticalResult()
        {
            CarromSimulation a = BreakShot(offset: -0.05, angle: 0.11, power: 0.8);
            CarromSimulation b = BreakShot(offset: -0.05, angle: 0.11, power: 0.8);

            a.RunUntilSettled();
            b.RunUntilSettled();

            Assert.That(b.Time, Is.EqualTo(a.Time));
            Assert.That(b.Events.Count, Is.EqualTo(a.Events.Count));
            for (int i = 0; i < a.DiscCount; i++)
            {
                Assert.That(b[i].Position, Is.EqualTo(a[i].Position), $"disc {i}");
                Assert.That(b[i].State, Is.EqualTo(a[i].State), $"disc {i}");
            }
        }

        [Test]
        public void Clone_RunsIndependently()
        {
            CarromSimulation original = BreakShot();
            Vec2 before = original[0].Position;

            CarromSimulation copy = original.Clone();
            copy.RunUntilSettled();

            Assert.That(original[0].Position, Is.EqualTo(before));
            Assert.That(original.Time, Is.EqualTo(0));
            Assert.That(copy.Time, Is.GreaterThan(0));
        }

        [Test]
        public void BeginShot_ReplacesStrikerAndResetsShotLog()
        {
            CarromSimulation sim = BreakShot();
            sim.RunUntilSettled();
            int discCount = sim.DiscCount;

            sim.BeginShot(new ShotInput(2, 0.1, 0, 0.5));

            Assert.That(sim.DiscCount, Is.EqualTo(discCount), "striker should be reused, not added again");
            Assert.That(sim.Time, Is.EqualTo(0));
            Assert.That(sim.Events, Is.Empty);
            Disc striker = sim[sim.StrikerIndex];
            Assert.That(striker.IsOnBoard, Is.True);
            Assert.That(striker.Position.X, Is.EqualTo(-0.1).Within(Eps), "seat 2's right is -X");
            Assert.That(striker.Velocity.Y, Is.LessThan(0), "seat 2 shoots towards -Y");
        }

        private static Vec2 TotalMomentum(CarromSimulation sim)
        {
            Vec2 p = Vec2.Zero;
            for (int i = 0; i < sim.DiscCount; i++)
            {
                if (sim[i].IsOnBoard)
                {
                    p += sim[i].Velocity * sim[i].Mass;
                }
            }

            return p;
        }
    }
}
