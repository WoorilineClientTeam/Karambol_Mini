using System.Collections.Generic;
using Karambol.Core.Net;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    /// <summary>A player who dropped out comes back (new peer id, same player id) and takes their seat from the bot.</summary>
    public class RejoinTests
    {
        private readonly BoardSpec board = new BoardSpec();
        private readonly PhysicsConfig physics = new PhysicsConfig();

        private static void Run(LoopbackNetwork net, MatchHost host, IList<HeadlessPeer> peers, System.Func<bool> stop, int maxSteps = 200000)
        {
            for (int step = 0; step < maxSteps && !stop(); step++)
            {
                net.Pump();
                host.Tick(0.1);
                foreach (HeadlessPeer peer in peers) peer.Tick(double.PositiveInfinity);
            }

            net.Flush();
        }

        [Test]
        public void PlayerWhoDropped_ComesBack_AndFinishesTheMatchInStep()
        {
            var net = new LoopbackNetwork { LatencyTicks = 1 };
            var host = new MatchHost(net.CreateEndpoint(), board, physics) { BotBudgetMs = double.PositiveInfinity };
            INetEndpoint a = net.CreateEndpoint(), b = net.CreateEndpoint();
            var alice = new HeadlessPeer(a, board, physics, AiDifficulty.Normal, 1);
            var bob = new HeadlessPeer(b, board, physics, AiDifficulty.Normal, 2);
            var players = new List<HeadlessPeer> { alice, bob };
            host.StartMatch(new MatchSetup { Mode = GameMode.Singles, Players = new[] { PlayerSlot.Human("Alice", a.Id, "alice"), PlayerSlot.Human("Bob", b.Id, "bob") } }, 3);

            // Bob's connection drops after a few strokes; the bot plays his seat for a while.
            Run(net, host, players, () => host.Turn >= 4);
            net.Disconnect(b.Id);
            players.Remove(bob);
            int dropped = host.Turn;
            Run(net, host, players, () => host.Turn >= dropped + 4 || host.Match.MatchOver);
            Assert.That(host.Players[1].IsBot, Is.True, "the bot took Bob's seat");

            // Bob is back on a new connection.
            INetEndpoint b2 = net.CreateEndpoint();
            var bobAgain = new HeadlessPeer(b2, board, physics, AiDifficulty.Normal, 3);
            Assert.That(host.Rejoin(b2.Id, "stranger"), Is.False, "no seat waits for an unknown player");
            Assert.That(host.Rejoin(b2.Id, "bob"), Is.True);
            Assert.That(host.Rejoin(b2.Id, "bob"), Is.False, "the seat is taken again");
            net.Flush();

            Assert.That(host.Players[1].IsBot, Is.False);
            Assert.That(host.Players[1].Peer, Is.EqualTo(b2.Id));
            Assert.That(bobAgain.Replica.Resumed, Is.True);
            Assert.That(bobAgain.Replica.Turn, Is.EqualTo(host.Turn));
            Assert.That(bobAgain.Replica.IsLocalPlayer(1), Is.True, "Bob plays his own seat again");
            Assert.That(alice.Replica.Setup.Players[1].Peer, Is.EqualTo(b2.Id), "Alice was told Bob is back");

            players.Add(bobAgain);
            Run(net, host, players, () => host.Match.MatchOver && net.Pump() == 0);

            Assert.That(host.Match.MatchOver, Is.True);
            Assert.That(host.Rejected, Is.Zero);
            ulong hostHash = NetCodec.Hash(MatchSnapshot.Capture(host.Simulation, host.Match));
            foreach (HeadlessPeer peer in players)
            {
                Assert.That(peer.Replica.Turn, Is.EqualTo(host.Turn));
                Assert.That(NetCodec.Hash(MatchSnapshot.Capture(peer.Replica.Simulation, peer.Replica.Match)), Is.EqualTo(hostHash));
                Assert.That(peer.Replica.Corrections, Is.Zero);
            }
        }

        [Test]
        public void PlayerBackBeforeTheOldConnectionTimedOut_KeepsTheSeat()
        {
            var net = new LoopbackNetwork { LatencyTicks = 1 };
            var host = new MatchHost(net.CreateEndpoint(), board, physics) { BotBudgetMs = double.PositiveInfinity };
            INetEndpoint a = net.CreateEndpoint(), b = net.CreateEndpoint();
            var alice = new HeadlessPeer(a, board, physics, AiDifficulty.Normal, 1);
            var bob = new HeadlessPeer(b, board, physics, AiDifficulty.Normal, 2);
            var players = new List<HeadlessPeer> { alice, bob };
            host.StartMatch(new MatchSetup { Mode = GameMode.Singles, Players = new[] { PlayerSlot.Human("Alice", a.Id, "alice"), PlayerSlot.Human("Bob", b.Id, "bob") } }, 5);
            Run(net, host, players, () => host.Turn >= 3);

            // Bob's new connection says hello while the host still holds the old one.
            players.Remove(bob);
            INetEndpoint b2 = net.CreateEndpoint();
            var bobAgain = new HeadlessPeer(b2, board, physics, AiDifficulty.Normal, 3);
            Assert.That(host.Rejoin(b2.Id, "bob"), Is.True);
            Assert.That(host.Rejoin(a.Id, "bob"), Is.False, "a connection that plays a seat cannot take another");

            // The old connection times out afterwards: the seat stays with the new one.
            net.Disconnect(b.Id);
            net.Flush();
            Assert.That(host.Players[1].Peer, Is.EqualTo(b2.Id));
            Assert.That(host.Players[1].IsBot, Is.False);

            players.Add(bobAgain);
            Run(net, host, players, () => host.Match.MatchOver && net.Pump() == 0);
            Assert.That(host.Match.MatchOver, Is.True);
            ulong hostHash = NetCodec.Hash(MatchSnapshot.Capture(host.Simulation, host.Match));
            foreach (HeadlessPeer peer in players)
            {
                Assert.That(NetCodec.Hash(MatchSnapshot.Capture(peer.Replica.Simulation, peer.Replica.Match)), Is.EqualTo(hostHash));
            }
        }

        [Test]
        public void PlayerBack_RoundTrips()
        {
            PlayerBackMessage back = NetCodec.DecodePlayerBack(NetCodec.Encode(new PlayerBackMessage { Player = 3, Peer = 7 }));

            Assert.That(back.Player, Is.EqualTo(3));
            Assert.That(back.Peer, Is.EqualTo(7));
        }
    }
}
