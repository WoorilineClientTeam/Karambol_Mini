using System;
using System.IO;

namespace Karambol.Core.Net
{
    /// <summary>
    /// Binary encoding of the network messages: one type byte, then the fields in a fixed order
    /// (little-endian, strings length-prefixed UTF-8). Doubles are sent bit-exact, so every peer simulates
    /// from exactly the same numbers. Any transport (sockets, a relay, a game server) only carries the bytes.
    /// </summary>
    public static class NetCodec
    {
        /// <summary>Bump when the wire format changes; peers with another version are refused.</summary>
        public const int ProtocolVersion = 8;   // 8: quick messages (Emote)

        public static NetMessageType TypeOf(byte[] data) => (NetMessageType)data[0];

        // ---------- encode ----------

        public static byte[] Encode(HelloMessage m) => Write(NetMessageType.Hello, w =>
        {
            w.Write(m.ProtocolVersion);
            w.Write(m.Name ?? "");
            w.Write(m.PlayerId ?? "");
        });

        public static byte[] Encode(MatchStartMessage m) => Write(NetMessageType.MatchStart, w =>
        {
            w.Write(m.YourPeer);
            w.Write(m.Resumed);
            w.Write((byte)m.Setup.Mode);
            w.Write((byte)m.Setup.Length);
            w.Write((byte)m.Setup.FirstPlayer);
            w.Write(m.Setup.TableDeceleration);
            w.Write(m.Setup.PowderWearFactor);
            w.Write((byte)m.Setup.Players.Length);
            foreach (PlayerSlot p in m.Setup.Players)
            {
                w.Write(p.Name ?? "");
                w.Write(p.Peer);
                w.Write((byte)p.BotLevel);
                w.Write(p.Id ?? "");
            }
        });

        public static byte[] Encode(ShotRequestMessage m) => Write(NetMessageType.ShotRequest, w =>
        {
            w.Write(m.Turn);
            WriteShot(w, m.Shot);
        });

        public static byte[] Encode(ShotMessage m) => Write(NetMessageType.Shot, w =>
        {
            w.Write(m.Turn);
            w.Write((byte)m.Player);
            WriteShot(w, m.Shot);
        });

        public static byte[] Encode(StateUpdateMessage m) => Write(NetMessageType.StateUpdate, w =>
        {
            w.Write(m.Turn);
            w.Write((byte)m.Kind);
            w.Write(m.Hash);
            WriteSnapshot(w, m.Snapshot);
        });

        public static byte[] Encode(AimMessage m) => Write(NetMessageType.Aim, w =>
        {
            w.Write((byte)m.Player);
            w.Write(m.Offset);
            w.Write(m.Angle);
            w.Write(m.Power);
            w.Write(m.Aiming);
        });

        public static byte[] Encode(EmoteMessage m) => Write(NetMessageType.Emote, w =>
        {
            w.Write((byte)m.Player);
            w.Write((byte)m.Emote);
        });

        public static byte[] Encode(PlayerLeftMessage m) => Write(NetMessageType.PlayerLeft, w => w.Write((byte)m.Player));

        public static byte[] Encode(PlayerBackMessage m) => Write(NetMessageType.PlayerBack, w =>
        {
            w.Write((byte)m.Player);
            w.Write(m.Peer);
        });

        // ---------- decode ----------

        public static HelloMessage DecodeHello(byte[] data) => Read(data, NetMessageType.Hello, r =>
        {
            var m = new HelloMessage { ProtocolVersion = r.ReadInt32(), Name = r.ReadString() };

            // An older client stops after the name; its version is refused anyway.
            if (r.BaseStream.Position < r.BaseStream.Length) m.PlayerId = r.ReadString();
            return m;
        });

        public static MatchStartMessage DecodeMatchStart(byte[] data) => Read(data, NetMessageType.MatchStart, r =>
        {
            var m = new MatchStartMessage { YourPeer = r.ReadInt32(), Resumed = r.ReadBoolean() };
            m.Setup.Mode = (GameMode)r.ReadByte();
            byte length = r.ReadByte();
            m.Setup.Length = length <= (byte)MatchLength.Full ? (MatchLength)length : MatchLength.Quick;
            m.Setup.FirstPlayer = r.ReadByte();
            m.Setup.TableDeceleration = r.ReadDouble();
            m.Setup.PowderWearFactor = r.ReadDouble();
            var players = new PlayerSlot[r.ReadByte()];
            for (int i = 0; i < players.Length; i++)
            {
                players[i] = new PlayerSlot { Name = r.ReadString(), Peer = r.ReadInt32(), BotLevel = (AiDifficulty)r.ReadByte(), Id = r.ReadString() };
            }

            m.Setup.Players = players;
            return m;
        });

        public static ShotRequestMessage DecodeShotRequest(byte[] data) => Read(data, NetMessageType.ShotRequest, r => new ShotRequestMessage
        {
            Turn = r.ReadInt32(),
            Shot = ReadShot(r),
        });

        public static ShotMessage DecodeShot(byte[] data) => Read(data, NetMessageType.Shot, r => new ShotMessage
        {
            Turn = r.ReadInt32(),
            Player = r.ReadByte(),
            Shot = ReadShot(r),
        });

        public static StateUpdateMessage DecodeStateUpdate(byte[] data, BoardSpec board) => Read(data, NetMessageType.StateUpdate, r => new StateUpdateMessage
        {
            Turn = r.ReadInt32(),
            Kind = (StateUpdateKind)r.ReadByte(),
            Hash = r.ReadUInt64(),
            Snapshot = ReadSnapshot(r, board),
        });

        public static EmoteMessage DecodeEmote(byte[] data) => Read(data, NetMessageType.Emote, r => new EmoteMessage
        {
            Player = r.ReadByte(),
            Emote = r.ReadByte(),
        });

        public static AimMessage DecodeAim(byte[] data) => Read(data, NetMessageType.Aim, r => new AimMessage
        {
            Player = r.ReadByte(),
            Offset = r.ReadDouble(),
            Angle = r.ReadDouble(),
            Power = r.ReadDouble(),
            Aiming = r.ReadBoolean(),
        });

        public static PlayerLeftMessage DecodePlayerLeft(byte[] data) => Read(data, NetMessageType.PlayerLeft, r => new PlayerLeftMessage { Player = r.ReadByte() });

        public static PlayerBackMessage DecodePlayerBack(byte[] data) => Read(data, NetMessageType.PlayerBack, r => new PlayerBackMessage { Player = r.ReadByte(), Peer = r.ReadInt32() });

        // ---------- snapshot and hash ----------

        /// <summary>FNV-1a 64-bit hash of a snapshot's encoding. Equal hashes mean bit-identical boards and states.</summary>
        public static ulong Hash(MatchSnapshot snapshot)
        {
            byte[] bytes;
            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                WriteSnapshot(w, snapshot);
                w.Flush();
                bytes = stream.ToArray();
            }

            ulong hash = 14695981039346656037UL;
            foreach (byte b in bytes)
            {
                hash ^= b;
                hash *= 1099511628211UL;
            }

            return hash;
        }

        private static void WriteSnapshot(BinaryWriter w, MatchSnapshot s)
        {
            w.Write((byte)s.Discs.Length);
            foreach (Disc d in s.Discs)
            {
                w.Write((byte)d.Kind);
                w.Write((byte)d.State);
                w.Write((sbyte)d.PocketIndex);
                w.Write(d.Position.X);
                w.Write(d.Position.Y);
            }

            w.Write(s.ShotsOnBoard);
            MatchState m = s.State;
            w.Write((byte)m.Mode);
            w.Write((byte)m.PlayerCount);
            w.Write((byte)m.CurrentPlayer);
            w.Write((byte)m.BreakingPlayer);
            w.Write((short)m.BoardNumber);
            w.Write((byte)m.Queen);
            w.Write((sbyte)m.QueenPlayer);
            w.Write(m.BoardOver);
            w.Write(m.MatchOver);
            w.Write((sbyte)m.MatchWinner);
            w.Write(m.Strokes);
            WriteInts(w, m.Scores);
            WriteInts(w, m.Owed);
        }

        private static MatchSnapshot ReadSnapshot(BinaryReader r, BoardSpec board)
        {
            var s = new MatchSnapshot { Discs = new Disc[r.ReadByte()] };
            for (int i = 0; i < s.Discs.Length; i++)
            {
                var kind = (DiscKind)r.ReadByte();
                var state = (DiscState)r.ReadByte();
                int pocket = r.ReadSByte();
                var position = new Vec2(r.ReadDouble(), r.ReadDouble());
                Disc d = Disc.Create(kind, position, board);
                d.State = state;
                d.PocketIndex = pocket;
                s.Discs[i] = d;
            }

            s.ShotsOnBoard = r.ReadInt32();
            s.State = new MatchState
            {
                Mode = (GameMode)r.ReadByte(),
                PlayerCount = r.ReadByte(),
                CurrentPlayer = r.ReadByte(),
                BreakingPlayer = r.ReadByte(),
                BoardNumber = r.ReadInt16(),
                Queen = (QueenStatus)r.ReadByte(),
                QueenPlayer = r.ReadSByte(),
                BoardOver = r.ReadBoolean(),
                MatchOver = r.ReadBoolean(),
                MatchWinner = r.ReadSByte(),
                Strokes = r.ReadInt32(),
                Scores = ReadInts(r),
                Owed = ReadInts(r),
            };
            return s;
        }

        // ---------- plumbing ----------

        private static void WriteShot(BinaryWriter w, ShotInput s)
        {
            w.Write((byte)s.Seat);
            w.Write(s.Offset);
            w.Write(s.Angle);
            w.Write(s.Power);
        }

        private static ShotInput ReadShot(BinaryReader r) => new ShotInput(r.ReadByte(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble());

        private static void WriteInts(BinaryWriter w, int[] values)
        {
            w.Write((byte)values.Length);
            foreach (int v in values) w.Write(v);
        }

        private static int[] ReadInts(BinaryReader r)
        {
            var values = new int[r.ReadByte()];
            for (int i = 0; i < values.Length; i++) values[i] = r.ReadInt32();
            return values;
        }

        private static byte[] Write(NetMessageType type, Action<BinaryWriter> body)
        {
            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write((byte)type);
                body(w);
                w.Flush();
                return stream.ToArray();
            }
        }

        private static T Read<T>(byte[] data, NetMessageType expected, Func<BinaryReader, T> body)
        {
            if (data == null || data.Length == 0 || data[0] != (byte)expected)
            {
                throw new InvalidDataException($"Expected a {expected} message.");
            }

            using (var stream = new MemoryStream(data, 1, data.Length - 1))
            using (var r = new BinaryReader(stream))
            {
                return body(r);
            }
        }
    }
}
