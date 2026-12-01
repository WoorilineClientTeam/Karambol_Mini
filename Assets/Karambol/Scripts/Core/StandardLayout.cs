using System;
using System.Collections.Generic;

namespace Karambol.Core
{
    /// <summary>
    /// Opening layout: the queen in the centre, a ring of 6 coins touching it and a ring of 12 around those,
    /// packed hexagonally. The whites make a "Y" out from the queen (inner and outer coins on three spokes),
    /// and the 6 coins between the spokes alternate white and black.
    /// </summary>
    public static class StandardLayout
    {
        public const int CoinsPerColor = 9;
        public const int CoinCount = CoinsPerColor * 2 + 1;

        /// <param name="rotation">Turns the whole layout (radians, CCW). At 0 one white spoke points at +X.</param>
        public static Disc[] Create(BoardSpec board, double rotation = 0)
        {
            var discs = new List<Disc>(CoinCount);
            double pitch = board.CoinRadius * 2 + board.LayoutGap;
            const double sixty = Math.PI / 3;

            discs.Add(Disc.Create(DiscKind.Queen, Vec2.Zero, board));

            // Inner ring: 6 coins on the spokes, touching the queen.
            for (int k = 0; k < 6; k++)
            {
                DiscKind kind = k % 2 == 0 ? DiscKind.White : DiscKind.Black;
                discs.Add(Disc.Create(kind, Vec2.FromAngle(rotation + k * sixty) * pitch, board));
            }

            // Outer ring: 6 coins further out on the same spokes, then 6 between the spokes.
            for (int k = 0; k < 6; k++)
            {
                DiscKind kind = k % 2 == 0 ? DiscKind.White : DiscKind.Black;
                discs.Add(Disc.Create(kind, Vec2.FromAngle(rotation + k * sixty) * (pitch * 2), board));
            }

            double betweenRadius = pitch * Math.Sqrt(3);
            for (int k = 0; k < 6; k++)
            {
                DiscKind kind = k % 2 == 0 ? DiscKind.White : DiscKind.Black;
                discs.Add(Disc.Create(kind, Vec2.FromAngle(rotation + sixty * 0.5 + k * sixty) * betweenRadius, board));
            }

            return discs.ToArray();
        }

        /// <summary>
        /// The opening layout turned so that the player breaking from <paramref name="seat"/> sees exactly what the
        /// breaker from seat 0 sees. The turn is a swap of coordinates, not a rotation by an angle: the break is
        /// chaotic enough that rounding a coin by a hair changes how it plays, and every breaker should get the
        /// same pack.
        /// </summary>
        public static Disc[] ForBreaker(BoardSpec board, int seat)
        {
            Disc[] discs = Create(board);
            int turns = ((seat % BoardSpec.SeatCount) + BoardSpec.SeatCount) % BoardSpec.SeatCount;
            for (int t = 0; t < turns; t++)
            {
                for (int i = 0; i < discs.Length; i++)
                {
                    Vec2 p = discs[i].Position;
                    discs[i] = Disc.Create(discs[i].Kind, new Vec2(-p.Y, p.X), board);   // a quarter turn counter-clockwise, as the seats go
                }
            }

            return discs;
        }
    }
}
