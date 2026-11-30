using System;

namespace Karambol.Core
{
    /// <summary>
    /// Where the striker may be put on a seat's base line: within the line, either fully covering a base
    /// circle or clear of it (ICF), and not on top of another disc.
    /// </summary>
    public static class StrikerPlacement
    {
        private const double Eps = 1e-9;

        public static bool IsLegalOffset(BoardSpec board, double offset)
        {
            double a = Math.Abs(offset);
            return a <= board.StrikerClearOfCircleOffset + Eps
                || (a >= board.StrikerCoversCircleOffset - Eps && a <= board.StrikerMaxOffset + Eps);
        }

        /// <summary>
        /// Nearest legal offset: clamped to the base line, and moved out of the band where the striker would
        /// only partly cover a base circle.
        /// </summary>
        public static double LegalizeOffset(BoardSpec board, double offset)
        {
            double sign = offset < 0 ? -1 : 1;
            double a = Math.Min(Math.Abs(offset), board.StrikerMaxOffset);
            double clear = board.StrikerClearOfCircleOffset;
            double cover = board.StrikerCoversCircleOffset;
            if (a > clear && a < cover)
            {
                a = a - clear <= cover - a ? clear : cover;
            }

            return sign * a;
        }

        /// <summary>True if a disc at <paramref name="position"/> would overlap any disc on the board except <paramref name="ignoreIndex"/>.</summary>
        public static bool OverlapsDisc(CarromSimulation sim, Vec2 position, double radius, int ignoreIndex)
        {
            for (int i = 0; i < sim.DiscCount; i++)
            {
                if (i == ignoreIndex)
                {
                    continue;
                }

                Disc d = sim[i];
                if (!d.IsOnBoard)
                {
                    continue;
                }

                double reach = radius + d.Radius - Eps;
                if (Vec2.DistanceSquared(position, d.Position) < reach * reach)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The striker may be shot from here: a legal offset and nothing in the way.</summary>
        public static bool IsClear(CarromSimulation sim, int seat, double offset)
        {
            BoardSpec board = sim.Board;
            return IsLegalOffset(board, offset)
                && !OverlapsDisc(sim, board.StrikerPosition(seat, offset), board.StrikerRadius, sim.StrikerIndex);
        }

        /// <summary>
        /// Clear offset nearest to <paramref name="desired"/>, searching outward along the base line in
        /// <paramref name="step"/> increments. False only when the whole line is blocked.
        /// </summary>
        public static bool TryFindClearOffset(CarromSimulation sim, int seat, double desired, out double offset, double step = 0.0005)
        {
            BoardSpec board = sim.Board;
            double start = LegalizeOffset(board, desired);
            double span = board.StrikerMaxOffset * 2;

            for (double d = 0; d <= span + step; d += step)
            {
                for (int side = 1; side >= -1; side -= 2)
                {
                    double candidate = LegalizeOffset(board, start + side * d);
                    if (IsClear(sim, seat, candidate))
                    {
                        offset = candidate;
                        return true;
                    }

                    if (d == 0)
                    {
                        break;
                    }
                }
            }

            offset = start;
            return false;
        }
    }
}
