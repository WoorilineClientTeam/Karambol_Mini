using System;
using System.Collections.Generic;
using System.Linq;

namespace Karambol.Core.Net
{
    /// <summary>
    /// The authority of a networked match. It owns the real board and rules, accepts a shot only from the
    /// peer whose turn it is, tells everyone to play it, simulates it to rest straight away, applies the rules
    /// and sends the resulting state (with a hash) so every replica can check itself and correct any drift.
    /// <para>
    /// It also plays bot slots (and players who left), runs the turn timer, and paces turns so the next shot
    /// does not start before the previous one has finished playing out on screens. Runs anywhere: a player's
    /// device acting as host, a dedicated server, or in-process for tests.
    /// </para>
    /// </summary>
    public sealed class MatchHost
    {
        private readonly INetEndpoint net;
        private readonly BoardSpec board;
        private readonly PhysicsConfig physics;
        private readonly List<(int from, byte[] data)> inbox = new List<(int, byte[])>();
        private MatchSetup setup;
        private PhysicsConfig matchPhysics;
        private PlayerSlot[] slots = Array.Empty<PlayerSlot>();

        /// <summary>Seats played by a person (known by a player id): theirs again if they come back.</summary>
        private bool[] people = Array.Empty<bool>();
        private AiPlanner botPlanner;
        private int botPlannerTurn = -1;
        private ShotRequestMessage heldRequest;
        private int heldFrom;
        private double now;
        private double readyAt;
        private double turnStartedAt;
        private double boardOverAt = -1;
        private int seed;

        public MatchHost(INetEndpoint net, BoardSpec board, PhysicsConfig physics)
        {
            this.net = net ?? throw new ArgumentNullException(nameof(net));
            this.board = board;
            this.physics = physics;
            net.Received += (from, data) => inbox.Add((from, data));
            net.PeerLeft += OnPeerLeft;
        }

        public IMatch Match { get; private set; }
        public CarromSimulation Simulation { get; private set; }

        /// <summary>Strokes, timeouts and new boards so far; each shot must name the current value.</summary>
        public int Turn { get; private set; }

        public IReadOnlyList<PlayerSlot> Players => slots;

        /// <summary>Seconds a human gets per turn (0 = no limit).</summary>
        public double TurnTimeLimit { get; set; } = 30;

        /// <summary>
        /// Seconds a human gets for the break (0 = no limit). Local games leave the break untimed; online it is
        /// longer than a turn, but still there, so a player who stopped playing cannot hold the table up.
        /// </summary>
        public double BreakTimeLimit { get; set; } = 90;

        /// <summary>The limit for the turn being played now.</summary>
        public double CurrentTimeLimit => Match != null && Match.IsBreak ? BreakTimeLimit : TurnTimeLimit;

        /// <summary>Pause after a board ends before the next one is laid out.</summary>
        public double BoardEndPause { get; set; } = 4;

        /// <summary>Extra time after a shot's own length before the next turn starts (lets screens catch up).</summary>
        public double ShotMargin { get; set; } = 0.6;

        /// <summary>Thinking time per <see cref="Tick"/> for bots, in milliseconds.</summary>
        public double BotBudgetMs { get; set; } = 6;

        /// <summary>Shot requests refused (wrong player, stale turn, illegal spot). For tests and logs.</summary>
        public int Rejected { get; private set; }

        public void StartMatch(MatchSetup matchSetup, int randomSeed = 1)
        {
            if (!MatchSetup.IsValid(matchSetup.Mode, matchSetup.PlayerCount))
            {
                throw new ArgumentException($"{matchSetup.Mode} cannot be played by {matchSetup.PlayerCount} players.");
            }

            setup = matchSetup;
            slots = (PlayerSlot[])matchSetup.Players.Clone();
            people = slots.Select(s => !s.IsBot && !string.IsNullOrEmpty(s.Id)).ToArray();
            seed = randomSeed;
            Match = setup.CreateMatch();
            matchPhysics = setup.CreatePhysics(physics);
            Simulation = new CarromSimulation(board, matchPhysics, StandardLayout.ForBreaker(board, Match.CurrentSeat));
            Turn = 0;
            now = 0;
            readyAt = 0;
            turnStartedAt = 0;
            boardOverAt = -1;
            botPlanner = null;

            // Each peer learns its own id with the setup, so it knows which slots are its own.
            var peers = new HashSet<int>();
            foreach (PlayerSlot s in slots)
            {
                if (s.Peer > 0) peers.Add(s.Peer);
            }

            foreach (int peer in peers)
            {
                net.Send(peer, NetCodec.Encode(new MatchStartMessage { Setup = setup, YourPeer = peer }));
            }
        }

        /// <summary>
        /// Takes a match over from a host that left: <paramref name="matchSetup"/> names who plays each seat now
        /// (peers on this host's network; a player who is not back, or the old host, is a bot), and the board and
        /// rules go on from <paramref name="snapshot"/>, a replica's last state. Every peer is sent the setup
        /// marked as resumed, then that state; the current player gets a fresh turn.
        /// </summary>
        public void ResumeMatch(MatchSetup matchSetup, MatchSnapshot snapshot, int turn, int randomSeed = 1)
        {
            if (!MatchSetup.IsValid(matchSetup.Mode, matchSetup.PlayerCount))
            {
                throw new ArgumentException($"{matchSetup.Mode} cannot be played by {matchSetup.PlayerCount} players.");
            }

            setup = matchSetup;
            slots = (PlayerSlot[])matchSetup.Players.Clone();

            // Everyone with a player id, the old host and anyone not back included, may take their seat again.
            people = slots.Select(s => !string.IsNullOrEmpty(s.Id)).ToArray();
            seed = randomSeed;
            Match = setup.CreateMatch();
            matchPhysics = setup.CreatePhysics(physics);
            Simulation = new CarromSimulation(board, matchPhysics);
            snapshot.ApplyTo(Simulation, Match);
            Turn = turn;
            now = 0;
            readyAt = ShotMargin;
            turnStartedAt = readyAt;
            boardOverAt = Match.BoardOver ? readyAt : -1;
            botPlanner = null;
            heldRequest = null;

            foreach (int peer in Peers())
            {
                net.Send(peer, NetCodec.Encode(new MatchStartMessage { Setup = setup, YourPeer = peer, Resumed = true }));
            }

            SendState(StateUpdateKind.Resumed);
        }

        /// <summary>
        /// A player who left is back on <paramref name="peer"/>: their seat (found by <paramref name="playerId"/>)
        /// is theirs again instead of the bot's. They are sent the match as it is now (setup marked resumed, then
        /// the state), and everyone is told. If it is their turn and the bot has not shot yet, the turn is
        /// theirs, with a fresh clock. A seat whose old connection is not yet known to be gone moves to the new
        /// one too (the same player came back quicker than their old connection timed out). Returns false when no
        /// seat waits for that player.
        /// </summary>
        public bool Rejoin(int peer, string playerId)
        {
            if (Match == null || peer <= 0 || string.IsNullOrEmpty(playerId))
            {
                return false;
            }

            if (slots.Any(s => s.Peer == peer))
            {
                return false;   // that connection plays a seat already
            }

            int seat = -1;
            for (int i = 0; i < slots.Length; i++)
            {
                if (people[i] && slots[i].Id == playerId)
                {
                    seat = i;
                    break;
                }
            }

            if (seat < 0)
            {
                return false;
            }

            slots[seat].Peer = peer;
            MatchSetup current = setup.Copy();
            current.Players = (PlayerSlot[])slots.Clone();
            setup = current;
            net.Send(peer, NetCodec.Encode(new MatchStartMessage { Setup = current, YourPeer = peer, Resumed = true }));
            SendStateTo(peer, StateUpdateKind.Resumed);
            net.Broadcast(NetCodec.Encode(new PlayerBackMessage { Player = seat, Peer = peer }));

            if (!Match.BoardOver && Match.CurrentPlayer == seat && botPlanner != null)
            {
                botPlanner = null;
                turnStartedAt = Math.Max(now, readyAt);
            }

            return true;
        }

        private IEnumerable<int> Peers()
        {
            var peers = new HashSet<int>();
            foreach (PlayerSlot s in slots)
            {
                if (s.Peer > 0 && peers.Add(s.Peer)) yield return s.Peer;
            }
        }

        /// <summary>Advances the host: handles messages, bots, the turn timer and board changes.</summary>
        public void Tick(double deltaSeconds)
        {
            if (Match == null)
            {
                inbox.Clear();
                return;
            }

            now += deltaSeconds;
            var messages = inbox.ToArray();
            inbox.Clear();
            foreach ((int from, byte[] data) in messages)
            {
                Handle(from, data);
            }

            if (Match.BoardOver)
            {
                if (!Match.MatchOver && boardOverAt >= 0 && now - boardOverAt >= BoardEndPause)
                {
                    StartNextBoard();
                }

                return;
            }

            if (now < readyAt)
            {
                return;
            }

            if (heldRequest != null)
            {
                ShotRequestMessage request = heldRequest;
                heldRequest = null;
                TryPlay(heldFrom, request);
                return;
            }

            PlayerSlot current = slots[Match.CurrentPlayer];
            if (current.IsBot)
            {
                RunBot(current);
            }
            else if (CurrentTimeLimit > 0 && now - turnStartedAt > CurrentTimeLimit)
            {
                Match.PassTurn(Simulation);
                Turn++;
                SendState(StateUpdateKind.TimedOut);
                turnStartedAt = now;
            }
        }

        private void Handle(int from, byte[] data)
        {
            switch (NetCodec.TypeOf(data))
            {
                case NetMessageType.ShotRequest:
                {
                    ShotRequestMessage request = NetCodec.DecodeShotRequest(data);
                    if (now < readyAt && request.Turn == Turn)
                    {
                        // Early (the shot before is still playing out on screens): keep it for when the turn starts.
                        heldRequest = request;
                        heldFrom = from;
                    }
                    else
                    {
                        TryPlay(from, request);
                    }

                    break;
                }

                case NetMessageType.Emote:
                {
                    // Passed on to everyone else as it is, if it comes from that player's own peer.
                    EmoteMessage emote = NetCodec.DecodeEmote(data);
                    if (emote.Player >= 0 && emote.Player < slots.Length && slots[emote.Player].Peer == from)
                    {
                        foreach (int peer in OtherPeers(from)) net.Send(peer, data);
                    }

                    break;
                }

                case NetMessageType.Aim:
                {
                    AimMessage aim = NetCodec.DecodeAim(data);
                    if (!Match.BoardOver && aim.Player == Match.CurrentPlayer && slots[aim.Player].Peer == from)
                    {
                        foreach (int peer in OtherPeers(from)) net.Send(peer, data);
                    }

                    break;
                }
            }
        }

        private void TryPlay(int from, ShotRequestMessage request)
        {
            int player = Match.CurrentPlayer;
            bool valid = !Match.BoardOver
                && request.Turn == Turn
                && slots[player].Peer == from
                && (Match.AnySeat ? request.Shot.Seat >= 0 && request.Shot.Seat < BoardSpec.SeatCount : request.Shot.Seat == Match.CurrentSeat)
                && request.Shot.Power > 0 && request.Shot.Power <= 1
                && StrikerPlacement.IsClear(Simulation, request.Shot.Seat, request.Shot.Offset);
            if (!valid)
            {
                Rejected++;
                return;
            }

            Play(player, request.Shot);
        }

        private void Play(int player, ShotInput shot)
        {
            net.Broadcast(NetCodec.Encode(new ShotMessage { Turn = Turn, Player = player, Shot = shot }));

            Simulation.BeginShot(shot);

            // Screens slow a highlight shot down round its drop: wait that much longer before the next turn.
            double slowMotion = ShotHighlight.Find(Simulation, Match)?.ExtraSeconds ?? 0;
            if (!Simulation.RunUntilSettled())
            {
                Simulation.StopAllDiscs();
            }

            double shotLength = Simulation.Time;
            Match.ResolveStroke(Simulation, Simulation.Events);
            Turn++;
            SendState(StateUpdateKind.Stroke);

            readyAt = now + shotLength + slowMotion + ShotMargin;
            turnStartedAt = readyAt;
            if (Match.BoardOver)
            {
                boardOverAt = readyAt;
            }
        }

        private void RunBot(PlayerSlot slot)
        {
            if (botPlanner == null || botPlannerTurn != Turn)
            {
                botPlanner = new AiPlanner(Simulation, Match, AiSettings.For(slot.BotLevel), seed * 7919 + Turn);
                botPlannerTurn = Turn;
            }

            if (botPlanner.Step(BotBudgetMs))
            {
                ShotInput shot = botPlanner.Result;
                botPlanner = null;
                Play(Match.CurrentPlayer, shot);
            }
        }

        private void StartNextBoard()
        {
            Match.StartNextBoard();
            Simulation = new CarromSimulation(board, matchPhysics, StandardLayout.ForBreaker(board, Match.CurrentSeat));
            Turn++;
            boardOverAt = -1;
            SendState(StateUpdateKind.NewBoard);
            readyAt = now + ShotMargin;
            turnStartedAt = readyAt;
        }

        private void SendState(StateUpdateKind kind) => net.Broadcast(StateMessage(kind));

        private void SendStateTo(int peer, StateUpdateKind kind) => net.Send(peer, StateMessage(kind));

        private byte[] StateMessage(StateUpdateKind kind)
        {
            MatchSnapshot snapshot = MatchSnapshot.Capture(Simulation, Match);
            return NetCodec.Encode(new StateUpdateMessage
            {
                Turn = Turn,
                Kind = kind,
                Hash = NetCodec.Hash(snapshot),
                Snapshot = snapshot,
            });
        }

        private void OnPeerLeft(int peer)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].Peer != peer)
                {
                    continue;
                }

                slots[i].Peer = -1;
                if (Match != null)
                {
                    net.Broadcast(NetCodec.Encode(new PlayerLeftMessage { Player = i }));
                }
            }
        }

        private IEnumerable<int> OtherPeers(int except)
        {
            var seen = new HashSet<int>();
            foreach (PlayerSlot s in slots)
            {
                if (s.Peer > 0 && s.Peer != except && seen.Add(s.Peer))
                {
                    yield return s.Peer;
                }
            }
        }
    }
}
