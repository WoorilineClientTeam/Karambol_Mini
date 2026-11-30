using System;

namespace Karambol.Core
{
    /// <summary>
    /// Where a coin returned to the board goes: the centre spot, or if that is taken, the nearest free spot
    /// around it (searched ring by ring, in a fixed order so every peer picks the same one).
    /// </summary>
    public static class CenterPlacement
    {
        /// <param name="ignoreIndex">A disc to ignore when checking for overlap (the striker, which is about to be moved anyway).</param>
        public static Vec2 FindSpot(CarromSimulation sim, double radius, int ignoreIndex)
        {
            BoardSpec board = sim.Board;
            if (IsFree(sim, Vec2.Zero, radius, ignoreIndex))
            {
                return Vec2.Zero;
            }

            double step = radius * 0.5;
            double maxRing = board.HalfSize - radius;
            for (int ring = 1; ring * step <= maxRing; ring++)
            {
                double r = ring * step;
                int count = Math.Max(6, (int)Math.Ceiling(2 * Math.PI * r / step));
                for (int k = 0; k < count; k++)
                {
                    // Start at +Y and alternate sides, so neither side of the board is favoured.
                    int j = (k + 1) / 2 * (k % 2 == 0 ? 1 : -1);
                    Vec2 p = Vec2.FromAngle(Math.PI / 2 + j * 2 * Math.PI / count) * r;
                    if (board.IsInsidePlayingArea(p, radius) && IsFree(sim, p, radius, ignoreIndex))
                    {
                        return p;
                    }
                }
            }

            return Vec2.Zero;
        }

        /// <summary>Puts a pocketed disc back on the board at <see cref="FindSpot"/>, at rest.</summary>
        public static Vec2 ReturnToBoard(CarromSimulation sim, int index)
        {
            Disc d = sim[index];
            Vec2 spot = FindSpot(sim, d.Radius, sim.StrikerIndex);
            d.State = DiscState.OnBoard;
            d.PocketIndex = -1;
            d.Position = spot;
            d.Velocity = Vec2.Zero;
            sim.SetDisc(index, d);
            return spot;
        }

        private static bool IsFree(CarromSimulation sim, Vec2 p, double radius, int ignoreIndex) =>
            !StrikerPlacement.OverlapsDisc(sim, p, radius, ignoreIndex);
    }
}
