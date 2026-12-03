using System;

namespace Karambol.Core.Net
{
    public enum NetMessageType : byte
    {
        /// <summary>Client to host on connecting: protocol version and display name.</summary>
        Hello = 1,

        /// <summary>Host to all: the match is starting with this setup.</summary>
        MatchStart = 2,

        /// <summary>Client to host: the local player wants to play this shot.</summary>
        ShotRequest = 3,

        /// <summary>Host to all: this shot is played now (everyone animates it from the same state).</summary>
        Shot = 4,

        /// <summary>Host to all: the authoritative state after a stroke, a timeout or a new board.</summary>
        StateUpdate = 5,

        /// <summary>Client to host and host to the others: where the current player is placing and aiming (cosmetic).</summary>
        Aim = 6,

        /// <summary>Host to all: a player left; a bot plays for them from now on.</summary>
        PlayerLeft = 7,

        /// <summary>Host to all: a player who had left is back in their seat (on this peer).</summary>
        PlayerBack = 8,

        /// <summary>Client to host and host to the others: a quick message from a player ("Nice shot!"; cosmetic).</summary>
        Emote = 9,
    }

    /// <summary>Why the host sent a <see cref="StateUpdateMessage"/>.</summary>
    public enum StateUpdateKind : byte
    {
        /// <summary>After a shot settled and the rules were applied.</summary>
        Stroke,

        /// <summary>The current player ran out of time; the turn passed.</summary>
        TimedOut,

        /// <summary>A new board was laid out.</summary>
        NewBoard,

        /// <summary>A new host took the match over: this is where it goes on from.</summary>
        Resumed,
    }

    public sealed class HelloMessage
    {
        public int ProtocolVersion;
        public string Name = "";

        /// <summary>The player's lasting identity (<see cref="PlayerSlot.Id"/>).</summary>
        public string PlayerId = "";
    }

    public sealed class PlayerBackMessage
    {
        public int Player;
        public int Peer;
    }

    public sealed class MatchStartMessage
    {
        public MatchSetup Setup = new MatchSetup();

        /// <summary>The receiving peer's id, so it knows which slots are its own.</summary>
        public int YourPeer;

        /// <summary>
        /// The match goes on under a new host (the old one left): the state that follows (a
        /// <see cref="StateUpdateKind.Resumed"/> update) replaces the fresh board this setup would lay out.
        /// </summary>
        public bool Resumed;
    }

    public sealed class ShotRequestMessage
    {
        /// <summary>Host turn counter the shot was aimed at; stale requests are dropped.</summary>
        public int Turn;
        public ShotInput Shot;
    }

    public sealed class ShotMessage
    {
        public int Turn;
        public int Player;
        public ShotInput Shot;
    }

    public sealed class StateUpdateMessage
    {
        /// <summary>Host turn counter after this update.</summary>
        public int Turn;
        public StateUpdateKind Kind;

        /// <summary>FNV-1a hash of the snapshot, so replicas can check themselves cheaply.</summary>
        public ulong Hash;
        public MatchSnapshot Snapshot = new MatchSnapshot();
    }

    public sealed class AimMessage
    {
        public int Player;
        public double Offset;
        public double Angle;
        public double Power;

        /// <summary>False when the player let go without shooting (hide the aim).</summary>
        public bool Aiming;
    }

    public sealed class EmoteMessage
    {
        public int Player;

        /// <summary>Which quick message (an index the game turns into text).</summary>
        public int Emote;
    }

    public sealed class PlayerLeftMessage
    {
        public int Player;
    }

    /// <summary>Disc layout, powder wear and match state at rest: enough to put any replica exactly in step.</summary>
    [Serializable]
    public sealed class MatchSnapshot
    {
        public Disc[] Discs = Array.Empty<Disc>();

        /// <summary>Shots played on the board so far, which sets how much powder is left (<see cref="CarromSimulation.ShotsOnBoard"/>).</summary>
        public int ShotsOnBoard;

        public MatchState State = new MatchState();

        public static MatchSnapshot Capture(CarromSimulation sim, IMatch match) => new MatchSnapshot
        {
            Discs = sim.CopyDiscs(),
            ShotsOnBoard = sim.ShotsOnBoard,
            State = match.Capture(),
        };

        public void ApplyTo(CarromSimulation sim, IMatch match)
        {
            sim.Restore(Discs);
            sim.ShotsOnBoard = ShotsOnBoard;
            match.Restore(State);
        }
    }
}
