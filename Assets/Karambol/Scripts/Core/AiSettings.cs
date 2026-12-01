using System;

namespace Karambol.Core
{
    public enum AiDifficulty : byte
    {
        Easy,
        Normal,
        Hard,
    }

    /// <summary>How hard the AI looks for a shot and how accurately it plays it.</summary>
    [Serializable]
    public sealed class AiSettings
    {
        /// <summary>Most aimed "pot this coin in that pocket" shots to try, best-looking first.</summary>
        public int MaxPocketShots = 60;

        /// <summary>Plain spread shots (fixed angles) to try as well, for breaks and when nothing can be potted.</summary>
        public int MaxSpreadShots = 30;

        /// <summary>Power multiples tried for each aimed shot, relative to the estimated minimum.</summary>
        public double[] PowerMultipliers = { 1.0, 1.3, 1.7 };

        /// <summary>Small aim and power tweaks tried around this many of the best shots.</summary>
        public int RefineTop = 0;

        /// <summary>Best shots re-tried this many times with execution error, to prefer shots that still work when slightly off.</summary>
        public int RobustTop = 0;
        public int RobustSamples = 0;

        /// <summary>Picks at random among this many best shots (1 = always the best).</summary>
        public int PickAmongTop = 1;

        /// <summary>Execution error: standard deviation of the aim (radians) and of the power (fraction).</summary>
        public double AngleNoise = 0.006;
        public double PowerNoise = 0.05;

        /// <summary>Aim limit, the same as a human player's (StrikerController).</summary>
        public double MaxAimDegrees = 85;

        public static AiSettings For(AiDifficulty difficulty)
        {
            switch (difficulty)
            {
                case AiDifficulty.Easy:
                    return new AiSettings
                    {
                        MaxPocketShots = 20,
                        MaxSpreadShots = 15,
                        PowerMultipliers = new[] { 1.3 },
                        PickAmongTop = 4,
                        AngleNoise = 0.02,
                        PowerNoise = 0.12,
                    };
                case AiDifficulty.Hard:
                    // Hard's edge is its search (more shots, tweaks, preferring shots that survive error). Its hands
                    // are only a little steadier than Normal's, so it still misses about one shot in three and
                    // rarely clears a whole board in one visit.
                    return new AiSettings
                    {
                        MaxPocketShots = 120,
                        MaxSpreadShots = 45,
                        RefineTop = 3,
                        RobustTop = 5,
                        RobustSamples = 4,
                        AngleNoise = 0.005,
                        PowerNoise = 0.04,
                    };
                default:
                    return new AiSettings();
            }
        }
    }
}
