using System;
using System.Collections.Generic;

namespace Karambol.Core
{
    /// <summary>
    /// Deterministic 2D simulation of the discs on the board.
    /// <para>
    /// Each fixed step applies half the table friction, then advances the discs in straight lines while
    /// handling every collision at the exact time it happens (disc-disc, disc-cushion, disc entering a pocket),
    /// then applies the other half of the friction. Finding collision times exactly means a fast striker can
    /// never tunnel through a coin, whatever the step size.
    /// </para>
    /// <para>
    /// No UnityEngine types and no unordered collections are used, so the same input gives the same output
    /// on the same platform, and the simulation can run on a worker thread (AI search) or headless (tests).
    /// </para>
    /// </summary>
    public sealed class CarromSimulation
    {
        private enum HitKind : byte
        {
            None,
            Disc,
            Cushion,
            Pocket,
        }

        private const int South = 0;
        private const int East = 1;
        private const int North = 2;
        private const int West = 3;

        private readonly BoardSpec board;
        private readonly PhysicsConfig physics;
        private readonly List<ShotEvent> events = new List<ShotEvent>(64);
        private Disc[] discs = new Disc[24];
        private int count;

        // Worn friction for the current shot, recomputed only when one of its inputs changes.
        private double frictionFresh = double.NaN;
        private double frictionWear = double.NaN;
        private int frictionShots = -1;
        private double friction;

        public CarromSimulation(BoardSpec board, PhysicsConfig physics, IEnumerable<Disc> initialDiscs = null)
        {
            this.board = board ?? throw new ArgumentNullException(nameof(board));
            this.physics = physics ?? throw new ArgumentNullException(nameof(physics));
            StrikerIndex = -1;
            if (initialDiscs != null)
            {
                foreach (Disc disc in initialDiscs)
                {
                    AddDisc(disc);
                }
            }
        }

        public BoardSpec Board => board;
        public PhysicsConfig Physics => physics;

        /// <summary>Seconds simulated since the last <see cref="BeginShot"/> (or since creation).</summary>
        public double Time { get; private set; }

        public int DiscCount => count;

        /// <summary>Index of the striker, or -1 before it has been placed.</summary>
        public int StrikerIndex { get; private set; }

        /// <summary>
        /// Shots begun since this board was laid out (freshly powdered). Each one wipes a little powder off for the
        /// shots after it (<see cref="PhysicsConfig.PowderWearFactor"/>). Snapshots carry it, so replicas agree.
        /// </summary>
        public int ShotsOnBoard { get; set; }

        /// <summary>Table friction the discs feel now: the board's friction worn by the shots before this one.</summary>
        public double TableDeceleration
        {
            get
            {
                int shots = Math.Max(0, ShotsOnBoard - 1);
                if (shots != frictionShots || physics.TableDeceleration != frictionFresh || physics.PowderWearFactor != frictionWear)
                {
                    frictionShots = shots;
                    frictionFresh = physics.TableDeceleration;
                    frictionWear = physics.PowderWearFactor;
                    friction = BoardPowder.Worn(frictionFresh, frictionWear, shots);
                }

                return friction;
            }
        }

        /// <summary>Table friction the next shot will be played with (for planning shots).</summary>
        public double NextShotTableDeceleration => BoardPowder.Worn(physics.TableDeceleration, physics.PowderWearFactor, ShotsOnBoard);

        /// <summary>Everything that happened since the last <see cref="BeginShot"/> or <see cref="ClearEvents"/>, in time order.</summary>
        public IReadOnlyList<ShotEvent> Events => events;

        public Disc this[int index]
        {
            get
            {
                if ((uint)index >= (uint)count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }

                return discs[index];
            }
        }

        public bool IsSettled
        {
            get
            {
                for (int i = 0; i < count; i++)
                {
                    if (discs[i].IsMoving)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        public int AddDisc(Disc disc)
        {
            if (count == discs.Length)
            {
                Array.Resize(ref discs, count * 2);
            }

            if (disc.Kind == DiscKind.Striker && StrikerIndex < 0)
            {
                StrikerIndex = count;
            }

            discs[count] = disc;
            return count++;
        }

        public void SetDisc(int index, Disc disc)
        {
            if ((uint)index >= (uint)count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            discs[index] = disc;
        }

        /// <summary>Puts the striker at rest on a seat's base line, adding it the first time.</summary>
        public int PlaceStriker(int seat, double offset)
        {
            Disc striker = Disc.Create(DiscKind.Striker, board.StrikerPosition(seat, offset), board);
            if (StrikerIndex < 0)
            {
                return AddDisc(striker);
            }

            discs[StrikerIndex] = striker;
            return StrikerIndex;
        }

        /// <summary>
        /// Starts a shot: resets the shot clock and event log, places the striker and gives it its velocity. The shot
        /// is counted on the board, so the powder it wipes off slows the shots after it.
        /// </summary>
        public void BeginShot(ShotInput shot)
        {
            events.Clear();
            Time = 0;
            ShotsOnBoard++;
            int striker = PlaceStriker(shot.Seat, shot.Offset);
            discs[striker].Velocity = shot.StrikerVelocity(physics);
        }

        public void ClearEvents() => events.Clear();

        /// <summary>
        /// Replaces every disc with <paramref name="state"/> (at rest), e.g. from a network snapshot. The striker
        /// is found again by kind. Clears the shot clock and event log; <see cref="ShotsOnBoard"/> is left to the caller.
        /// </summary>
        public void Restore(IReadOnlyList<Disc> state)
        {
            if (discs.Length < state.Count)
            {
                discs = new Disc[state.Count];
            }

            count = state.Count;
            StrikerIndex = -1;
            for (int i = 0; i < count; i++)
            {
                Disc d = state[i];
                d.Velocity = Vec2.Zero;
                discs[i] = d;
                if (d.Kind == DiscKind.Striker && StrikerIndex < 0)
                {
                    StrikerIndex = i;
                }
            }

            Time = 0;
            events.Clear();
        }

        /// <summary>Copy of every disc, for snapshots.</summary>
        public Disc[] CopyDiscs()
        {
            var copy = new Disc[count];
            Array.Copy(discs, copy, count);
            return copy;
        }

        /// <summary>Stops every disc where it is. For giving up on a shot that runs past its time limit.</summary>
        public void StopAllDiscs()
        {
            for (int i = 0; i < count; i++)
            {
                discs[i].Velocity = Vec2.Zero;
            }
        }

        /// <summary>Steps until every disc has stopped. Returns false if <paramref name="maxDuration"/> ran out first.</summary>
        public bool RunUntilSettled(double maxDuration)
        {
            double end = Time + maxDuration;
            while (!IsSettled)
            {
                if (Time >= end)
                {
                    return false;
                }

                Step();
            }

            return true;
        }

        public bool RunUntilSettled() => RunUntilSettled(physics.MaxShotDuration);

        /// <summary>Advances one fixed step of <see cref="PhysicsConfig.TimeStep"/> seconds.</summary>
        public void Step()
        {
            double h = physics.TimeStep;
            ApplyFriction(h * 0.5);
            AdvanceWithCollisions(h);
            ApplyFriction(h * 0.5);
            Time += h;
        }

        public double TotalKineticEnergy()
        {
            double energy = 0;
            for (int i = 0; i < count; i++)
            {
                if (discs[i].IsOnBoard)
                {
                    energy += 0.5 * discs[i].Mass * discs[i].Velocity.LengthSquared;
                }
            }

            return energy;
        }

        /// <summary>Independent copy for trying shots without touching this one (AI search, aim preview).</summary>
        public CarromSimulation Clone()
        {
            var copy = new CarromSimulation(board, physics)
            {
                discs = (Disc[])discs.Clone(),
                count = count,
                StrikerIndex = StrikerIndex,
                Time = Time,
                ShotsOnBoard = ShotsOnBoard,
            };
            copy.events.AddRange(events);
            return copy;
        }

        private void ApplyFriction(double dt)
        {
            double dv = TableDeceleration * dt;
            for (int i = 0; i < count; i++)
            {
                ref Disc d = ref discs[i];
                if (!d.IsMoving)
                {
                    continue;
                }

                double speed = d.Velocity.Length;
                double newSpeed = speed - dv;
                d.Velocity = newSpeed <= physics.StopSpeed ? Vec2.Zero : d.Velocity * (newSpeed / speed);
            }
        }

        private void AdvanceWithCollisions(double h)
        {
            double remaining = h;
            double elapsed = 0;
            int handled = 0;

            while (remaining > 0)
            {
                if (handled >= physics.MaxEventsPerStep)
                {
                    // Safety valve for pathological contact chains: finish the step without events,
                    // then make sure nothing ended up outside the cushions.
                    Move(remaining);
                    KeepInsideCushions(Time + h);
                    return;
                }

                if (!FindEarliestHit(remaining, out double t, out HitKind kind, out int a, out int b))
                {
                    Move(remaining);
                    return;
                }

                if (t > 0)
                {
                    Move(t);
                    remaining -= t;
                    elapsed += t;
                }

                Resolve(kind, a, b, Time + elapsed);
                handled++;
            }
        }

        private void Move(double dt)
        {
            for (int i = 0; i < count; i++)
            {
                ref Disc d = ref discs[i];
                if (d.IsMoving)
                {
                    d.Position = d.Position + d.Velocity * dt;
                }
            }
        }

        /// <summary>Earliest hit strictly before <paramref name="maxTime"/>, assuming straight-line motion.</summary>
        private bool FindEarliestHit(double maxTime, out double bestTime, out HitKind bestKind, out int bestA, out int bestB)
        {
            bestTime = maxTime;
            bestKind = HitKind.None;
            bestA = -1;
            bestB = -1;

            for (int i = 0; i < count; i++)
            {
                ref readonly Disc di = ref discs[i];
                if (!di.IsOnBoard)
                {
                    continue;
                }

                bool movingI = di.IsMoving;
                if (movingI)
                {
                    double limit = board.HalfSize - di.Radius;
                    double tx = CushionTime(di.Position.X, di.Velocity.X, limit);
                    if (tx < bestTime)
                    {
                        bestTime = tx;
                        bestKind = HitKind.Cushion;
                        bestA = i;
                        bestB = di.Velocity.X > 0 ? East : West;
                    }

                    double ty = CushionTime(di.Position.Y, di.Velocity.Y, limit);
                    if (ty < bestTime)
                    {
                        bestTime = ty;
                        bestKind = HitKind.Cushion;
                        bestA = i;
                        bestB = di.Velocity.Y > 0 ? North : South;
                    }

                    for (int p = 0; p < BoardSpec.PocketCount; p++)
                    {
                        double tp = TimeToEnterPocket(di.Position - board.PocketCenter(p), di.Velocity, board.PocketRadius);
                        if (tp < bestTime)
                        {
                            bestTime = tp;
                            bestKind = HitKind.Pocket;
                            bestA = i;
                            bestB = p;
                        }
                    }
                }

                for (int j = i + 1; j < count; j++)
                {
                    ref readonly Disc dj = ref discs[j];
                    if (!dj.IsOnBoard || (!movingI && !dj.IsMoving))
                    {
                        continue;
                    }

                    double tc = TimeToContact(dj.Position - di.Position, dj.Velocity - di.Velocity, di.Radius + dj.Radius);
                    if (tc < bestTime)
                    {
                        bestTime = tc;
                        bestKind = HitKind.Disc;
                        bestA = i;
                        bestB = j;
                    }
                }
            }

            return bestKind != HitKind.None;
        }

        private static double CushionTime(double position, double velocity, double limit)
        {
            if (velocity > 0)
            {
                return position >= limit ? 0 : (limit - position) / velocity;
            }

            if (velocity < 0)
            {
                return position <= -limit ? 0 : (-limit - position) / velocity;
            }

            return double.PositiveInfinity;
        }

        /// <summary>When the disc centre crosses into the pocket circle. A centre already inside falls at once.</summary>
        private static double TimeToEnterPocket(Vec2 offset, Vec2 velocity, double radius)
        {
            double c = offset.LengthSquared - radius * radius;
            return c <= 0 ? 0 : SmallerRoot(offset, velocity, c);
        }

        /// <summary>When two discs touch. Already touching or overlapping counts only while they are closing.</summary>
        private static double TimeToContact(Vec2 offset, Vec2 relativeVelocity, double radiusSum)
        {
            double c = offset.LengthSquared - radiusSum * radiusSum;
            if (c <= 0)
            {
                return Vec2.Dot(offset, relativeVelocity) < 0 ? 0 : double.PositiveInfinity;
            }

            return SmallerRoot(offset, relativeVelocity, c);
        }

        /// <summary>
        /// Smaller root of |offset + velocity*t|^2 = r^2 with c = |offset|^2 - r^2 &gt; 0, or +inf if the point
        /// is not moving closer or misses. Written as c / (-b + sqrt(b^2 - ac)) to avoid cancellation near contact.
        /// </summary>
        private static double SmallerRoot(Vec2 offset, Vec2 velocity, double c)
        {
            double b = Vec2.Dot(offset, velocity);
            if (b >= 0)
            {
                return double.PositiveInfinity;
            }

            double a = velocity.LengthSquared;
            double discriminant = b * b - a * c;
            if (discriminant < 0)
            {
                return double.PositiveInfinity;
            }

            return c / (-b + Math.Sqrt(discriminant));
        }

        private void Resolve(HitKind kind, int a, int b, double time)
        {
            switch (kind)
            {
                case HitKind.Disc:
                    ResolveDiscs(a, b, time);
                    break;
                case HitKind.Cushion:
                    ResolveCushion(a, b, time);
                    break;
                case HitKind.Pocket:
                    ResolvePocket(a, b, time);
                    break;
            }
        }

        private void ResolveDiscs(int a, int b, double time)
        {
            ref Disc da = ref discs[a];
            ref Disc db = ref discs[b];

            Vec2 delta = db.Position - da.Position;
            double distance = delta.Length;
            Vec2 normal = distance > 0 ? delta / distance : Vec2.UnitX;
            double closing = Vec2.Dot(da.Velocity - db.Velocity, normal);

            double invA = 1.0 / da.Mass;
            double invB = 1.0 / db.Mass;
            double invSum = invA + invB;

            if (closing > 0)
            {
                double impulse = (1 + physics.DiscRestitution) * closing / invSum;
                da.Velocity = da.Velocity - normal * (impulse * invA);
                db.Velocity = db.Velocity + normal * (impulse * invB);
            }

            // Undo any overlap left by rounding, split by inverse mass.
            double overlap = da.Radius + db.Radius - distance;
            if (overlap > 0)
            {
                da.Position = da.Position - normal * (overlap * invA / invSum);
                db.Position = db.Position + normal * (overlap * invB / invSum);
            }

            events.Add(new ShotEvent(time, ShotEventType.DiscHit, a, b, da.Position + normal * da.Radius, Math.Max(0, closing)));
        }

        private void ResolveCushion(int index, int side, double time)
        {
            ref Disc d = ref discs[index];
            double limit = board.HalfSize - d.Radius;
            double e = physics.CushionRestitution;
            double mu = physics.CushionFriction;
            double x = d.Position.X;
            double y = d.Position.Y;
            double vx = d.Velocity.X;
            double vy = d.Velocity.Y;
            double into;
            Vec2 point;

            switch (side)
            {
                case East:
                    into = Math.Max(0, vx);
                    vx = -e * into + Math.Min(0, vx);
                    vy = SlowTangent(vy, mu * (1 + e) * into);
                    x = Math.Min(x, limit);
                    point = new Vec2(board.HalfSize, y);
                    break;
                case West:
                    into = Math.Max(0, -vx);
                    vx = e * into + Math.Max(0, vx);
                    vy = SlowTangent(vy, mu * (1 + e) * into);
                    x = Math.Max(x, -limit);
                    point = new Vec2(-board.HalfSize, y);
                    break;
                case North:
                    into = Math.Max(0, vy);
                    vy = -e * into + Math.Min(0, vy);
                    vx = SlowTangent(vx, mu * (1 + e) * into);
                    y = Math.Min(y, limit);
                    point = new Vec2(x, board.HalfSize);
                    break;
                default:
                    into = Math.Max(0, -vy);
                    vy = e * into + Math.Max(0, vy);
                    vx = SlowTangent(vx, mu * (1 + e) * into);
                    y = Math.Max(y, -limit);
                    point = new Vec2(x, -board.HalfSize);
                    break;
            }

            d.Position = new Vec2(x, y);
            d.Velocity = new Vec2(vx, vy);
            events.Add(new ShotEvent(time, ShotEventType.CushionHit, index, side, point, into));
        }

        private static double SlowTangent(double tangent, double maxChange)
        {
            if (Math.Abs(tangent) <= maxChange)
            {
                return 0;
            }

            return tangent - Math.Sign(tangent) * maxChange;
        }

        private void ResolvePocket(int index, int pocket, double time)
        {
            ref Disc d = ref discs[index];
            double speed = d.Velocity.Length;
            d.State = DiscState.Pocketed;
            d.PocketIndex = pocket;
            d.Velocity = Vec2.Zero;
            events.Add(new ShotEvent(time, ShotEventType.Pocketed, index, pocket, d.Position, speed));
        }

        private void KeepInsideCushions(double time)
        {
            for (int i = 0; i < count; i++)
            {
                ref Disc d = ref discs[i];
                if (!d.IsOnBoard)
                {
                    continue;
                }

                double limit = board.HalfSize - d.Radius;
                if (d.Position.X > limit) ResolveCushion(i, East, time);
                if (d.Position.X < -limit) ResolveCushion(i, West, time);
                if (d.Position.Y > limit) ResolveCushion(i, North, time);
                if (d.Position.Y < -limit) ResolveCushion(i, South, time);
            }
        }
    }
}
