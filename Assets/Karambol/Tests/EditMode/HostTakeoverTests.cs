using System.Collections.Generic;
using System.Linq;
using Karambol.Core.Net;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    /// <summary>
    /// The host leaves mid-match and a player's device takes over from its replica's last state, on a new
    /// network where the others come back with new peer ids (found again by their player ids).
    /// </summary>
    public class HostTakeoverTests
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
        public void NewHost_GoesOnFromItsReplica_AndTheMatchFinishesInStep()
        {
            // The old table: a host and four players (doubles), each known by a lasting id.
            var oldNet = new LoopbackNetwork { LatencyTicks = 1 };
            var oldHost = new MatchHost(oldNet.CreateEndpoint(), board, physics) { BotBudgetMs = double.PositiveInfinity };
            var oldPeers = new List<HeadlessPeer>();
            var slots = new PlayerSlot[4];
            for (int p = 0; p < 4; p++)
            {
                INetEndpoint end = oldNet.CreateEndpoint();
                slots[p] = PlayerSlot.Human($"P{p}", end.Id, $"id-{p}");
                oldPeers.Add(new HeadlessPeer(end, board, physics, AiDifficulty.Easy, 10 + p));
            }

            oldHost.StartMatch(new MatchSetup { Mode = GameMode.Doubles, Players = slots }, 4);
            Run(oldNet, oldHost, oldPeers, () => oldHost.Turn >= 8);
            Assert.That(oldHost.Match.MatchOver, Is.False, "the match should still be on");

            // The host's device (which also played P0) is gone. P1's device takes over from its own replica.
            MatchReplica successor = oldPeers[1].Replica;
            (MatchSnapshot snapshot, int turn) = successor.TakeOver();
            int scoreBefore = successor.Match.Score(0) + successor.Match.Score(1);
            int boardBefore = successor.Match.BoardNumber;

            var newNet = new LoopbackNetwork { LatencyTicks = 1 };
            var newHost = new MatchHost(newNet.CreateEndpoint(), board, physics) { BotBudgetMs = double.PositiveInfinity };
            var newPeers = new List<HeadlessPeer>();
            var peerById = new Dictionary<string, int>();
            for (int p = 1; p < 4; p++)
            {
                INetEndpoint end = newNet.CreateEndpoint();
                peerById[$"id-{p}"] = end.Id;
                newPeers.Add(new HeadlessPeer(end, board, physics, AiDifficulty.Easy, 20 + p));
            }

            MatchSetup setup = successor.Setup.Copy();
            for (int p = 0; p < setup.PlayerCount; p++)
            {
                setup.Players[p].Peer = peerById.TryGetValue(setup.Players[p].Id, out int peer) ? peer : -1;
            }

            newHost.ResumeMatch(setup, snapshot, turn, 7);
            newNet.Flush();

            foreach (HeadlessPeer peer in newPeers)
            {
                Assert.That(peer.Replica.Resumed, Is.True);
                Assert.That(peer.Replica.Turn, Is.EqualTo(turn));
                Assert.That(peer.Replica.Match.BoardNumber, Is.EqualTo(boardBefore));
                Assert.That(peer.Replica.Match.Score(0) + peer.Replica.Match.Score(1), Is.EqualTo(scoreBefore));
            }

            Assert.That(newHost.Players[0].IsBot, Is.True, "the old host's seat is played by the computer");
            Assert.That(newHost.Players.Skip(1).All(s => !s.IsBot), Is.True);

            Run(newNet, newHost, newPeers, () => newHost.Match.MatchOver && newNet.Pump() == 0);

            Assert.That(newHost.Match.MatchOver, Is.True, "the match finished under the new host");
            Assert.That(newHost.Rejected, Is.Zero);
            ulong hostHash = NetCodec.Hash(MatchSnapshot.Capture(newHost.Simulation, newHost.Match));
            foreach (HeadlessPeer peer in newPeers)
            {
                Assert.That(peer.Replica.Turn, Is.EqualTo(newHost.Turn));
                Assert.That(NetCodec.Hash(MatchSnapshot.Capture(peer.Replica.Simulation, peer.Replica.Match)), Is.EqualTo(hostHash));
                Assert.That(peer.Replica.Corrections, Is.Zero);
            }
        }

        [Test]
        public void TakeOver_MidShot_FinishesTheShotFirst()
        {
            var net = new LoopbackNetwork();
            var host = new MatchHost(net.CreateEndpoint(), board, physics) { BotBudgetMs = double.PositiveInfinity };
            INetEndpoint a = net.CreateEndpoint(), b = net.CreateEndpoint();
            var replica = new MatchReplica(b, board, physics);
            var shooter = new HeadlessPeer(a, board, physics, AiDifficulty.Normal, 1);
            host.StartMatch(new MatchSetup { Mode = GameMode.Singles, Players = new[] { PlayerSlot.Human("A", a.Id, "a"), PlayerSlot.Human("B", b.Id, "b") } }, 2);

            // Run until B's replica has a shot announced but not yet played out.
            for (int i = 0; i < 10000 && replica.PendingShot == null; i++)
            {
                net.Pump();
                host.Tick(0.1);
                shooter.Tick(double.PositiveInfinity);
            }

            Assert.That(replica.PendingShot, Is.Not.Null);
            int turnBefore = replica.Turn;

            (MatchSnapshot snapshot, int turn) = replica.TakeOver();

            Assert.That(replica.PendingShot, Is.Null, "the shot was played out");
            Assert.That(snapshot.Discs.All(d => d.Velocity.X == 0 && d.Velocity.Y == 0), Is.True, "everything at rest");
            Assert.That(turn, Is.GreaterThan(turnBefore));
        }
    }
}
