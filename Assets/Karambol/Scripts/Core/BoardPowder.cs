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
    /// </summary>
    public static class BoardPowder
    {
        /// <summary>The usual amount; gives the default <see cref="PhysicsConfig.TableDeceleration"/>.</summary>
        public const double Default = 0.5;

        /// <summary>Friction with almost no powder (m/s^2).</summary>
        public const double LightDeceleration = 1.8;

        /// <summary>Friction on a heavily powdered board (m/s^2).</summary>
        public const double HeavyDeceleration = 0.45;

        /// <summary>Board friction (m/s^2) for an amount of powder. Out-of-range amounts are clamped.</summary>
        public static double ToDeceleration(double powder)
        {
            double p = double.IsNaN(powder) ? Default : Math.Max(0, Math.Min(1, powder));
            return LightDeceleration * Math.Pow(HeavyDeceleration / LightDeceleration, p);
        }

        /// <summary>How far a disc slides compared with the default amount (slide distance goes as 1 / friction).</summary>
        public static double SlideFactor(double powder) => ToDeceleration(Default) / ToDeceleration(powder);
    }
}
