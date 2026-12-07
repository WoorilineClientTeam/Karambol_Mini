using System;
using System.Collections.Generic;
using System.Linq;
using Karambol.Core;
using Karambol.Core.Net;
using Karambol.Game.Online;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Runs an online match on this device as one peer: the board shows this peer's replica, shots are sent
    /// to the host and played when the host announces them, and the host's state keeps everyone in step.
    /// <para>
    /// Real matches come from <see cref="Lobby"/> (Unity Multiplayer Services and Relay): the session's host
    /// runs the <see cref="MatchHost"/> on its device next to its own replica, the others connect to it.
    /// <see cref="StartLoopbackMatch"/> runs the whole network inside the game instead (a test without the
    /// internet): a host, this player, and simulated remote players talking through <see cref="LoopbackNetwork"/>.
    /// Either way only the <see cref="INetEndpoint"/>s differ; this class and the protocol are the same.
    /// </para>
    /// </summary>
    public sealed class OnlineMatchController : MonoBehaviour, IMatchView
    {
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private BoardCameraRig cameraRig;
        [SerializeField] private StrikerController striker;
        [SerializeField] private AimGuideView aimGuide;

        [Tooltip("Simulated network delay, in frames, for the in-game test network.")]
        [SerializeField] private int loopbackLatencyFrames = 3;

        [Tooltip("Thinking time per frame for simulated remote players and host bots (ms).")]
        [SerializeField] private float aiBudgetMs = 4f;

        [SerializeField] private float turnTimeLimit = 30f;

        [Tooltip("Seconds for the break: longer than a turn, so nobody is rushed, but a player who stopped playing cannot hold the table up.")]
        [SerializeField] private float breakTimeLimit = 90f;

        private readonly List<HeadlessPeer> remotes = new List<HeadlessPeer>();
        private readonly OnlineLobby lobby = new OnlineLobby();
        private UtpNetwork net;
        private LoopbackNetwork network;
        private MatchHost host;
        private MatchReplica replica;
        // Not serialized, like the runner's replay discs: a script reload in the editor would bring null back as an empty setup.
        [NonSerialized] private MatchSetup setup;
        private readonly Loc.LiveText message = new Loc.LiveText();
        private float turnTimeLeft;
        private int lastTurnPlayer = -1;
        private int lastCorrections;
        private AiDifficulty[] remoteLevels;
        private AimMessage remoteAim;
        private Takeover takeover;

        /// <summary>Who hosted the match before the connection to the table was made again ("" if nobody).</summary>
        private string previousHostId = "";

        /// <summary>Longest wait for the other players to come back to a table this device took over.</summary>
        private const float TakeoverWait = 12f;

        /// <summary>A match this device is taking over, waiting for the players to reconnect.</summary>
        private sealed class Takeover
        {
            public UtpNetwork Network;
            public MatchSetup Setup;
            public int MyOldPeer;
            public MatchSnapshot Snapshot;
            public int Turn;
            public HashSet<string> Expected;
            public float Deadline;
        }

        public event Action TurnStarted;
        public event Action<StrokeOutcome> StrokeResolved;
        public event Action<StrokeOutcome> BoardEnded;

        /// <summary>The host's setup arrived: the match is on (show the board).</summary>
        public event Action MatchBegan;

        /// <summary>Lost the host during a match (it left or its connection dropped).</summary>
        public event Action ConnectionLost;

        /// <summary>The match went on under a new host (its name).</summary>
        public event Action<string> TableMoved;

        /// <summary>Finding, joining and starting real online matches.</summary>
        public OnlineLobby Lobby => lobby;

        /// <summary>True for a real online match (not the in-game test network).</summary>
        public bool IsNetworked => net != null;

        /// <summary>A player at this table sent a quick message: the player and which message (this peer's own too).</summary>
        public event System.Action<int, int> Emoted;

        /// <summary>A match is on, so quick messages can be sent.</summary>
        public bool CanEmote => replica != null && replica.Started;

        public void SendEmote(int emote) => replica?.SendEmote(emote);

        public bool IsActive => replica != null && replica.Started;
        public IMatch Match => replica?.Match;
        public CarromSimulation Simulation => runner.Simulation;
        public bool AiThinking => false;
        public float TurnTimeLeft => turnTimeLeft;
        public float TurnTimeLimit => Match != null && Match.IsBreak ? breakTimeLimit : turnTimeLimit;
        public string LastMessage => message.Value;
        public bool AutoContinueBoards => true;
        public int Corrections => replica?.Corrections ?? 0;
        public LoopbackNetwork Network => network;
        public MatchHost Host => host;

        public string MatchLabel => Match == null ? "" : Match is CarromGame classic
            ? Loc.T("label.online.prefix", setup.Length == MatchLength.Quick
                ? Loc.T(classic.Mode == GameMode.Doubles ? "label.doublesquick" : "label.quick")
                : MatchText.Progress(classic))
            : Match is FreestyleGame points ? Loc.T("label.online.prefix", MatchText.PointsProgress(points)) : Loc.T("label.online");

        public string NameOf(int player) => setup != null && player >= 0 && player < setup.PlayerCount ? setup.Players[player].Name : Loc.T("name.player.n", player + 1);

        public string SideName(int side) => Match != null && Match.Mode == GameMode.Doubles ? Loc.T("name.pair", NameOf(side), NameOf(side + 2)) : NameOf(side);

        public bool IsLocalHuman(int player) => replica != null && replica.IsLocalPlayer(player);

        public bool IsYou(int player) => IsLocalHuman(player);

        public bool IsComputer(int player) => setup != null && setup.Players[player].IsBot;

        /// <summary>
        /// Starts a match over the in-game test network: the local player is player 0; the other seats are
        /// simulated remote players, each at its entry of <paramref name="levels"/> (one per player; the first is
        /// ignored, missing ones play Normal).
        /// </summary>
        public void StartLoopbackMatch(GameMode mode, int playerCount, MatchLength length, AiDifficulty[] levels)
        {
            Stop();
            enabled = true;
            remoteLevels = levels ?? new AiDifficulty[0];
            lastCorrections = 0;

            network = new LoopbackNetwork { LatencyTicks = loopbackLatencyFrames };
            INetEndpoint hostEnd = network.CreateEndpoint();
            INetEndpoint localEnd = network.CreateEndpoint();
            host = new MatchHost(hostEnd, runner.Board, runner.Physics) { TurnTimeLimit = turnTimeLimit, BreakTimeLimit = breakTimeLimit, BotBudgetMs = aiBudgetMs };

            var players = new PlayerSlot[playerCount];
            // Names for the test network's simulated players (a real lobby sends each player's own name).
            players[0] = PlayerSlot.Human(Loc.T("name.you"), localEnd.Id);
            for (int p = 1; p < playerCount; p++)
            {
                INetEndpoint end = network.CreateEndpoint();
                string name = mode == GameMode.Doubles && p == 2 ? Loc.T("name.partner") : Loc.T("name.rival.n", mode == GameMode.Doubles ? (p == 1 ? 1 : 2) : p);
                players[p] = PlayerSlot.Human(name, end.Id);
                AiDifficulty level = p < remoteLevels.Length ? remoteLevels[p] : AiDifficulty.Normal;
                remotes.Add(new HeadlessPeer(end, runner.Board, runner.Physics, level, 1000 + p));
            }

            AttachReplica(localEnd);

            // The host's board powder and wear (already applied to the runner's physics) hold for the whole match.
            setup = new MatchSetup
            {
                Mode = mode,
                Length = length,
                FirstPlayer = mode == GameMode.FreeForAll ? UnityEngine.Random.Range(0, playerCount) : 0,
                Players = players,
                TableDeceleration = runner.Physics.TableDeceleration,
                PowderWearFactor = runner.Physics.PowderWearFactor,
            };
            host.StartMatch(setup, UnityEngine.Random.Range(1, int.MaxValue));
            message.Set(() => Loc.T("status.connecting"));
        }

        /// <summary>Host of a real match: plays <paramref name="matchSetup"/> on the lobby's network.</summary>
        public void StartHosted(UtpNetwork network, MatchSetup matchSetup)
        {
            ResetMatch();
            enabled = true;
            net = network;
            host = new MatchHost(network.Host, runner.Board, runner.Physics) { TurnTimeLimit = turnTimeLimit, BreakTimeLimit = breakTimeLimit, BotBudgetMs = aiBudgetMs };
            AttachReplica(network.Local);

            // The host's board powder and wear hold for everyone.
            matchSetup.TableDeceleration = runner.Physics.TableDeceleration;
            matchSetup.PowderWearFactor = runner.Physics.PowderWearFactor;
            setup = matchSetup;
            host.StartMatch(matchSetup, UnityEngine.Random.Range(1, int.MaxValue));
            message.Set(() => Loc.T("status.connecting"));
        }

        /// <summary>A player joining a real match: waits for the host's setup.</summary>
        public void JoinHosted(UtpNetwork network)
        {
            bool moving = replica != null && replica.Started;
            previousHostId = moving ? HostId() : "";
            ResetMatch();
            enabled = true;
            net = network;
            AttachReplica(network.Local);
            if (!moving) message.Set(() => Loc.T("status.connecting"));
        }

        /// <summary>Mid-match, the connection to the host dropped: hold the board while it comes back.</summary>
        private void OnHostGone()
        {
            if (net == null) return;
            striker.enabled = false;
            remoteAim = null;
            if (aimGuide != null) aimGuide.Hide();
            message.Set(() => Loc.T("online.reconnecting"));
        }

        /// <summary>Host: a player who dropped out is back; their seat is theirs again (or they are turned away).</summary>
        private void OnPlayerReturning(int peer, string playerId)
        {
            if (takeover != null || host == null || net == null)
            {
                return;   // a table being taken over finds its players itself
            }

            if (!host.Rejoin(peer, playerId))
            {
                net.Disconnect(peer);
            }
        }

        /// <summary>The app went to the background or came back (a long absence counts as a dropped connection).</summary>
        private void OnApplicationPause(bool paused) => lobby.AppPaused(paused);

        /// <summary>
        /// Mid-match, this device became the host. It goes on from its own replica's last state; the players
        /// still at the table are waited for (found again by their player ids), the rest are played by the computer.
        /// </summary>
        private void OnTookOver(UtpNetwork network)
        {
            if (replica == null || !replica.Started)
            {
                return;
            }

            (MatchSnapshot snapshot, int turn) = replica.TakeOver();
            MatchSetup old = replica.Setup.Copy();
            var expected = new HashSet<string>();
            foreach (PlayerSlot slot in old.Players)
            {
                // Not a bot, not this device, not the host that left (its own seat had the local peer id).
                bool other = !slot.IsBot && slot.Peer != replica.LocalPeer && slot.Peer != UtpNetwork.LocalPeer;
                if (other && !string.IsNullOrEmpty(slot.Id)) expected.Add(slot.Id);
            }

            takeover = new Takeover
            {
                Network = network,
                Setup = old,
                MyOldPeer = replica.LocalPeer,
                Snapshot = snapshot,
                Turn = turn,
                Expected = expected,
                Deadline = Time.realtimeSinceStartup + TakeoverWait,
            };
            striker.enabled = false;
            message.Set(() => Loc.T("online.migrating"));
        }

        /// <summary>Every player is back (or the wait is over): go on as the host.</summary>
        private void ResumeTakeover()
        {
            Takeover t = takeover;
            takeover = null;
            var peerById = new Dictionary<string, int>();
            foreach (KeyValuePair<int, string> connected in lobby.ConnectedIds)
            {
                if (!string.IsNullOrEmpty(connected.Value)) peerById[connected.Value] = connected.Key;
            }

            // The host that left had the local peer id on its own device.
            string oldHost = t.Setup.Players.FirstOrDefault(s => s.Peer == UtpNetwork.LocalPeer).Id ?? "";
            MatchSetup resumed = t.Setup;
            for (int p = 0; p < resumed.PlayerCount; p++)
            {
                PlayerSlot slot = resumed.Players[p];
                if (slot.Peer == t.MyOldPeer && !slot.IsBot) slot.Peer = UtpNetwork.LocalPeer;
                else if (!slot.IsBot && !string.IsNullOrEmpty(slot.Id) && peerById.TryGetValue(slot.Id, out int peer)) slot.Peer = peer;
                else slot.Peer = -1;
                resumed.Players[p] = slot;
            }

            ResetMatch();
            previousHostId = oldHost;
            enabled = true;
            net = t.Network;
            host = new MatchHost(t.Network.Host, runner.Board, runner.Physics) { TurnTimeLimit = turnTimeLimit, BreakTimeLimit = breakTimeLimit, BotBudgetMs = aiBudgetMs };
            AttachReplica(t.Network.Local);
            setup = resumed;
            host.ResumeMatch(resumed, t.Snapshot, t.Turn, UnityEngine.Random.Range(1, int.MaxValue));
        }

        private void OnMigrationFailed()
        {
            takeover = null;
            message.Set(() => Loc.T("online.lost"));
            ConnectionLost?.Invoke();
        }

        /// <summary>The name of whoever hosts the table now (the seat on the host's own device).</summary>
        private string HostName() => HostSeat()?.Name ?? "";

        /// <summary>The player id of whoever hosts the table now.</summary>
        private string HostId() => HostSeat()?.Id ?? "";

        private PlayerSlot? HostSeat()
        {
            if (setup == null) return null;
            for (int p = 0; p < setup.PlayerCount; p++)
            {
                if (setup.Players[p].Peer == UtpNetwork.LocalPeer) return setup.Players[p];
            }

            return null;
        }

        private void AttachReplica(INetEndpoint localEnd)
        {
            replica = new MatchReplica(localEnd, runner.Board, runner.Physics);
            replica.MatchStarted += OnMatchStarted;
            replica.ShotReceived += OnShotReceived;
            replica.StateApplied += OnStateApplied;
            replica.AimReceived += aim => remoteAim = aim;
            replica.EmoteReceived += m => Emoted?.Invoke(m.Player, m.Emote);
            replica.PlayerLeft += player => message.Set(() => Loc.T("msg.left", NameOf(player)));
            replica.PlayerReturned += player =>
            {
                // The player who came back already sees "back in the match".
                if (replica != null && !replica.IsLocalPlayer(player)) message.Set(() => Loc.T("online.back", NameOf(player)));
            };
            runner.ShotSettled += OnShotSettled;
            striker.AimChanged += OnLocalAim;
        }

        /// <summary>Starts the same match again (test network only; a real table goes back to the lobby).</summary>
        public void Restart()
        {
            if (setup == null || net != null) return;
            StartLoopbackMatch(setup.Mode, setup.PlayerCount, setup.Length, remoteLevels);
        }

        public void ContinueToNextBoard()
        {
            // The host lays out the next board by itself.
        }

        /// <summary>Leaves the match (and the online session) and tears the network down.</summary>
        public void Stop()
        {
            ResetMatch();
            takeover = null;
            if (lobby.InSession || lobby.State != OnlineLobby.Phase.Idle)
            {
                lobby.Leave();
            }
        }

        /// <summary>Drops the current match, keeping the online session (the lobby starts the next one).</summary>
        private void ResetMatch()
        {
            if (replica != null)
            {
                runner.ShotSettled -= OnShotSettled;
                striker.AimChanged -= OnLocalAim;
            }

            striker.ShotOverride = null;
            striker.enabled = false;
            remotes.Clear();
            network = null;
            net = null;
            host = null;
            replica = null;
            setup = null;
            remoteAim = null;
            lastTurnPlayer = -1;
            if (aimGuide != null) aimGuide.Hide();
        }

        /// <summary>Test helper: cut a simulated remote player's connection (the host's bot takes over).</summary>
        public void DisconnectPlayer(int player)
        {
            if (network != null && setup != null && setup.Players[player].Peer > 0)
            {
                network.Disconnect(setup.Players[player].Peer);
            }
        }

        private void Update()
        {
            // The lobby moves its network along, in the lobby and during a real match.
            lobby.Tick();
            if (takeover != null)
            {
                bool allBack = takeover.Expected.IsSubsetOf(lobby.ConnectedIds.Values);
                if (allBack || Time.realtimeSinceStartup > takeover.Deadline) ResumeTakeover();
                return;
            }

            if (network == null && net == null)
            {
                return;
            }

            network?.Pump();
            host?.Tick(Time.deltaTime);
            foreach (HeadlessPeer peer in remotes)
            {
                peer.Tick(aiBudgetMs);
            }

            if (!IsActive)
            {
                return;
            }

            if (net != null && lobby.Reconnecting)
            {
                // No table to play at until the connection is back: hold the board (and the clock).
                if (striker.enabled) striker.enabled = false;
                return;
            }

            bool myTurn = replica.IsMyTurn && !runner.IsShotRunning;
            if (myTurn != striker.enabled)
            {
                striker.enabled = myTurn;
            }

            if (!replica.Match.BoardOver && !runner.IsShotRunning && replica.PendingShot == null)
            {
                turnTimeLeft = Mathf.Max(0, turnTimeLeft - Time.deltaTime);
            }

            ShowRemoteAim();
        }

        private void Awake()
        {
            lobby.HostStarting += StartHosted;
            lobby.JoinedHost += JoinHosted;
            lobby.HostGone += OnHostGone;
            lobby.TookOver += OnTookOver;
            lobby.MigrationFailed += OnMigrationFailed;
            lobby.PlayerReturning += OnPlayerReturning;
        }

        private void OnDestroy()
        {
            lobby.Leave();
        }

        private void OnMatchStarted()
        {
            setup = replica.Setup;
            if (net != null) lobby.MatchBegan();
            runner.AdoptSimulation(replica.Simulation);
            striker.ShotOverride = shot => replica.RequestShot(shot);
            cameraRig.Seat = replica.Match.SeatOf(LocalPlayer());
            int breaker = replica.Match.CurrentPlayer;
            if (replica.Resumed && (previousHostId.Length == 0 || previousHostId == HostId()))
            {
                // Back at the same table (this player's connection had dropped, or the app was closed).
                message.Set(() => Loc.T("online.rejoined"));
            }
            else if (replica.Resumed)
            {
                string newHost = HostName();
                message.Set(() => Loc.T("online.resumed", newHost));
                TableMoved?.Invoke(newHost);
            }
            else
            {
                message.Set(() => MatchText.BreakText(this, breaker));
            }

            BeginTurnIfChanged(true);
            MatchBegan?.Invoke();
        }

        private void OnShotReceived(ShotMessage shot)
        {
            remoteAim = null;
            if (aimGuide != null) aimGuide.Hide();
            striker.enabled = false;
            runner.Shoot(shot.Shot);
        }

        private void OnShotSettled()
        {
            if (replica != null && replica.PendingShot != null)
            {
                replica.CompleteShot();
            }
        }

        private void OnStateApplied(StateUpdateMessage state, StrokeOutcome outcome)
        {
            // The views must rebuild if the host's snapshot replaced what this device simulated.
            bool corrected = replica.Corrections != lastCorrections;
            lastCorrections = replica.Corrections;

            switch (state.Kind)
            {
                case StateUpdateKind.NewBoard:
                {
                    int board = replica.Match.BoardNumber, breaker = replica.Match.CurrentPlayer;
                    message.Set(() => Loc.T("msg.board", board, MatchText.BreakText(this, breaker)));
                    runner.MarkLayoutChanged();
                    break;
                }

                case StateUpdateKind.Resumed:
                    runner.MarkLayoutChanged();
                    break;

                case StateUpdateKind.TimedOut:
                {
                    int slow = lastTurnPlayer;
                    message.Set(() => IsYou(slow) ? Loc.T("msg.timeout.you") : Loc.T("msg.timeout", NameOf(slow)));
                    runner.MarkLayoutChanged();
                    break;
                }
                default:
                    if (outcome != null)
                    {
                        message.Set(() => MatchText.Describe(this, outcome));
                        StrokeResolved?.Invoke(outcome);
                    }

                    if (corrected)
                    {
                        runner.MarkLayoutChanged();
                    }

                    if (outcome != null && outcome.BoardOver)
                    {
                        BoardEnded?.Invoke(outcome);
                        return;
                    }

                    break;
            }

            BeginTurnIfChanged(state.Kind != StateUpdateKind.Stroke || outcome == null || !outcome.TurnContinues);
        }

        private void BeginTurnIfChanged(bool force)
        {
            int current = replica.Match.CurrentPlayer;
            turnTimeLeft = TurnTimeLimit;
            if (force || current != lastTurnPlayer)
            {
                lastTurnPlayer = current;
                TurnStarted?.Invoke();
            }
        }

        private int LocalPlayer()
        {
            for (int p = 0; p < setup.PlayerCount; p++)
            {
                if (replica.IsLocalPlayer(p)) return p;
            }

            return 0;
        }

        private void OnLocalAim(double offset, double angle, double power, bool aiming)
        {
            replica?.SendAim(offset, angle, power, aiming);
        }

        /// <summary>Shows where another player is placing and aiming, from their aim messages.</summary>
        private void ShowRemoteAim()
        {
            if (remoteAim == null || runner.IsShotRunning || replica.PendingShot != null || remoteAim.Player != replica.Match.CurrentPlayer || replica.IsLocalPlayer(remoteAim.Player))
            {
                return;
            }

            int seat = replica.Match.SeatOf(remoteAim.Player);
            runner.PlaceStriker(seat, remoteAim.Offset);
            if (!remoteAim.Aiming || aimGuide == null)
            {
                aimGuide?.Hide();
                return;
            }

            CarromSimulation sim = runner.Simulation;
            Disc s = sim[sim.StrikerIndex];
            Vec2 dir = AimMath.DirectionFromAngle(seat, remoteAim.Angle);
            AimPrediction prediction = AimGuide.PredictStriker(sim, dir);
            Vec2 target = prediction.Kind == AimHitKind.Disc ? sim[prediction.Target].Position : Vec2.Zero;
            aimGuide.Show(s.Position, s.Radius, s.Position - dir * (remoteAim.Power * striker.MaxPull), remoteAim.Power, prediction, target, true);
        }
    }
}
