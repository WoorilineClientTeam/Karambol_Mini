using System;

namespace Karambol.Core
{
    /// <summary>Turns a slingshot pull into a <see cref="ShotInput"/>.</summary>
    public static class AimMath
    {
        /// <summary>Default limit on aim, just short of sideways: shots go forward from the base line.</summary>
        public const double DefaultMaxAngle = Math.PI / 2 - 0.05;

        /// <summary>Aim angle of a board direction relative to the seat's forward; positive is to the player's left.</summary>
        public static double AngleFromDirection(int seat, Vec2 direction)
        {
            Vec2 forward = BoardSpec.SeatForward(seat);
            return Math.Atan2(Vec2.Cross(forward, direction), Vec2.Dot(forward, direction));
        }

        /// <summary>Board direction of an aim angle for a seat.</summary>
        public static Vec2 DirectionFromAngle(int seat, double angle) => Vec2.FromAngle(BoardSpec.SeatForwardAngle(seat) + angle);

        /// <summary>
        /// The pointer is pulled back from the striker like a slingshot: the shot goes the opposite way, and
        /// the pull length over <paramref name="maxPull"/> is the power (capped at 1). Aim is clamped to
        /// +/- <paramref name="maxAngle"/> from straight ahead.
        /// </summary>
        public static ShotInput FromPull(int seat, double offset, Vec2 strikerPosition, Vec2 pointer, double maxPull, double maxAngle = DefaultMaxAngle)
        {
            Vec2 pull = strikerPosition - pointer;
            double length = pull.Length;
            double power = maxPull > 0 ? Math.Min(1, length / maxPull) : 0;
            double angle = length > 0 ? Math.Max(-maxAngle, Math.Min(maxAngle, AngleFromDirection(seat, pull))) : 0;
            return new ShotInput(seat, offset, angle, power);
        }
    }
}
