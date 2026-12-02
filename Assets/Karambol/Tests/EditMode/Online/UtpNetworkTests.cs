using System.Collections.Generic;
using System.Linq;
using Karambol.Core;
using Karambol.Core.Net;
using Karambol.Game.Online;
using NUnit.Framework;
using Unity.Networking.Transport;

namespace Karambol.Game.Tests
{
    /// <summary>
    /// Whole matches over Unity Transport on this machine (straight to 127.0.0.1, no Relay): the same host,
    /// replicas and protocol as the game, with real sockets, fragmentation and the reliable pipeline.
    /// </summary>
    public class UtpNetworkTests
    {
        private readonly BoardSpec board = new BoardSpec();
        private readonly PhysicsConfig physics = new PhysicsConfig();
        private readonly List<UtpNetwork> networks = new List<UtpNetwork>();

        [TearDown]
        public void TearDown()
        {
            foreach (UtpNetwork n in networks) n.Dispose();
            networks.Clear();
        }

        private UtpNetwork Host()
        {
            UtpNetwork host = UtpNetwork.StartDirectHost(NetworkEndpoint.LoopbackIpv4.WithPort(0));
            networks.Add(host);
            Assert.That(host.Error, Is.Null);
            return host;
        }

        /// <summary>Connects a client to <paramref name="host"/>; returns it and the peer id the host gave it.</summary>
        private (UtpNetwork client, int peer) Join(UtpNetwork host)
        {
            UtpNetwork client = UtpNetwork.StartDirectClient(NetworkEndpoint.LoopbackIpv4.WithPort(host.ListenEndpoint.Port));
            networks.Add(client);
            int peer = -1;
            host.PeerConnected += p => peer = p;
            for (int i = 0; i < 2000 && (peer < 0 || !client.IsConnected); i++)
            {
                PumpAll();
                System.Threading.Thread.Sleep(1);
            }

            Assert.That(client.IsConnected, Is.True, "the client never connected");
            Assert.That(peer, Is.GreaterThanOrEqualTo(UtpNetwork.LocalPeer + 1));
            return (client, peer);
        }

        private void PumpAll()
        {
            foreach (UtpNetwork n in networks) n.Pump();
        }

        private void Run(MatchHost host, IEnumerable<HeadlessPeer> peers, int maxSteps = 100000, System.Action<int> everyStep = null)
        {
            for (int step = 0; step < maxSteps && !host.Match.MatchOver; step++)
            {
                PumpAll();
                host.Tick(0.1);
                foreach (HeadlessPeer peer in peers) peer.Tick(double.PositiveInfinity);
                everyStep?.Invoke(step);
            }

            // Let the last state reach everyone.
            for (int i = 0; i < 50; i++)
            {
                PumpAll();
                System.Threading.Thread.Sleep(1);
            }
        }

        private static void AssertInStep(MatchHost host, IEnumerable<HeadlessPeer> peers)
        {
            ulong hostHash = NetCodec.Hash(MatchSnapshot.Capture(host.Simulation, host.Match));
            foreach (HeadlessPeer peer in peers)
            {
                Assert.That(peer.Replica.Turn, Is.EqualTo(host.Turn), "a replica is behind the host");
                Assert.That(NetCodec.Hash(MatchSnapshot.Capture(peer.Replica.Simulation, peer.Replica.Match)), Is.EqualTo(hostHash));
                Assert.That(peer.Replica.Corrections, Is.Zero);
            }
        }

        [Test]
        public void Singles_HostDeviceAndOneClient_PlayAQuickMatchInStep()
        {
            UtpNetwork hostNet = Host();
            (UtpNetwork clientNet, int clientPeer) = Join(hostNet);
            var host = new MatchHost(hostNet.Host, board, physics) { BotBudgetMs = double.PositiveInfinity };
            var peers = new List<HeadlessPeer>
            {
                new HeadlessPeer(hostNet.Local, board, physics, AiDifficulty.Normal, 1),   // the host's own player, in memory
                new HeadlessPeer(clientNet.Local, board, physics, AiDifficulty.Normal, 2),
            };

            host.StartMatch(new MatchSetup
            {
                Mode = GameMode.Singles,
                Players = new[] { PlayerSlot.Human("Host", UtpNetwork.LocalPeer), PlayerSlot.Human("Guest", clientPeer) },
            }, 9);
            Run(host, peers);

            Assert.That(host.Match.MatchOver, Is.True, "match did not finish");
            Assert.That(host.Rejected, Is.Zero);
            Assert.That(peers.Select(p => p.Replica.LocalPeer), Is.EqualTo(new[] { UtpNetwork.LocalPeer, clientPeer }));
            AssertInStep(host, peers);
        }

        [Test]
        public void Doubles_HostAndThreeClients_StayInStep()
        {
            UtpNetwork hostNet = Host();
            var peers = new List<HeadlessPeer> { new HeadlessPeer(hostNet.Local, board, physics, AiDifficulty.Easy, 1) };
            var slots = new List<PlayerSlot> { PlayerSlot.Human("P0", UtpNetwork.LocalPeer) };
            for (int k = 1; k < 4; k++)
            {
                (UtpNetwork clientNet, int peer) = Join(hostNet);
                peers.Add(new HeadlessPeer(clientNet.Local, board, physics, AiDifficulty.Easy, 1 + k));
                slots.Add(PlayerSlot.Human($"P{k}", peer));
            }

            var host = new MatchHost(hostNet.Host, board, physics) { BotBudgetMs = double.PositiveInfinity };
            host.StartMatch(new MatchSetup { Mode = GameMode.Doubles, Players = slots.ToArray() }, 5);
            Run(host, peers);

            Assert.That(host.Match.MatchOver, Is.True);
            AssertInStep(host, peers);
        }

        [Test]
        public void ClientWhoLeaves_IsPlayedByABot_AndTheHostIsTold()
        {
            UtpNetwork hostNet = Host();
            (UtpNetwork clientNet, int clientPeer) = Join(hostNet);
            var left = new List<int>();
            hostNet.Host.PeerLeft += left.Add;
            var host = new MatchHost(hostNet.Host, board, physics) { BotBudgetMs = double.PositiveInfinity };
            var hostPlayer = new HeadlessPeer(hostNet.Local, board, physics, AiDifficulty.Normal, 1);
            var guest = new HeadlessPeer(clientNet.Local, board, physics, AiDifficulty.Normal, 2);
            host.StartMatch(new MatchSetup
            {
                Mode = GameMode.Singles,
                Players = new[] { PlayerSlot.Human("Host", UtpNetwork.LocalPeer), PlayerSlot.Human("Guest", clientPeer) },
            }, 3);

            var peers = new List<HeadlessPeer> { hostPlayer, guest };
            Run(host, peers, everyStep: step =>
            {
                if (step == 300 && peers.Contains(guest))
                {
                    clientNet.Dispose();
                    peers.Remove(guest);
                }
            });

            Assert.That(left, Is.EqualTo(new[] { clientPeer }));
            Assert.That(host.Players[1].IsBot, Is.True, "a bot took the seat");
            Assert.That(host.Match.MatchOver, Is.True, "the match still finished");
            AssertInStep(host, new[] { hostPlayer });
        }

        [Test]
        public void ClientLearnsWhenTheHostIsGone()
        {
            UtpNetwork hostNet = Host();
            (UtpNetwork clientNet, _) = Join(hostNet);
            bool lost = false;
            clientNet.HostLost += () => lost = true;

            hostNet.Dispose();
            for (int i = 0; i < 2000 && !lost; i++)
            {
                clientNet.Pump();
                System.Threading.Thread.Sleep(1);
            }

            Assert.That(lost, Is.True);
            Assert.That(clientNet.IsConnected, Is.False);
        }
    }
}
