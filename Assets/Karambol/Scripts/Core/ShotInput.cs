using System;

namespace Karambol.Core
{
    /// <summary>
    /// A shot as the player makes it, in the seat's own frame. This is all a replay or a network peer
    /// needs to reproduce the shot.
    /// </summary>
    [Serializable]
    public readonly struct ShotInput
    {
        public readonly int Seat;

        /// <summary>Striker offset along the base line, metres to the player's right of its middle.</summary>
        public readonly double Offset;

        /// <summary>Aim in radians from straight ahead; positive turns to the player's left (counter-clockwise).</summary>
        public readonly double Angle;

        /// <summary>0 to 1, scaled by <see cref="PhysicsConfig.MaxStrikerSpeed"/>.</summary>
        public readonly double Power;

        public ShotInput(int seat, double offset, double angle, double power)
        {
            Seat = seat;
            Offset = offset;
            Angle = angle;
            Power = power;
        }

        public double WorldAngle => BoardSpec.SeatForwardAngle(Seat) + Angle;

        public Vec2 StrikerVelocity(PhysicsConfig physics)
        {
            double p = Math.Max(0, Math.Min(1, Power));
            return Vec2.FromAngle(WorldAngle) * (p * physics.MaxStrikerSpeed);
        }

        public override string ToString() => $"seat {Seat}, offset {Offset:0.####} m, angle {Angle:0.####} rad, power {Power:0.###}";
    }
}
