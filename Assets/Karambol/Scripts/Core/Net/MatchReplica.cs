using System;

namespace Karambol.Core.Net
{
    /// <summary>
    /// A peer's copy of a networked match. It plays every shot the host announces from the same state (so the
    /// result is normally bit-identical), applies the rules itself for instant feedback, then checks the host's
    /// state hash and quietly adopts the host's snapshot if anything drifted (e.g. different floating-point
    /// hardware). Timeouts and new boards are simply taken from the host.
    /// <para>
    /// A screen-based client animates each shot itself and calls <see cref="CompleteShot"/> when the discs
    /// stop; a headless peer sets <see cref="AutoPlayShots"/> and the shot is simulated on arrival.
    /// </para>
    /// </summary>
    public sealed class MatchReplica
    {
        private readonly INetEndpoint net;
        private readonly BoardSpec board;
        private readonly PhysicsConfig physics;
        private StateUpdateMessage heldState;
        private int requestedTurn = -1;

        public MatchReplica(INetEndpoint net, BoardSpec board, PhysicsConfig physics)
        {
            this.net = net ?? throw new ArgumentNullException(nameof(net));
            this.board = board;
            this.physics = physics;
            net.Received += OnReceived;
        }

        public MatchSetup Setup { get; private set; }
        public IMatch Match { get; private set; }
        public CarromSimulation Simulation { get; private set; }
        public int LocalPeer { get; private set; } = -1;
        public bool Started => Match != null;

        /// <summary>The last start was a new host taking the match over (not a new match).</summary>
        public bool Resumed { get; private set; }

        /// <summary>Host turn counter of the last state applied.</summary>
        public int Turn { get; private set; }

        /// <summary>The announced shot being played out, or null.</summary>
        public ShotMessage PendingShot { get; private set; }

        /// <summary>Simulate shots as soon as they arrive (headless peers, tests).</summary>
        public bool AutoPlayShots { get; set; }

        /// <summary>Times the local result differed from the host's and the host's snapshot was adopted.</summary>
        public int Corrections { get; private set; }

        public StrokeOutcome LastOutcome { get; private set; }

        public event Action MatchStarted;

        /// <summary>The host announced a shot. A screen client plays it on <see cref="Simulation"/> and calls <see cref="CompleteShot"/>.</summary>
        public event Action<ShotMessage> ShotReceived;

        /// <summary>A state from the host was applied. The outcome is this replica's own reading of the stroke (null for timeouts and new boards).</summary>
        public event Action<StateUpdateMessage, StrokeOutcome> StateApplied;

        public event Action<AimMessage> AimReceived;

        /// <summary>A player sent a quick message (also raised for this peer's own, as it is sent).</summary>
        public event Action<EmoteMessage> EmoteReceived;
        public event Action<int> PlayerLeft;

        /// <summary>A player who had left is back in their seat.</summary>
        public event Action<int> PlayerReturned;

        public bool IsLocalPlayer(int player) => Setup != null && player >= 0 && player < Setup.PlayerCount && Setup.Players[player].Peer == LocalPeer;

        /// <summary>The local peer may shoot now: its player's turn, nothing playing, and no request sent for this turn.</summary>
        public bool IsMyTurn => Started && !Match.BoardOver && PendingShot == null && heldState == null
            && IsLocalPlayer(Match.CurrentPlayer) && requestedTurn != Turn;

        /// <summary>Asks the host to play a shot for the local player this turn.</summary>
        public void RequestShot(ShotInput shot)
        {
            if (!IsMyTurn)
            {
                return;
            }

            requestedTurn = Turn;
            net.Send(0, NetCodec.Encode(new ShotRequestMessage { Turn = Turn, Shot = shot }));
        }

        /// <summary>Sends a quick message from this peer's (first) player to everyone, and shows it here too.</summary>
        public void SendEmote(int emote)
        {
            if (!Started) return;
            for (int p = 0; p < Setup.PlayerCount; p++)
            {
                if (!IsLocalPlayer(p)) continue;
                var m = new EmoteMessage { Player = p, Emote = emote };
                net.Send(0, NetCodec.Encode(m));
                EmoteReceived?.Invoke(m);
                return;
            }
        }

        /// <summary>Shares where the local player is placing and aiming (others may show it).</summary>
        public void SendAim(double offset, double angle, double power, bool aiming)
        {
            if (Started && IsLocalPlayer(Match.CurrentPlayer))
            {
                net.Send(0, NetCodec.Encode(new AimMessage { Player = Match.CurrentPlayer, Offset = offset, Angle = angle, Power = power, Aiming = aiming }));
            }
        }

        /// <summary>
        /// This replica's state for a new host to go on from (the host left): a shot still playing out is run to
        /// rest and its rules applied first. The turn is the next one after everything this replica has seen.
        /// </summary>
        public (MatchSnapshot snapshot, int turn) TakeOver()
        {
            int turn = Turn + 1;
            if (PendingShot != null)
            {
                if (!Simulation.RunUntilSettled()) Simulation.StopAllDiscs();
                CompleteShot();
                turn = Turn + 1;
            }

            return (MatchSnapshot.Capture(Simulation, Match), turn);
        }

        /// <summary>The pending shot has finished playing on <see cref="Simulation"/>: apply the rules, then check against the host.</summary>
        public StrokeOutcome CompleteShot()
        {
            if (PendingShot == null)
            {
                return null;
            }

            PendingShot = null;
            LastOutcome = Match.BoardOver ? null : Match.ResolveStroke(Simulation, Simulation.Events);
            if (heldState != null)
            {
                StateUpdateMessage state = heldState;
                heldState = null;
                ApplyState(state, LastOutcome);
            }

            return LastOutcome;
        }

        private void OnReceived(int from, byte[] data)
        {
            if (from != 0)
            {
                return;
            }

            switch (NetCodec.TypeOf(data))
            {
                case NetMessageType.MatchStart:
                {
                    MatchStartMessage m = NetCodec.DecodeMatchStart(data);
                    Setup = m.Setup;
                    LocalPeer = m.YourPeer;
                    Resumed = m.Resumed;
                    Match = Setup.CreateMatch();
                    // The host's board friction, not this peer's own powder setting.
                    Simulation = new CarromSimulation(board, Setup.CreatePhysics(physics), StandardLayout.ForBreaker(board, Match.CurrentSeat));
                    Turn = 0;
                    PendingShot = null;
                    heldState = null;
                    requestedTurn = -1;
                    MatchStarted?.Invoke();
                    break;
                }

                case NetMessageType.Shot:
                {
                    if (!Started) return;
                    ShotMessage shot = NetCodec.DecodeShot(data);
                    if (PendingShot != null)
                    {
                        // The last shot is still playing out on this screen (a slow connection, or a highlight in
                        // slow motion): finish it at once, so the new one starts from where the host's did.
                        if (!Simulation.RunUntilSettled()) Simulation.StopAllDiscs();
                        CompleteShot();
                    }

                    PendingShot = shot;
                    ShotReceived?.Invoke(shot);
                    if (AutoPlayShots)
                    {
                        Simulation.BeginShot(shot.Shot);
                        if (!Simulation.RunUntilSettled()) Simulation.StopAllDiscs();
                        CompleteShot();
                    }

                    break;
                }

                case NetMessageType.StateUpdate:
                {
                    if (!Started) return;
                    StateUpdateMessage state = NetCodec.DecodeStateUpdate(data, board);
                    if (PendingShot != null)
                    {
                        heldState = state;
                    }
                    else
                    {
                        ApplyState(state, null);
                    }

                    break;
                }

                case NetMessageType.Aim:
                    if (Started) AimReceived?.Invoke(NetCodec.DecodeAim(data));
                    break;

                case NetMessageType.Emote:
                    if (Started) EmoteReceived?.Invoke(NetCodec.DecodeEmote(data));
                    break;

                case NetMessageType.PlayerBack:
                {
                    if (!Started) return;
                    PlayerBackMessage back = NetCodec.DecodePlayerBack(data);
                    if (back.Player < 0 || back.Player >= Setup.PlayerCount) return;
                    Setup.Players[back.Player].Peer = back.Peer;
                    PlayerReturned?.Invoke(back.Player);
                    break;
                }

                case NetMessageType.PlayerLeft:
                {
                    if (!Started) return;
                    PlayerLeftMessage left = NetCodec.DecodePlayerLeft(data);
                    Setup.Players[left.Player].Peer = -1;
                    PlayerLeft?.Invoke(left.Player);
                    break;
                }
            }
        }

        private void ApplyState(StateUpdateMessage state, StrokeOutcome outcome)
        {
            if (state.Kind == StateUpdateKind.Stroke && outcome != null)
            {
                ulong local = NetCodec.Hash(MatchSnapshot.Capture(Simulation, Match));
                if (local != state.Hash)
                {
                    Corrections++;
                    state.Snapshot.ApplyTo(Simulation, Match);
                }
            }
            else
            {
                // Timeouts and new boards: the host's state is simply taken (the same simulation object is
                // kept, so a screen showing it stays attached).
                state.Snapshot.ApplyTo(Simulation, Match);
            }

            Turn = state.Turn;
            StateApplied?.Invoke(state, state.Kind == StateUpdateKind.Stroke ? outcome : null);
        }
    }
}
