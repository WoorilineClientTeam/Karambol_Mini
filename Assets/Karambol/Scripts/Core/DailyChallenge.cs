using System;
using System.Collections.Generic;

namespace Karambol.Core
{
    /// <summary>
    /// The day's trick-shot challenge: a few coins scattered over the board (no queen), the same for everyone on the
    /// same date, to pocket in as few strokes as possible, played as solo (any side). Within <see cref="Par"/>
    /// strokes it counts as cleared.
    /// </summary>
    public static class DailyChallenge
    {
        public const int Coins = 6;

        /// <summary>Strokes allowed for a clear: one per coin and a few spare.</summary>
        public const int Par = Coins + 3;

        /// <summary>The date as yyyymmdd (the device's local date).</summary>
        public static int DayOf(DateTime date) => date.Year * 10000 + date.Month * 100 + date.Day;

        /// <summary>
        /// The striker on the south base line and <see cref="Coins"/> coins, white and black in turn, at spots drawn
        /// from the day: inside the base lines, clear of the pockets' approaches, the centre circle and each other.
        /// </summary>
        public static Disc[] Layout(BoardSpec board, int day)
        {
            var random = new Random(unchecked(day * 7919 + 17));
            var discs = new List<Disc> { Disc.Create(DiscKind.Striker, board.StrikerPosition(0, 0), board) };
            double reach = board.StrikerLineDistance - board.BaselineWidth - board.CoinRadius;   // inside every base line
            double gap = board.CoinRadius * 4;
            var spots = new List<Vec2>();
            int tries = 0;
            while (spots.Count < Coins && tries++ < 5000)
            {
                var p = new Vec2((random.NextDouble() * 2 - 1) * reach, (random.NextDouble() * 2 - 1) * reach);
                if (p.Length < board.OuterCircleRadius * 0.6) continue;                     // not stacked in the middle
                if (Math.Abs(Math.Abs(p.X) - Math.Abs(p.Y)) < board.CoinRadius * 3) continue;   // off the diagonals to the pockets
                bool clear = true;
                foreach (Vec2 q in spots) if ((p - q).Length < gap) { clear = false; break; }
                if (clear) spots.Add(p);
            }

            for (int i = 0; i < spots.Count; i++)
            {
                discs.Add(Disc.Create(i % 2 == 0 ? DiscKind.White : DiscKind.Black, spots[i], board));
            }

            return discs.ToArray();
        }
    }
}
