using System;

namespace Karambol.Core
{
    /// <summary>
    /// Board geometry in metres, centred on the board middle (+X right, +Y away from seat 0).
    /// Defaults follow the ICF (International Carrom Federation) equipment specification.
    /// </summary>
    [Serializable]
    public sealed class BoardSpec
    {
        /// <summary>Half the width of the square playing surface (cushion inner edge). ICF: 74 cm square.</summary>
        public double HalfSize = 0.37;

        /// <summary>ICF: pocket diameter 5.1 cm.</summary>
        public double PocketRadius = 0.0255;

        /// <summary>ICF: carrom men 3.02-3.18 cm across, 5.0-5.5 g.</summary>
        public double CoinRadius = 0.0159;
        public double CoinMass = 0.0055;

        /// <summary>ICF: striker at most 4.13 cm across and 15 g.</summary>
        public double StrikerRadius = 0.02065;
        public double StrikerMass = 0.015;

        /// <summary>ICF: base lines are 10.15 cm in from the frame, 47 cm long, the two lines 3.18 cm apart.</summary>
        public double BaselineInset = 0.1015;
        public double BaselineWidth = 0.0318;
        public double BaselineLength = 0.47;

        /// <summary>ICF: base circles at the ends of the base lines, 3.18 cm across.</summary>
        public double BaseCircleRadius = 0.0159;

        /// <summary>ICF: centre circle 3.18 cm and outer circle 17 cm across.</summary>
        public double CenterCircleRadius = 0.0159;
        public double OuterCircleRadius = 0.085;

        /// <summary>Gap left between neighbouring coins in the opening layout, so contacts are not exactly tangent.</summary>
        public double LayoutGap = 1e-5;

        public const int SeatCount = 4;
        public const int PocketCount = 4;

        /// <summary>Distance from the board centre to the line the striker centre sits on (midway between the two base lines).</summary>
        public double StrikerLineDistance => HalfSize - BaselineInset - BaselineWidth * 0.5;

        /// <summary>Farthest the striker centre may sit from the middle of its base line (centred on a base circle).</summary>
        public double StrikerMaxOffset => BaselineLength * 0.5 - BaseCircleRadius;

        /// <summary>
        /// ICF: the striker must either cover a base circle completely or not touch it. Offsets up to this keep
        /// it clear of the circle.
        /// </summary>
        public double StrikerClearOfCircleOffset => StrikerMaxOffset - (StrikerRadius + BaseCircleRadius);

        /// <summary>From this offset out to <see cref="StrikerMaxOffset"/> the striker covers the base circle completely.</summary>
        public double StrikerCoversCircleOffset => StrikerMaxOffset - (StrikerRadius - BaseCircleRadius);

        /// <summary>Pockets touch both cushions at each corner.</summary>
        public double PocketCenterDistance => HalfSize - PocketRadius;

        /// <summary>Pocket centre. Index 0 = south-west, then counter-clockwise: 1 = south-east, 2 = north-east, 3 = north-west.</summary>
        public Vec2 PocketCenter(int index)
        {
            double d = PocketCenterDistance;
            switch (index)
            {
                case 0: return new Vec2(-d, -d);
                case 1: return new Vec2(d, -d);
                case 2: return new Vec2(d, d);
                case 3: return new Vec2(-d, d);
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>
        /// Seats go counter-clockwise from the south edge: 0 = south, 1 = east, 2 = north, 3 = west.
        /// A two-player game uses seats 0 and 2.
        /// </summary>
        public static Vec2 SeatForward(int seat)
        {
            switch (Mod(seat, SeatCount))
            {
                case 0: return new Vec2(0, 1);
                case 1: return new Vec2(-1, 0);
                case 2: return new Vec2(0, -1);
                default: return new Vec2(1, 0);
            }
        }

        /// <summary>The seated player's right-hand direction.</summary>
        public static Vec2 SeatRight(int seat)
        {
            Vec2 f = SeatForward(seat);
            return new Vec2(f.Y, -f.X);
        }

        /// <summary>World angle (radians, CCW from +X) of the seat's forward direction.</summary>
        public static double SeatForwardAngle(int seat) => Math.PI * 0.5 + Mod(seat, SeatCount) * Math.PI * 0.5;

        /// <summary>
        /// Striker centre for a seat. <paramref name="offset"/> is metres to the player's right of the base line middle,
        /// clamped to the legal range.
        /// </summary>
        public Vec2 StrikerPosition(int seat, double offset)
        {
            double max = StrikerMaxOffset;
            double o = Math.Max(-max, Math.Min(max, offset));
            return SeatForward(seat) * -StrikerLineDistance + SeatRight(seat) * o;
        }

        public bool IsInsidePlayingArea(Vec2 position, double radius, double tolerance = 1e-9)
        {
            double limit = HalfSize - radius + tolerance;
            return Math.Abs(position.X) <= limit && Math.Abs(position.Y) <= limit;
        }

        private static int Mod(int value, int m)
        {
            int r = value % m;
            return r < 0 ? r + m : r;
        }
    }
}
