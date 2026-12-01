using System.Collections.Generic;
using System.Linq;
using Karambol.Core.Net;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    /// <summary>
    /// The online layer end to end over the in-process network: encoding, the host's authority, replicas
    /// staying bit-identical, and bots taking over for players who leave.
    /// </summary>
    public class NetTests
    {
        private readonly BoardSpec board = new BoardSpec();
        private readonly PhysicsConfig physics = new PhysicsConfig();

        // ---- encoding ----

        [Test]
        public void Shot_RoundTripsBitExact()
        {
            var shot = new ShotInput(2, -0.123456789, 0.987654321, 0.4321);
            byte[] bytes = NetCodec.Encode(new ShotMessage { Turn = 17, Player = 1, Shot = shot });

            ShotMessage back = NetCodec.DecodeShot(bytes);

            Assert.That(back.Turn, Is.EqualTo(17));
            Assert.That(back.Player, Is.EqualTo(1));
            Assert.That(back.Shot, Is.EqualTo(shot));
        }

        [Test]
        public void MatchStart_RoundTripsTheSetup()
        {
            var setup = new MatchSetup
            {
                Mode = GameMode.Doubles,
                Length = MatchLength.Medium,
                FirstPlayer = 3,
                Players = new[] { PlayerSlot.Human("Ana", 1), PlayerSlot.Bot("Bo", AiDifficulty.Hard), PlayerSlot.Human("Cy", 2), PlayerSlot.Human("Dee", 3) },
            };

            MatchStartMessage back = NetCodec.DecodeMatchStart(NetCodec.Encode(new MatchStartMessage { Setup = setup, YourPeer = 2 }));

            Assert.That(back.YourPeer, Is.EqualTo(2));
            Assert.That(back.Setup.Mode, Is.EqualTo(GameMode.Doubles));
            Assert.That(back.Setup.Length, Is.EqualTo(MatchLength.Medium));
            Assert.That(back.Setup.FirstPlayer, Is.EqualTo(3));
            Assert.That(back.Setup.Players.Select(p => p.Name), Is.EqualTo(new[] { "Ana", "Bo", "Cy", "Dee" }));
            Assert.That(back.Setup.Players[1].IsBot, Is.True);
            Assert.That(back.Setup.Players[1].BotLevel, Is.EqualTo(AiDifficulty.Hard));
        }

        [Test]
        public void StateUpdate_RoundTripsWithTheSameHash()
        {
            var sim = new CarromSimulation(board, physics, StandardLayout.Create(board));
            var game = new CarromGame(null, 4);
            sim.BeginShot(new ShotInput(0, 0, 0, 1));
            sim.RunUntilSettled();
            game.ResolveStroke(sim, sim.Events);
            MatchSnapshot snapshot = MatchSnapshot.Capture(sim, game);
            ulong hash = NetCodec.Hash(snapshot);

            StateUpdateMessage back = NetCodec.DecodeStateUpdate(NetCodec.Encode(new StateUpdateMessage { Turn = 3, Kind = StateUpdateKind.Stroke, Hash = hash, Snapshot = snapshot }), board);

            Assert.That(back.Hash, Is.EqualTo(hash));
            Assert.That(NetCodec.Hash(back.Snapshot), Is.EqualTo(hash), "decoding must not change a single bit");
            var restoredSim = new CarromSimulation(board, physics);
            var restoredGame = new CarromGame(null, 4);
            back.Snapshot.ApplyTo(restoredSim, restoredGame);
            Assert.That(NetCodec.Hash(MatchSnapshot.Capture(restoredSim, restoredGame)), Is.EqualTo(hash));
        }

        // ---- whole matches over the loopback network ----

        private sealed class Rig
        {
            public LoopbackNetwork Network;
            public MatchHost Host;
            public List<HeadlessPeer> Peers = new List<HeadlessPeer>();
            public int Strokes;
        }

        /// <summary>A host and one headless peer per human slot; slots marked null are host bots.</summary>
        private Rig Build(GameMode mode, AiDifficulty?[] humans, int latency = 2, MatchLength length = MatchLength.Quick, int firstPlayer = 0)
        {
            var rig = new Rig { Network = new LoopbackNetwork { LatencyTicks = latency } };
            rig.Host = new MatchHost(rig.Network.CreateEndpoint(), board, physics) { BotBudgetMs = double.PositiveInfinity };
            var slots = new PlayerSlot[humans.Length];
            for (int p = 0; p < humans.Length; p++)
            {
                if (humans[p].HasValue)
                {
                    INetEndpoint end = rig.Network.CreateEndpoint();
                    slots[p] = PlayerSlot.Human($"P{p}", end.Id);
                    rig.Peers.Add(new HeadlessPeer(end, board, physics, humans[p].Value, 100 + p));
                }
                else
                {
                    slots[p] = PlayerSlot.Bot($"Bot{p}", AiDifficulty.Easy);
                }
            }

            rig.Host.StartMatch(new MatchSetup { Mode = mode, Length = length, FirstPlayer = firstPlayer, Players = slots }, 42);
            return rig;
        }

        /// <summary>Runs until the match ends (or the step limit), checking replicas against the host as it goes.</summary>
        private static void Run(Rig rig, int maxSteps = 200000, System.Action<int> everyStep = null)
        {
            for (int step = 0; step < maxSteps && !(rig.Host.Match.MatchOver && rig.Network.Pump() == 0); step++)
            {
                rig.Network.Pump();
                rig.Host.Tick(0.1);
                foreach (HeadlessPeer peer in rig.Peers) peer.Tick(double.PositiveInfinity);
                everyStep?.Invoke(step);
            }

            rig.Network.Flush();
        }

        private static void AssertReplicasMatchHost(Rig rig)
        {
            ulong hostHash = NetCodec.Hash(MatchSnapshot.Capture(rig.Host.Simulation, rig.Host.Match));
            foreach (HeadlessPeer peer in rig.Peers)
            {
                MatchReplica r = peer.Replica;
                Assert.That(r.Turn, Is.EqualTo(rig.Host.Turn), "replica is behind the host");
                Assert.That(NetCodec.Hash(MatchSnapshot.Capture(r.Simulation, r.Match)), Is.EqualTo(hostHash), "replica state differs from the host");
                Assert.That(r.Corrections, Is.Zero, "same code on the same machine should never need a correction");
            }
        }

        [Test]
        public void Singles_TwoRemotePlayers_PlayAQuickMatchInStep()
        {
            Rig rig = Build(GameMode.Singles, new AiDifficulty?[] { AiDifficulty.Easy, AiDifficulty.Normal });

            Run(rig);

            Assert.That(rig.Host.Match.MatchOver, Is.True, "match did not finish");
            Assert.That(rig.Host.Rejected, Is.Zero);
            AssertReplicasMatchHost(rig);
        }

        [Test]
        public void Doubles_FourPeers_StayInStepUntilTheEnd()
        {
            Rig rig = Build(GameMode.Doubles, new AiDifficulty?[] { AiDifficulty.Easy, AiDifficulty.Easy, AiDifficulty.Easy, AiDifficulty.Easy });

            Run(rig);

            Assert.That(rig.Host.Match.MatchOver, Is.True);
            Assert.That(rig.Host.Match.Mode, Is.EqualTo(GameMode.Doubles));
            AssertReplicasMatchHost(rig);
        }

        [Test]
        public void PointsFreeForAll_ThreePeersAndABot_FinishTheBoard()
        {
            Rig rig = Build(GameMode.FreeForAll, new AiDifficulty?[] { AiDifficulty.Normal, null, AiDifficulty.Normal, AiDifficulty.Normal });

            Run(rig);

            Assert.That(rig.Host.Match.MatchOver, Is.True);
            int total = Enumerable.Range(0, 4).Sum(p => rig.Host.Match.Score(p));
            Assert.That(total, Is.GreaterThan(0));
            AssertReplicasMatchHost(rig);
        }

        [Test]
        public void PointsRound_TwoPeers_PlayEveryBoardInStep()
        {
            Rig rig = Build(GameMode.FreeForAll, new AiDifficulty?[] { AiDifficulty.Normal, AiDifficulty.Normal }, length: MatchLength.Full, firstPlayer: 1);
            rig.Network.Flush();
            foreach (HeadlessPeer peer in rig.Peers)
            {
                Assert.That(peer.Replica.Match.CurrentPlayer, Is.EqualTo(1), "every peer knows who was drawn to break");
            }

            Assert.That(rig.Host.Simulation[1].Position, Is.Not.EqualTo(StandardLayout.Create(board)[1].Position), "the pack faces the breaker's seat");
            AssertReplicasMatchHost(rig);   // laid out the same everywhere

            Run(rig);

            var points = (FreestyleGame)rig.Host.Match;
            Assert.That(points.MatchOver, Is.True);
            Assert.That(points.BoardNumber, Is.EqualTo(2), "one board per player");
            Assert.That(points.BreakingPlayer, Is.EqualTo(0), "the break moved on");
            AssertReplicasMatchHost(rig);
        }

        [Test]
        public void PlayerWhoLeaves_IsReplacedByABotAndTheMatchFinishes()
        {
            Rig rig = Build(GameMode.Singles, new AiDifficulty?[] { AiDifficulty.Easy, AiDifficulty.Easy });
            int leaver = rig.Host.Players[1].Peer;

            Run(rig, everyStep: step =>
            {
                if (step == 400) rig.Network.Disconnect(leaver);
            });

            Assert.That(rig.Host.Players[1].IsBot, Is.True);
            Assert.That(rig.Host.Match.MatchOver, Is.True, "the bot should have played the leaver's turns");
            Assert.That(rig.Peers[0].Replica.Setup.Players[1].IsBot, Is.True, "the others are told");
            Assert.That(NetCodec.Hash(MatchSnapshot.Capture(rig.Peers[0].Replica.Simulation, rig.Peers[0].Replica.Match)),
                Is.EqualTo(NetCodec.Hash(MatchSnapshot.Capture(rig.Host.Simulation, rig.Host.Match))));
        }

        [Test]
        public void Host_RefusesShotsOutOfTurn()
        {
            var network = new LoopbackNetwork();
            var host = new MatchHost(network.CreateEndpoint(), board, physics);
            INetEndpoint a = network.CreateEndpoint();
            INetEndpoint b = network.CreateEndpoint();
            var ra = new MatchReplica(a, board, physics) { AutoPlayShots = true };
            var rb = new MatchReplica(b, board, physics) { AutoPlayShots = true };
            host.StartMatch(new MatchSetup { Mode = GameMode.Singles, Players = new[] { PlayerSlot.Human("A", a.Id), PlayerSlot.Human("B", b.Id) } });
            network.Flush();

            // B tries to shoot on A's turn, then with a stale turn number.
            b.Send(0, NetCodec.Encode(new ShotRequestMessage { Turn = 0, Shot = new ShotInput(2, 0, 0, 0.5) }));
            a.Send(0, NetCodec.Encode(new ShotRequestMessage { Turn = 5, Shot = new ShotInput(0, 0, 0, 0.5) }));
            network.Flush();
            host.Tick(0.1);
            network.Flush();

            Assert.That(host.Rejected, Is.EqualTo(2));
            Assert.That(host.Turn, Is.Zero);
            Assert.That(ra.PendingShot, Is.Null);

            ra.RequestShot(new ShotInput(0, 0, 0, 0.5));
            network.Flush();
            host.Tick(0.1);
            network.Flush();

            Assert.That(host.Turn, Is.EqualTo(1));
            Assert.That(rb.Turn, Is.EqualTo(1));
        }

        [Test]
        public void SlowPlayer_TimesOutAndEveryoneIsTold_TheBreakGetsLonger()
        {
            var network = new LoopbackNetwork();
            var host = new MatchHost(network.CreateEndpoint(), board, physics) { TurnTimeLimit = 5, BreakTimeLimit = 12 };
            INetEndpoint a = network.CreateEndpoint();
            INetEndpoint b = network.CreateEndpoint();
            var ra = new MatchReplica(a, board, physics) { AutoPlayShots = true };
            var rb = new MatchReplica(b, board, physics) { AutoPlayShots = true };
            host.StartMatch(new MatchSetup { Mode = GameMode.Singles, Players = new[] { PlayerSlot.Human("A", a.Id), PlayerSlot.Human("B", b.Id) } });

            void Run(double seconds)
            {
                for (int i = 0; i < (int)System.Math.Round(seconds * 10); i++)
                {
                    network.Pump();
                    host.Tick(0.1);
                }

                network.Flush();
            }

            Run(8);
            Assert.That(host.Match.CurrentPlayer, Is.EqualTo(0), "past a turn's limit, but the break has longer");
            Assert.That(host.CurrentTimeLimit, Is.EqualTo(12));

            Run(5);
            Assert.That(host.Match.CurrentPlayer, Is.EqualTo(1));
            Assert.That(ra.Match.CurrentPlayer, Is.EqualTo(1));
            Assert.That(rb.IsMyTurn, Is.True);
            Assert.That(rb.Match.IsBreak, Is.True, "the next player breaks instead");

            rb.RequestShot(new ShotInput(2, 0, 0, 0.5));
            network.Flush();
            Run(0.2);
            Assert.That(host.Turn, Is.EqualTo(2));
            Assert.That(host.Match.IsBreak, Is.False);
            Assert.That(ra.Match.IsBreak, Is.False);
            Assert.That(host.CurrentTimeLimit, Is.EqualTo(5));
        }
    }
}
