using System;

namespace Karambol.Core
{
    public enum DiscKind : byte
    {
        White,
        Black,
        Queen,
        Striker,
    }

    public enum DiscState : byte
    {
        OnBoard,
        Pocketed,
    }

    /// <summary>One carrom man, the queen or the striker.</summary>
    [Serializable]
    public struct Disc
    {
        public DiscKind Kind;
        public DiscState State;
        public Vec2 Position;
        public Vec2 Velocity;
        public double Radius;
        public double Mass;

        /// <summary>Pocket the disc fell into, or -1 while it is on the board.</summary>
        public int PocketIndex;

        public readonly bool IsOnBoard => State == DiscState.OnBoard;
        public readonly bool IsMoving => IsOnBoard && (Velocity.X != 0 || Velocity.Y != 0);
        public readonly bool IsCoin => Kind == DiscKind.White || Kind == DiscKind.Black;

        public static Disc Create(DiscKind kind, Vec2 position, BoardSpec board)
        {
            bool striker = kind == DiscKind.Striker;
            return new Disc
            {
                Kind = kind,
                State = DiscState.OnBoard,
                Position = position,
                Velocity = Vec2.Zero,
                Radius = striker ? board.StrikerRadius : board.CoinRadius,
                Mass = striker ? board.StrikerMass : board.CoinMass,
                PocketIndex = -1,
            };
        }

        public override string ToString() => $"{Kind} {State} p={Position} v={Velocity}";
    }
}
