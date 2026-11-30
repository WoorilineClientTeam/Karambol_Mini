using System;

namespace Karambol.Core
{
    /// <summary>
    /// How much powder is on the board, from 0 (hardly any: the discs drag) to 1 (heavily powdered: they glide).
    /// Powder only lowers the sliding friction between the discs and the board, so it sets
    /// <see cref="PhysicsConfig.TableDeceleration"/>; bounces off discs and cushions do not change.
    /// <para>
    /// The scale is geometric, so equal steps change the slide distance by equal factors: the middle (0.5) is the
    /// default friction, 0 makes discs slide half as far and 1 twice as far.
    /// </para>
    /// <para>
    /// Play wipes powder off: each shot takes a fixed amount off the scale (<see cref="PhysicsConfig.PowderWearFactor"/>),
    /// so the board gets a little slower until it is bare, and the next board is powdered again.
    /// </para>
    /// </summary>
    public static class BoardPowder
    {
        /// <summary>The usual amount; gives the default <see cref="PhysicsConfig.TableDeceleration"/>.</summary>
        public const double Default = 0.5;

        /// <summary>Friction with almost no powder, i.e. a bare board (m/s^2).</summary>
        public const double LightDeceleration = 1.8;

        /// <summary>Friction on a heavily powdered board (m/s^2).</summary>
        public const double HeavyDeceleration = 0.45;

        /// <summary>
        /// Powder each shot wipes off, on the 0-1 scale. From the usual amount the board is bare after 50 shots;
        /// after 20 shots discs slide about 25% less than on the fresh board, after 40 about 45% less.
        /// </summary>
        public const double DefaultWearPerShot = 0.01;

        /// <summary>Board friction (m/s^2) for an amount of powder. Out-of-range amounts are clamped.</summary>
        public static double ToDeceleration(double powder)
        {
            double p = double.IsNaN(powder) ? Default : Math.Max(0, Math.Min(1, powder));
            return LightDeceleration * Math.Pow(HeavyDeceleration / LightDeceleration, p);
        }

        /// <summary>The amount of powder (0-1) that gives a friction; frictions outside the scale are clamped.</summary>
        public static double FromDeceleration(double friction)
        {
            if (double.IsNaN(friction)) return Default;
            if (friction >= LightDeceleration) return 0;
            if (friction <= HeavyDeceleration) return 1;
            return Math.Log(friction / LightDeceleration) / Math.Log(HeavyDeceleration / LightDeceleration);
        }

        /// <summary>How far a disc slides compared with the default amount (slide distance goes as 1 / friction).</summary>
        public static double SlideFactor(double powder) => ToDeceleration(Default) / ToDeceleration(powder);

        /// <summary>
        /// Friction factor per shot for wiping <paramref name="wearPerShot"/> of powder off each shot (on the
        /// geometric scale a fixed amount is a fixed factor). 0 gives 1: no wear.
        /// </summary>
        public static double WearFactor(double wearPerShot)
        {
            double w = double.IsNaN(wearPerShot) ? 0 : Math.Max(0, Math.Min(1, wearPerShot));
            return Math.Pow(LightDeceleration / HeavyDeceleration, w);
        }

        /// <summary>Powder per shot (0-1 scale) for a wear factor; the inverse of <see cref="WearFactor"/>.</summary>
        public static double WearPerShot(double wearFactor) =>
            wearFactor > 1 ? Math.Log(wearFactor) / Math.Log(LightDeceleration / HeavyDeceleration) : 0;

        /// <summary>
        /// Friction after <paramref name="shots"/> shots on a board powdered to <paramref name="fresh"/> friction,
        /// each multiplying it by <paramref name="wearFactor"/>, until the board is bare. Built by repeated
        /// multiplication rather than <see cref="Math.Pow"/> so every device gets bit-identical numbers.
        /// </summary>
        public static double Worn(double fresh, double wearFactor, int shots)
        {
            if (!(wearFactor > 1) || shots <= 0)
            {
                return fresh;
            }

            // A board set rougher than bare (developer tuning) has no powder to lose.
            double bare = Math.Max(fresh, LightDeceleration);
            double friction = fresh;
            for (int i = 0; i < shots && friction < bare; i++)
            {
                friction = Math.Min(friction * wearFactor, bare);
            }

            return friction;
        }
    }
}
