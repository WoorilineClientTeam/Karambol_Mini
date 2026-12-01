using System.Collections.Generic;
using Karambol.Core.Net;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    /// <summary>
    /// Board powder: how it maps to friction, how far discs slide, and that every online peer plays with the
    /// host's friction rather than its own setting.
    /// </summary>
    public class PowderTests
    {
        private readonly BoardSpec board = new BoardSpec();

        // ---- the scale ----

        [Test]
        public void DefaultPowder_GivesTheDefaultFriction()
        {
            Assert.That(BoardPowder.ToDeceleration(BoardPowder.Default), Is.EqualTo(new PhysicsConfig().TableDeceleration).Within(1e-12));
            Assert.That(BoardPowder.SlideFactor(BoardPowder.Default), Is.EqualTo(1).Within(1e-12));
        }

        [Test]
        public void MorePowder_LowersFriction_FromHalfToTwiceTheSlide()
        {
            double previous = double.PositiveInfinity;
            for (int i = 0; i <= 10; i++)
            {
                double friction = BoardPowder.ToDeceleration(i / 10.0);
                Assert.That(friction, Is.LessThan(previous));
                previous = friction;
            }

            Assert.That(BoardPowder.ToDeceleration(0), Is.EqualTo(BoardPowder.LightDeceleration).Within(1e-12));
            Assert.That(BoardPowder.ToDeceleration(1), Is.EqualTo(BoardPowder.HeavyDeceleration).Within(1e-12));
            Assert.That(BoardPowder.SlideFactor(0), Is.EqualTo(0.5).Within(1e-12));
            Assert.That(BoardPowder.SlideFactor(1), Is.EqualTo(2).Within(1e-12));
        }

        [Test]
        public void OutOfRangePowder_IsClamped()
        {
            Assert.That(BoardPowder.ToDeceleration(-3), Is.EqualTo(BoardPowder.ToDeceleration(0)));
            Assert.That(BoardPowder.ToDeceleration(7), Is.EqualTo(BoardPowder.ToDeceleration(1)));
            Assert.That(BoardPowder.ToDeceleration(double.NaN), Is.EqualTo(BoardPowder.ToDeceleration(BoardPowder.Default)));
        }

        [Test]
        public void FrictionAndPowder_ConvertBothWays()
        {
            for (int i = 0; i <= 10; i++)
            {
                double powder = i / 10.0;
                Assert.That(BoardPowder.FromDeceleration(BoardPowder.ToDeceleration(powder)), Is.EqualTo(powder).Within(1e-12));
            }

            Assert.That(BoardPowder.FromDeceleration(5), Is.EqualTo(0), "rougher than bare");
            Assert.That(BoardPowder.FromDeceleration(0), Is.EqualTo(1), "frictionless");
            Assert.That(BoardPowder.WearPerShot(BoardPowder.WearFactor(0.02)), Is.EqualTo(0.02).Within(1e-12));
            Assert.That(BoardPowder.WearFactor(0), Is.EqualTo(1));
        }

        // ---- wear ----

        [Test]
        public void Wear_TakesAFixedAmountOfPowderPerShot_UntilTheBoardIsBare()
        {
            double fresh = BoardPowder.ToDeceleration(BoardPowder.Default);
            double factor = BoardPowder.WearFactor(0.01);

            Assert.That(BoardPowder.Worn(fresh, factor, 0), Is.EqualTo(fresh));
            Assert.That(BoardPowder.Worn(fresh, factor, 10), Is.EqualTo(BoardPowder.ToDeceleration(0.4)).Within(1e-9));
            Assert.That(BoardPowder.Worn(fresh, factor, 30), Is.EqualTo(BoardPowder.ToDeceleration(0.2)).Within(1e-9));
            Assert.That(BoardPowder.Worn(fresh, factor, 80), Is.EqualTo(BoardPowder.LightDeceleration), "never rougher than a bare board");
        }

        [Test]
        public void NoWear_OrABoardRougherThanBare_StaysAsItIs()
        {
            double fresh = BoardPowder.ToDeceleration(0.7);
            Assert.That(BoardPowder.Worn(fresh, 1, 40), Is.EqualTo(fresh));
            Assert.That(BoardPowder.Worn(2.0, BoardPowder.WearFactor(0.01), 40), Is.EqualTo(2.0));
        }

        [Test]
        public void LaterShotsOnABoard_SlideLess_AndTheFirstIsFresh()
        {
            var physics = new PhysicsConfig { PowderWearFactor = BoardPowder.WearFactor(0.01) };
            var sim = new CarromSimulation(board, physics);
            var shot = new ShotInput(0, 0, 0, 0.12);

            double first = PlayAndMeasure(sim, shot);
            Assert.That(sim.TableDeceleration, Is.EqualTo(physics.TableDeceleration), "the first shot plays on fresh powder");

            for (int i = 0; i < 19; i++) PlayAndMeasure(sim, shot);
            double next = sim.NextShotTableDeceleration;
            double twentyFirst = PlayAndMeasure(sim, shot);

            Assert.That(sim.ShotsOnBoard, Is.EqualTo(21));
            Assert.That(sim.TableDeceleration, Is.EqualTo(next), "planning sees the friction the shot gets");
            Assert.That(twentyFirst / first, Is.EqualTo(BoardPowder.SlideFactor(0.3) / BoardPowder.SlideFactor(0.5)).Within(0.01));
        }

        private static double PlayAndMeasure(CarromSimulation sim, ShotInput shot)
        {
            sim.BeginShot(shot);
            Vec2 start = sim[sim.StrikerIndex].Position;
            Assert.That(sim.RunUntilSettled(), Is.True);
            Assert.That(sim.Events, Is.Empty, "the striker should stop without touching anything");
            return (sim[sim.StrikerIndex].Position - start).Length;
        }

        [Test]
        public void Clone_KeepsTheWear()
        {
            var sim = new CarromSimulation(board, new PhysicsConfig { PowderWearFactor = BoardPowder.WearFactor(0.01) }) { ShotsOnBoard = 12 };
            CarromSimulation copy = sim.Clone();

            Assert.That(copy.ShotsOnBoard, Is.EqualTo(12));
            Assert.That(copy.NextShotTableDeceleration, Is.EqualTo(sim.NextShotTableDeceleration));
        }

        // ---- in the simulation ----

        [Test]
        public void SameShot_SlidesTwiceAsFarForEachHalfOfTheScale()
        {
            double light = SlideDistance(0);
            double normal = SlideDistance(BoardPowder.Default);
            double heavy = SlideDistance(1);

            Assert.That(normal / light, Is.EqualTo(2).Within(0.01));
            Assert.That(heavy / normal, Is.EqualTo(2).Within(0.01));
        }

        private double SlideDistance(double powder)
        {
            var physics = new PhysicsConfig { TableDeceleration = BoardPowder.ToDeceleration(powder) };
            Disc coin = Disc.Create(DiscKind.White, new Vec2(-0.3, 0), board);
            coin.Velocity = new Vec2(0.5, 0);
            var sim = new CarromSimulation(board, physics, new[] { coin });

            Assert.That(sim.RunUntilSettled(), Is.True);
            Assert.That(sim.Events, Is.Empty, "the coin should stop without touching anything");
            return sim[0].Position.X + 0.3;
        }

        // ---- online ----

        [Test]
        public void MatchStart_CarriesTheBoardFrictionAndWearBitExact()
        {
            double friction = BoardPowder.ToDeceleration(0.37);
            double wear = BoardPowder.WearFactor(0.013);
            var setup = new MatchSetup
            {
                Mode = GameMode.Singles,
                Players = new[] { PlayerSlot.Human("A", 1), PlayerSlot.Human("B", 2) },
                TableDeceleration = friction,
                PowderWearFactor = wear,
            };

            MatchStartMessage back = NetCodec.DecodeMatchStart(NetCodec.Encode(new MatchStartMessage { Setup = setup, YourPeer = 1 }));

            Assert.That(back.Setup.TableDeceleration, Is.EqualTo(friction));
            Assert.That(back.Setup.PowderWearFactor, Is.EqualTo(wear));
        }

        [Test]
        public void StateUpdate_CarriesTheShotsOnTheBoard()
        {
            var sim = new CarromSimulation(board, new PhysicsConfig(), StandardLayout.Create(board)) { ShotsOnBoard = 7 };
            var game = new CarromGame(null, 2);
            MatchSnapshot snapshot = MatchSnapshot.Capture(sim, game);

            StateUpdateMessage back = NetCodec.DecodeStateUpdate(NetCodec.Encode(new StateUpdateMessage { Snapshot = snapshot, Hash = NetCodec.Hash(snapshot) }), board);
            var restored = new CarromSimulation(board, new PhysicsConfig());
            back.Snapshot.ApplyTo(restored, new CarromGame(null, 2));

            Assert.That(restored.ShotsOnBoard, Is.EqualTo(7));
            sim.ShotsOnBoard = 8;
            Assert.That(NetCodec.Hash(MatchSnapshot.Capture(sim, game)), Is.Not.EqualTo(back.Hash), "the hash covers the wear");
        }

        [Test]
        public void NonsenseFrictionOrWearFromTheNetwork_FallsBackToTheDefault()
        {
            foreach (double bad in new[] { double.NaN, -1, 1e9, double.PositiveInfinity })
            {
                var setup = new MatchSetup { TableDeceleration = bad, PowderWearFactor = bad };
                PhysicsConfig physics = setup.CreatePhysics(new PhysicsConfig());
                Assert.That(physics.TableDeceleration, Is.EqualTo(new PhysicsConfig().TableDeceleration).Within(1e-12), $"{bad}");
                Assert.That(physics.PowderWearFactor, Is.EqualTo(1), $"{bad}");
            }
        }

        [Test]
        public void Replicas_PlayWithTheHostsFrictionAndWear_NotTheirOwnSettings()
        {
            var network = new LoopbackNetwork { LatencyTicks = 1 };
            var hostPhysics = new PhysicsConfig();
            var host = new MatchHost(network.CreateEndpoint(), board, hostPhysics) { BotBudgetMs = double.PositiveInfinity };
            var peers = new List<HeadlessPeer>();
            var slots = new PlayerSlot[2];
            for (int p = 0; p < 2; p++)
            {
                INetEndpoint end = network.CreateEndpoint();
                slots[p] = PlayerSlot.Human($"P{p}", end.Id);

                // Each peer's own powder setting differs from the host's.
                var own = new PhysicsConfig { TableDeceleration = BoardPowder.ToDeceleration(p == 0 ? 0 : 1) };
                peers.Add(new HeadlessPeer(end, board, own, AiDifficulty.Normal, 10 + p));
            }

            // The peers' own configs have no wear either; the host's match has strong wear so a miss would show.
            double friction = BoardPowder.ToDeceleration(0.8);
            double wear = BoardPowder.WearFactor(0.03);
            host.StartMatch(new MatchSetup { Mode = GameMode.Singles, Length = MatchLength.Quick, Players = slots, TableDeceleration = friction, PowderWearFactor = wear }, 7);

            for (int step = 0; step < 5000 && host.Turn < 6 && !host.Match.MatchOver; step++)
            {
                network.Pump();
                host.Tick(0.1);
                foreach (HeadlessPeer peer in peers) peer.Tick(double.PositiveInfinity);
            }

            network.Flush();

            Assert.That(host.Turn, Is.GreaterThanOrEqualTo(6), "the match should have moved on");
            Assert.That(host.Simulation.Physics.TableDeceleration, Is.EqualTo(friction));
            Assert.That(host.Simulation.ShotsOnBoard, Is.GreaterThan(1), "shots should have worn the board");
            Assert.That(hostPhysics.TableDeceleration, Is.EqualTo(new PhysicsConfig().TableDeceleration), "the host's own config is left alone");
            foreach (HeadlessPeer peer in peers)
            {
                Assert.That(peer.Replica.Simulation.Physics.TableDeceleration, Is.EqualTo(friction));
                Assert.That(peer.Replica.Simulation.Physics.PowderWearFactor, Is.EqualTo(wear));
                Assert.That(peer.Replica.Simulation.ShotsOnBoard, Is.EqualTo(host.Simulation.ShotsOnBoard));
                Assert.That(peer.Replica.Corrections, Is.EqualTo(0), "a peer on its own friction or wear would drift and need corrections");
            }
        }
    }
}
