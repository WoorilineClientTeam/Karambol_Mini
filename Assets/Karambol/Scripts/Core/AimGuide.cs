using System;

namespace Karambol.Core
{
    public enum AimHitKind : byte
    {
        None,
        Disc,
        Cushion,
        Pocket,
    }

    /// <summary>What the striker meets first along an aim line, and where things head afterwards.</summary>
    public readonly struct AimPrediction
    {
        public readonly AimHitKind Kind;

        /// <summary>Striker centre at the moment of the first hit.</summary>
        public readonly Vec2 Contact;

        /// <summary>Disc index for <see cref="AimHitKind.Disc"/>, cushion side for <see cref="AimHitKind.Cushion"/>, pocket index for <see cref="AimHitKind.Pocket"/>; otherwise -1.</summary>
        public readonly int Target;

        /// <summary>Unit direction the hit disc sets off in (disc hits only).</summary>
        public readonly Vec2 TargetDirection;

        /// <summary>Unit direction the striker carries on in after the hit (zero if it stops or is pocketed).</summary>
        public readonly Vec2 StrikerDirection;

        public AimPrediction(AimHitKind kind, Vec2 contact, int target, Vec2 targetDirection, Vec2 strikerDirection)
        {
            Kind = kind;
            Contact = contact;
            Target = target;
            TargetDirection = targetDirection;
            StrikerDirection = strikerDirection;
        }
    }

    /// <summary>
    /// First-hit aiming guide. Uses the same contact geometry, masses, restitution and cushion friction as
    /// <see cref="CarromSimulation"/>, so the directions it shows are the ones the shot will take at that first hit.
    /// Table friction slows discs but never turns them, so it does not change these directions; cushion friction
    /// takes a share of the run into the cushion off the run along it, which depends on the direction only.
    /// </summary>
    public static class AimGuide
    {
        public static AimPrediction Predict(CarromSimulation sim, Vec2 origin, Vec2 direction, double radius, double mass, int ignoreIndex)
        {
            BoardSpec board = sim.Board;
            PhysicsConfig physics = sim.Physics;
            Vec2 dir = direction.Normalized;
            if (dir == Vec2.Zero)
            {
                return new AimPrediction(AimHitKind.None, origin, -1, Vec2.Zero, Vec2.Zero);
            }

            double best = double.PositiveInfinity;
            AimHitKind kind = AimHitKind.None;
            int target = -1;

            for (int i = 0; i < sim.DiscCount; i++)
            {
                if (i == ignoreIndex || !sim[i].IsOnBoard)
                {
                    continue;
                }

                double t = RayCircle(origin, dir, sim[i].Position, radius + sim[i].Radius);
                if (t < best)
                {
                    best = t;
                    kind = AimHitKind.Disc;
                    target = i;
                }
            }

            for (int p = 0; p < BoardSpec.PocketCount; p++)
            {
                double t = RayCircle(origin, dir, board.PocketCenter(p), board.PocketRadius);
                if (t < best)
                {
                    best = t;
                    kind = AimHitKind.Pocket;
                    target = p;
                }
            }

            double limit = board.HalfSize - radius;
            CushionCandidate(origin.X, dir.X, limit, 1, 3, ref best, ref kind, ref target);
            CushionCandidate(origin.Y, dir.Y, limit, 2, 0, ref best, ref kind, ref target);

            Vec2 contact = origin + dir * best;
            switch (kind)
            {
                case AimHitKind.Disc:
                {
                    Disc hit = sim[target];
                    Vec2 normal = (hit.Position - contact).Normalized;
                    double closing = Vec2.Dot(dir, normal);
                    double e = physics.DiscRestitution;
                    double normalAfter = closing * (mass - e * hit.Mass) / (mass + hit.Mass);
                    Vec2 strikerAfter = dir - normal * closing + normal * normalAfter;
                    return new AimPrediction(kind, contact, target, normal, strikerAfter.Normalized);
                }

                case AimHitKind.Cushion:
                {
                    Vec2 after = AfterCushion(dir, target == 1 || target == 3, physics);
                    return new AimPrediction(kind, contact, target, Vec2.Zero, after.Normalized);
                }

                case AimHitKind.Pocket:
                    return new AimPrediction(kind, contact, target, Vec2.Zero, Vec2.Zero);

                default:
                    return new AimPrediction(AimHitKind.None, origin, -1, Vec2.Zero, Vec2.Zero);
            }
        }

        /// <summary>
        /// Velocity after a cushion for <paramref name="velocity"/> into it, as CarromSimulation.ResolveCushion
        /// does: the run into the cushion comes back at the restitution, and the run along it loses
        /// friction x (1 + restitution) x the run into it, stopping when that is more than it has.
        /// </summary>
        public static Vec2 AfterCushion(Vec2 velocity, bool sideCushion, PhysicsConfig physics)
        {
            double e = physics.CushionRestitution;
            double slow = physics.CushionFriction * (1 + e);
            if (sideCushion)
            {
                return new Vec2(-e * velocity.X, SlowAlong(velocity.Y, slow * Math.Abs(velocity.X)));
            }

            return new Vec2(SlowAlong(velocity.X, slow * Math.Abs(velocity.Y)), -e * velocity.Y);
        }

        private static double SlowAlong(double along, double change) => Math.Abs(along) <= change ? 0 : along - Math.Sign(along) * change;

        /// <summary>Overload for the simulation's own striker.</summary>
        public static AimPrediction PredictStriker(CarromSimulation sim, Vec2 direction)
        {
            Disc striker = sim[sim.StrikerIndex];
            return Predict(sim, striker.Position, direction, striker.Radius, striker.Mass, sim.StrikerIndex);
        }

        /// <summary>Distance along a unit ray to where it enters a circle, or +inf if it misses or starts inside.</summary>
        private static double RayCircle(Vec2 origin, Vec2 dir, Vec2 center, double radius)
        {
            Vec2 rel = center - origin;
            double c = rel.LengthSquared - radius * radius;
            if (c < 0)
            {
                return double.PositiveInfinity;
            }

            double b = Vec2.Dot(rel, dir);
            if (b <= 0)
            {
                return double.PositiveInfinity;
            }

            double discriminant = b * b - c;
            if (discriminant < 0)
            {
                return double.PositiveInfinity;
            }

            return c / (b + Math.Sqrt(discriminant));
        }

        private static void CushionCandidate(double position, double velocity, double limit, int positiveSide, int negativeSide, ref double best, ref AimHitKind kind, ref int target)
        {
            double t;
            int side;
            if (velocity > 0)
            {
                t = (limit - position) / velocity;
                side = positiveSide;
            }
            else if (velocity < 0)
            {
                t = (-limit - position) / velocity;
                side = negativeSide;
            }
            else
            {
                return;
            }

            if (t >= 0 && t < best)
            {
                best = t;
                kind = AimHitKind.Cushion;
                target = side;
            }
        }
    }
}
