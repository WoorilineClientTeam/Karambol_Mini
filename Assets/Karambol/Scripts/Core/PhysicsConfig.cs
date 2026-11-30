using System;

namespace Karambol.Core
{
    /// <summary>
    /// Tuning values for the simulation. The defaults are a starting point for feel tuning, not measured values.
    /// </summary>
    [Serializable]
    public sealed class PhysicsConfig
    {
        /// <summary>Fixed simulation step in seconds. Collisions inside a step are found exactly, so this mostly sets friction accuracy.</summary>
        public double TimeStep = 1.0 / 240.0;

        /// <summary>
        /// Sliding friction on the powdered board, as a constant deceleration (m/s^2). At 0.9 a striker at
        /// half power slides about 1.5 m before stopping. The game sets it from the player's powder setting
        /// (<see cref="BoardPowder"/>); 0.9 is the middle amount.
        /// </summary>
        public double TableDeceleration = 0.9;

        /// <summary>
        /// Powder wiped off by each shot, as a factor on <see cref="TableDeceleration"/>: every shot on a board
        /// multiplies the friction of the shots after it by this, until the board is bare. A new board starts
        /// freshly powdered. 1 = no wear; <see cref="BoardPowder.WearFactor"/> converts from powder per shot.
        /// </summary>
        public double PowderWearFactor = 1;

        /// <summary>Coefficient of restitution between two discs.</summary>
        public double DiscRestitution = 0.9;

        /// <summary>
        /// Coefficient of restitution against the cushion. This, more than table friction, sets how lively the
        /// board feels: at 0.8 the standard break settles in about 1.7 s (0.7 gave about 1.5 s).
        /// </summary>
        public double CushionRestitution = 0.8;

        /// <summary>Coulomb friction coefficient along the cushion (how much a glancing bounce loses its sideways speed).</summary>
        public double CushionFriction = 0.1;

        /// <summary>Discs slower than this (m/s) are stopped.</summary>
        public double StopSpeed = 0.002;

        /// <summary>Striker speed at full power (m/s).</summary>
        public double MaxStrikerSpeed = 4.5;

        /// <summary>Safety cap on collision events handled in one step; the rest of the step is then advanced without them.</summary>
        public int MaxEventsPerStep = 256;

        /// <summary>Longest a shot may run before the caller should give up on it settling (seconds).</summary>
        public double MaxShotDuration = 30;

        public PhysicsConfig Clone() => (PhysicsConfig)MemberwiseClone();
    }
}
