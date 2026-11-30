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
        public void MatchStart_CarriesTheBoardFrictionBitExact()
        {
            double friction = BoardPowder.ToDeceleration(0.37);
            var setup = new MatchSetup
            {
                Mode = GameMode.Singles,
                Players = new[] { PlayerSlot.Human("A", 1), PlayerSlot.Human("B", 2) },
                TableDeceleration = friction,
            };

            MatchStartMessage back = NetCodec.DecodeMatchStart(NetCodec.Encode(new MatchStartMessage { Setup = setup, YourPeer = 1 }));

            Assert.That(back.Setup.TableDeceleration, Is.EqualTo(friction));
        }

        [Test]
        public void NonsenseFrictionFromTheNetwork_FallsBackToTheDefault()
        {
            foreach (double bad in new[] { double.NaN, -1, 1e9, double.PositiveInfinity })
            {
                var setup = new MatchSetup { TableDeceleration = bad };
                Assert.That(setup.CreatePhysics(new PhysicsConfig()).TableDeceleration, Is.EqualTo(new PhysicsConfig().TableDeceleration).Within(1e-12), $"{bad}");
            }
        }

        [Test]
        public void Replicas_PlayWithTheHostsFriction_NotTheirOwnSetting()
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

            double friction = BoardPowder.ToDeceleration(0.8);
            host.StartMatch(new MatchSetup { Mode = GameMode.Singles, QuickMatch = true, Players = slots, TableDeceleration = friction }, 7);

            for (int step = 0; step < 5000 && host.Turn < 6 && !host.Match.MatchOver; step++)
            {
                network.Pump();
                host.Tick(0.1);
                foreach (HeadlessPeer peer in peers) peer.Tick(double.PositiveInfinity);
            }

            network.Flush();

            Assert.That(host.Turn, Is.GreaterThanOrEqualTo(6), "the match should have moved on");
            Assert.That(host.Simulation.Physics.TableDeceleration, Is.EqualTo(friction));
            Assert.That(hostPhysics.TableDeceleration, Is.EqualTo(new PhysicsConfig().TableDeceleration), "the host's own config is left alone");
            foreach (HeadlessPeer peer in peers)
            {
                Assert.That(peer.Replica.Simulation.Physics.TableDeceleration, Is.EqualTo(friction));
                Assert.That(peer.Replica.Corrections, Is.EqualTo(0), "a peer on its own friction would drift and need corrections");
            }
        }
    }
}
