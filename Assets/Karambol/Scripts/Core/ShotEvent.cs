namespace Karambol.Core
{
    public enum ShotEventType : byte
    {
        /// <summary>Two discs collided. <see cref="ShotEvent.Other"/> is the second disc index.</summary>
        DiscHit,

        /// <summary>A disc bounced off a cushion. <see cref="ShotEvent.Other"/> is the side: 0 = south, 1 = east, 2 = north, 3 = west.</summary>
        CushionHit,

        /// <summary>A disc fell into a pocket. <see cref="ShotEvent.Other"/> is the pocket index.</summary>
        Pocketed,
    }

    /// <summary>
    /// Something that happened during a shot, in time order. The rules use it (first contact, pocketing order)
    /// and so do sound and effects (impact speed).
    /// </summary>
    public readonly struct ShotEvent
    {
        public readonly double Time;
        public readonly ShotEventType Type;
        public readonly int Disc;
        public readonly int Other;

        /// <summary>Where it happened (contact point, or the disc centre for a pocket).</summary>
        public readonly Vec2 Point;

        /// <summary>Closing speed along the contact normal (m/s), or the disc speed when pocketed.</summary>
        public readonly double ImpactSpeed;

        public ShotEvent(double time, ShotEventType type, int disc, int other, Vec2 point, double impactSpeed)
        {
            Time = time;
            Type = type;
            Disc = disc;
            Other = other;
            Point = point;
            ImpactSpeed = impactSpeed;
        }

        public override string ToString() => $"{Time:0.0000}s {Type} {Disc}->{Other} at {Point} ({ImpactSpeed:0.###} m/s)";
    }
}
