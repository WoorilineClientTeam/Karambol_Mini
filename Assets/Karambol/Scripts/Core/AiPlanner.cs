using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Karambol.Core
{
    /// <summary>
    /// Finds a shot for the current player by trying candidates on copies of the board.
    /// <list type="number">
    /// <item>Aimed shots: for each coin the rules say is worth pocketing and each pocket with a clear path, the striker spots
    /// that can hit the coin's "ghost" point straight on, at a few powers from an estimate of what the coin needs.
    /// Spots on every side's base line are tried when the rules let the player pick a side (solo).</item>
    /// <item>Spread shots at fixed angles, for the break and for when nothing can be potted.</item>
    /// <item>Each candidate is played out to rest on a copy, the rules are applied, and the result is scored.</item>
    /// <item>Harder settings tweak the best shots and prefer ones that still work with a little error.</item>
    /// <item>The chosen shot is played with the difficulty's execution error.</item>
    /// </list>
    /// Work is done in <see cref="Step"/> calls with a time budget, so it can run a little each frame on any
    /// platform (no threads). The result depends only on the inputs and the seed, never on the budget.
    /// </summary>
    public sealed class AiPlanner
    {
        private enum Phase
        {
            Generate,
            Evaluate,
            Refine,
            Robust,
            Done,
        }

        private sealed class Candidate
        {
            public ShotInput Shot;
            public double Prior;
            public double Score;
            public double RobustSum;
            public int RobustCount;
        }

        private readonly CarromSimulation baseSim;
        private readonly IMatch baseGame;
        private readonly AiSettings settings;
        private readonly Random random;
        private readonly int player;
        private readonly int[] seats;
        private readonly double maxAngle;
        private readonly List<Candidate> candidates = new List<Candidate>();
        private readonly List<(Candidate candidate, ShotInput shot)> queue = new List<(Candidate, ShotInput)>();
        private readonly Stopwatch watch = new Stopwatch();
        private Phase phase = Phase.Generate;
        private int cursor;

        /// <param name="game">Any rule set: it decides which coins are worth aiming at and how results are scored.</param>
        public AiPlanner(CarromSimulation sim, IMatch game, AiSettings settings, int seed)
        {
            baseSim = sim.Clone();
            baseGame = game.CloneMatch();
            this.settings = settings ?? new AiSettings();
            random = new Random(seed);
            player = game.CurrentPlayer;
            seats = game.AnySeat ? new[] { 0, 1, 2, 3 } : new[] { game.CurrentSeat };
            maxAngle = this.settings.MaxAimDegrees * Math.PI / 180;
        }

        public bool IsDone => phase == Phase.Done;

        /// <summary>The shot to play, execution error included. Valid once <see cref="IsDone"/>.</summary>
        public ShotInput Result { get; private set; }

        /// <summary>The shot the AI meant to play, before execution error.</summary>
        public ShotInput Intended { get; private set; }

        /// <summary>Score of the intended shot (higher is better; see <see cref="IMatch.EvaluateForAi"/>).</summary>
        public double IntendedScore { get; private set; }

        public int CandidateCount => candidates.Count;
        public int Simulations { get; private set; }

        /// <summary>Does up to roughly <paramref name="budgetMs"/> of work. Returns true when the shot is chosen.</summary>
        public bool Step(double budgetMs)
        {
            watch.Restart();
            while (phase != Phase.Done)
            {
                Advance();
                if (watch.Elapsed.TotalMilliseconds >= budgetMs)
                {
                    break;
                }
            }

            return IsDone;
        }

        /// <summary>Plans in one go (tests, tools, headless play).</summary>
        public ShotInput PlanNow()
        {
            Step(double.PositiveInfinity);
            return Result;
        }

        private void Advance()
        {
            switch (phase)
            {
                case Phase.Generate:
                    GenerateCandidates();
                    cursor = 0;
                    phase = Phase.Evaluate;
                    break;

                case Phase.Evaluate:
                    if (cursor < candidates.Count)
                    {
                        Candidate c = candidates[cursor++];
                        c.Score = Evaluate(c.Shot);
                    }
                    else
                    {
                        StartRefine();
                    }

                    break;

                case Phase.Refine:
                    if (cursor < queue.Count)
                    {
                        Candidate c = queue[cursor++].candidate;
                        c.Score = Evaluate(c.Shot);
                        candidates.Add(c);
                    }
                    else
                    {
                        StartRobust();
                    }

                    break;

                case Phase.Robust:
                    if (cursor < queue.Count)
                    {
                        (Candidate c, ShotInput noisy) = queue[cursor++];
                        c.RobustSum += Evaluate(noisy);
                        c.RobustCount++;
                    }
                    else
                    {
                        Finish();
                    }

                    break;
            }
        }

        // ---- candidates ----

        private void GenerateCandidates()
        {
            // Geometry checks run on a copy without the striker, which is about to be moved to the base line.
            CarromSimulation geo = baseSim.Clone();
            if (geo.StrikerIndex >= 0)
            {
                Disc s = geo[geo.StrikerIndex];
                s.State = DiscState.Pocketed;
                geo.SetDisc(geo.StrikerIndex, s);
            }

            // Shots from every side the rules allow, pooled so the budgets keep the best-looking ones.
            var aims = new List<Candidate>();
            var spread = new List<ShotInput>();
            var aimed = new HashSet<int>();
            var offsetsBySeat = new List<double>[BoardSpec.SeatCount];
            foreach (int seat in seats)
            {
                offsetsBySeat[seat] = ClearOffsets(geo, seat);
                CollectAims(geo, seat, offsetsBySeat[seat], aims, aimed);
                CollectSpread(geo, seat, spread);
            }

            var nudges = new List<Candidate>();
            foreach (int seat in seats)
            {
                CollectNudges(geo, seat, offsetsBySeat[seat], aimed, nudges);
            }

            AddPocketShots(aims);
            AddSpreadShots(spread);
            AddNudgeShots(nudges);

            if (candidates.Count == 0)
            {
                StrikerPlacement.TryFindClearOffset(geo, seats[0], 0, out double fallback);
                candidates.Add(new Candidate { Shot = new ShotInput(seats[0], fallback, 0, 0.5) });
            }
        }

        private static List<double> ClearOffsets(CarromSimulation geo, int seat)
        {
            BoardSpec board = geo.Board;
            var offsets = new List<double>();
            double clear = board.StrikerClearOfCircleOffset;
            for (int k = -6; k <= 6; k++)
            {
                double o = clear * k / 6;
                if (StrikerPlacement.IsClear(geo, seat, o)) offsets.Add(o);
            }

            double cover = (board.StrikerCoversCircleOffset + board.StrikerMaxOffset) * 0.5;
            if (StrikerPlacement.IsClear(geo, seat, -cover)) offsets.Add(-cover);
            if (StrikerPlacement.IsClear(geo, seat, cover)) offsets.Add(cover);
            return offsets;
        }

        /// <summary>Aimed "this coin into that pocket" shots from one side, with an estimated power, into <paramref name="aims"/>.</summary>
        private void CollectAims(CarromSimulation geo, int seat, List<double> offsets, List<Candidate> aims, HashSet<int> aimed)
        {
            BoardSpec board = geo.Board;
            PhysicsConfig physics = geo.Physics;
            double a = geo.NextShotTableDeceleration;
            double rs = board.StrikerRadius;
            double ms = board.StrikerMass;
            double reach = board.HalfSize - rs;

            for (int t = 0; t < geo.DiscCount; t++)
            {
                Disc target = geo[t];
                if (!target.IsOnBoard || target.Kind == DiscKind.Striker || !baseGame.IsTarget(player, target.Kind))
                {
                    continue;
                }

                bool straightPath = false;
                for (int p = 0; p < BoardSpec.PocketCount; p++)
                {
                    Vec2 toPocket = board.PocketCenter(p) - target.Position;
                    double coinDistance = toPocket.Length;
                    Vec2 u = toPocket / coinDistance;

                    AimPrediction coinPath = AimGuide.Predict(geo, target.Position, u, target.Radius, target.Mass, t);
                    if (coinPath.Kind != AimHitKind.Pocket || coinPath.Target != p)
                    {
                        continue;
                    }

                    // The striker must fit where it meets the coin: not past a cushion.
                    Vec2 contact = target.Position - u * (rs + target.Radius);
                    if (Math.Abs(contact.X) > reach || Math.Abs(contact.Y) > reach)
                    {
                        continue;
                    }

                    straightPath = true;
                    AddAims(t, u, coinDistance, 0, 1);
                }

                // A coin against a cushion has no straight shot: the striker would have to meet it from inside
                // the cushion. Send it along the cushion instead, angled slightly into it so the striker can
                // reach the contact point; the cushion keeps it running towards the pocket at that end.
                if (!straightPath)
                {
                    for (int p = 0; p < BoardSpec.PocketCount; p++)
                    {
                        Vec2 pocket = board.PocketCenter(p);
                        for (int axis = 0; axis < 2; axis++)
                        {
                            // axis 0: the cushion along x at the pocket's y side; axis 1: along y at its x side.
                            Vec2 outward = axis == 0 ? new Vec2(0, Math.Sign(pocket.Y)) : new Vec2(Math.Sign(pocket.X), 0);
                            Vec2 along = axis == 0 ? new Vec2(Math.Sign(pocket.X - target.Position.X), 0) : new Vec2(0, Math.Sign(pocket.Y - target.Position.Y));
                            double toCushion = board.HalfSize - Vec2.Dot(target.Position, outward);
                            double run = Vec2.Dot(pocket - target.Position, along);
                            if (toCushion > target.Radius * 2.5 || run <= 0)
                            {
                                continue;
                            }

                            foreach (double tilt in RailTilts)
                            {
                                AddAims(t, (along + outward * Math.Tan(tilt)).Normalized, run, -0.5, 1.3);
                            }
                        }
                    }
                }
            }

            // Striker spots that send coin t off along u, with a power estimate (scaled by powerScale) for a
            // run of coinDistance to the pocket.
            void AddAims(int t, Vec2 u, double coinDistance, double priorBonus, double powerScale)
            {
                Disc target = geo[t];
                Vec2 ghost = target.Position - u * (rs + target.Radius);
                foreach (double offset in offsets)
                {
                    Vec2 from = board.StrikerPosition(seat, offset);
                    Vec2 d = ghost - from;
                    double strikerDistance = d.Length;
                    Vec2 dir = d / strikerDistance;
                    double angle = AimMath.AngleFromDirection(seat, dir);
                    double cosCut = Vec2.Dot(dir, u);
                    if (Math.Abs(angle) > maxAngle || cosCut < 0.34)
                    {
                        continue;
                    }

                    AimPrediction path = AimGuide.Predict(geo, from, dir, rs, ms, -1);
                    if (path.Kind != AimHitKind.Disc || path.Target != t)
                    {
                        continue;
                    }

                    // Speed the coin needs to reach the pocket, the striker speed that gives it at this cut,
                    // and the starting speed that leaves after sliding to the coin.
                    double coinNeeds = (Math.Sqrt(2 * a * Math.Max(0, coinDistance - board.PocketRadius)) * 1.1 + 0.05) * powerScale;
                    double transfer = (1 + physics.DiscRestitution) * ms / (ms + target.Mass) * cosCut;
                    double atImpact = coinNeeds / transfer;
                    double start = Math.Sqrt(atImpact * atImpact + 2 * a * strikerDistance);
                    double power = start / physics.MaxStrikerSpeed;

                    aims.Add(new Candidate
                    {
                        Shot = new ShotInput(seat, offset, angle, power),
                        Prior = cosCut - 0.4 * (strikerDistance + coinDistance) + priorBonus,
                    });
                    aimed.Add(t);
                }
            }
        }

        /// <summary>
        /// Straight at coins that no aimed shot can pot (blocked by another coin, or tucked where the striker
        /// cannot meet them), at a soft and a firm power, to move them somewhere better. Without these, coins that
        /// block each other near a pocket can only be reached by chance.
        /// </summary>
        private void CollectNudges(CarromSimulation geo, int seat, List<double> offsets, HashSet<int> aimed, List<Candidate> nudges)
        {
            BoardSpec board = geo.Board;
            for (int t = 0; t < geo.DiscCount; t++)
            {
                Disc target = geo[t];
                if (!target.IsOnBoard || target.Kind == DiscKind.Striker || aimed.Contains(t) || !baseGame.IsTarget(player, target.Kind))
                {
                    continue;
                }

                bool direct = false;
                foreach (double offset in offsets)
                {
                    Vec2 from = board.StrikerPosition(seat, offset);
                    Vec2 d = target.Position - from;
                    double distance = d.Length;
                    Vec2 dir = d / distance;
                    double angle = AimMath.AngleFromDirection(seat, dir);
                    if (Math.Abs(angle) > maxAngle)
                    {
                        continue;
                    }

                    AimPrediction path = AimGuide.Predict(geo, from, dir, board.StrikerRadius, board.StrikerMass, -1);
                    if (path.Kind != AimHitKind.Disc || path.Target != t)
                    {
                        continue;
                    }

                    direct = true;
                    foreach (double power in NudgePowers)
                    {
                        nudges.Add(new Candidate { Shot = new ShotInput(seat, offset, angle, power), Prior = -distance });
                    }
                }

                // Out of a straight line's reach (behind the base line, or screened): off a cushion instead.
                if (!direct)
                {
                    CollectBanks(geo, seat, offsets, t, nudges);
                }
            }
        }

        private static readonly double[] NudgePowers = { 0.45, 0.8 };

        private static readonly double[] BankPowers = { 0.6, 1 };

        /// <summary>
        /// Shots that bounce the striker off the far or a side cushion into coin <paramref name="t"/>: how a
        /// player reaches a coin behind their own base line. The aim is solved for the bounce the aim guide
        /// predicts (the cushion keeps the run along it and returns a share of the speed into it), and both legs
        /// are checked for anything in the way.
        /// </summary>
        private void CollectBanks(CarromSimulation geo, int seat, List<double> offsets, int t, List<Candidate> nudges)
        {
            BoardSpec board = geo.Board;
            double e = geo.Physics.CushionRestitution;
            double rs = board.StrikerRadius;
            double line = board.HalfSize - rs;                    // where the striker's centre turns
            Vec2 forward = BoardSpec.SeatForward(seat);
            Vec2 right = BoardSpec.SeatRight(seat);
            Vec2 target = geo[t].Position;
            foreach (Vec2 normal in new[] { forward, right, -right })
            {
                Vec2 along = new Vec2(-normal.Y, normal.X);
                foreach (double offset in offsets)
                {
                    Vec2 from = board.StrikerPosition(seat, offset);
                    double toCushion = line - Vec2.Dot(from, normal);
                    double back = (line - Vec2.Dot(target, normal)) / e;
                    if (toCushion <= 0 || back <= 0)
                    {
                        continue;
                    }

                    // Sideways run per unit towards the cushion that lands on the coin after the bounce.
                    double slope = Vec2.Dot(target - from, along) / (toCushion + back);
                    Vec2 dir = (normal + along * slope).Normalized;
                    double angle = AimMath.AngleFromDirection(seat, dir);
                    if (Math.Abs(angle) > maxAngle)
                    {
                        continue;
                    }

                    AimPrediction first = AimGuide.Predict(geo, from, dir, rs, board.StrikerMass, -1);
                    if (first.Kind != AimHitKind.Cushion)
                    {
                        continue;
                    }

                    AimPrediction second = AimGuide.Predict(geo, first.Contact, first.StrikerDirection, rs, board.StrikerMass, -1);
                    if (second.Kind != AimHitKind.Disc || second.Target != t)
                    {
                        continue;
                    }

                    foreach (double power in BankPowers)
                    {
                        nudges.Add(new Candidate { Shot = new ShotInput(seat, offset, angle, power), Prior = -(toCushion + back) - 0.5 });
                    }
                }
            }
        }

        /// <summary>Most nudges tried per stroke (the nearest first).</summary>
        private const int MaxNudgeShots = 12;

        private void AddNudgeShots(List<Candidate> nudges)
        {
            nudges.Sort((x, y) => y.Prior.CompareTo(x.Prior));
            for (int i = 0; i < nudges.Count && i < MaxNudgeShots; i++)
            {
                candidates.Add(nudges[i]);
            }
        }

        /// <summary>Angles (radians) into the cushion tried for coins sent along it.</summary>
        private static readonly double[] RailTilts = { 0.14, 0.24, 0.36 };

        /// <summary>The best-looking aims, each at a few powers, up to the budget.</summary>
        private void AddPocketShots(List<Candidate> aims)
        {
            aims.Sort((x, y) => y.Prior.CompareTo(x.Prior));
            int budget = settings.MaxPocketShots;
            foreach (Candidate aim in aims)
            {
                double lastPower = -1;
                foreach (double m in settings.PowerMultipliers)
                {
                    if (budget <= 0) return;
                    double power = Math.Min(1, aim.Shot.Power * m);
                    if (power == lastPower) continue;
                    lastPower = power;
                    candidates.Add(new Candidate { Shot = new ShotInput(aim.Shot.Seat, aim.Shot.Offset, aim.Shot.Angle, power), Prior = aim.Prior });
                    budget--;
                }
            }
        }

        /// <summary>Plain shots at fixed angles from one side, into <paramref name="spread"/>.</summary>
        private static void CollectSpread(CarromSimulation geo, int seat, List<ShotInput> spread)
        {
            if (StrikerPlacement.IsClear(geo, seat, 0))
            {
                spread.Add(new ShotInput(seat, 0, 0, 1));
            }

            double[] spreadOffsets = { 0, -0.09, 0.09, -0.18, 0.18 };
            foreach (double o in spreadOffsets)
            {
                if (!StrikerPlacement.IsClear(geo, seat, o)) continue;
                for (int k = -4; k <= 4; k++)
                {
                    spread.Add(new ShotInput(seat, o, k * 0.15, 0.5));
                    spread.Add(new ShotInput(seat, o, k * 0.15, 0.85));
                }
            }
        }

        private void AddSpreadShots(List<ShotInput> spread)
        {
            int take = Math.Min(settings.MaxSpreadShots, spread.Count);
            for (int i = 0; i < take; i++)
            {
                // Evenly spaced picks keep a spread of angles and offsets whatever the budget.
                ShotInput s = spread[(int)((long)i * spread.Count / take)];
                candidates.Add(new Candidate { Shot = s, Prior = -10 });
            }
        }

        // ---- evaluation ----

        private double Evaluate(ShotInput shot)
        {
            CarromSimulation sim = baseSim.Clone();
            IMatch game = baseGame.CloneMatch();
            sim.BeginShot(shot);
            if (!sim.RunUntilSettled())
            {
                sim.StopAllDiscs();
            }

            StrokeOutcome outcome = game.ResolveStroke(sim, sim.Events);
            Simulations++;
            double score = baseGame.EvaluateForAi(outcome, sim, player);
            return TouchedADisc(sim) ? score : score - NoContactPenalty;
        }

        /// <summary>
        /// Taken off a shot whose striker touches nothing. Such a shot leaves the board as it was, which the
        /// one-stroke scoring can rate as well as any try: solo it keeps coins sitting by a pocket that cannot be
        /// potted, and with several players everyone "plays safe" by touching nothing. Either way the board never
        /// ends.
        /// </summary>
        private const double NoContactPenalty = 12;

        private static bool TouchedADisc(CarromSimulation sim)
        {
            foreach (ShotEvent e in sim.Events)
            {
                if (e.Type == ShotEventType.DiscHit && (e.Disc == sim.StrikerIndex || e.Other == sim.StrikerIndex))
                {
                    return true;
                }
            }

            return false;
        }

        // ---- refinement and choice ----

        private void StartRefine()
        {
            queue.Clear();
            cursor = 0;
            if (settings.RefineTop > 0)
            {
                candidates.Sort(ByScore);
                int top = Math.Min(settings.RefineTop, candidates.Count);
                for (int i = 0; i < top; i++)
                {
                    ShotInput s = candidates[i].Shot;
                    foreach (double da in new[] { -0.006, -0.003, 0.003, 0.006 })
                    {
                        AddTweak(s, s.Angle + da, s.Power);
                    }

                    AddTweak(s, s.Angle, s.Power * 0.9);
                    AddTweak(s, s.Angle, s.Power * 1.1);
                }
            }

            phase = Phase.Refine;
        }

        private void AddTweak(ShotInput s, double angle, double power)
        {
            angle = Math.Max(-maxAngle, Math.Min(maxAngle, angle));
            power = Math.Max(0.05, Math.Min(1, power));
            var shot = new ShotInput(s.Seat, s.Offset, angle, power);
            queue.Add((new Candidate { Shot = shot, Prior = -1 }, shot));
        }

        private void StartRobust()
        {
            queue.Clear();
            cursor = 0;
            candidates.Sort(ByScore);
            if (settings.RobustTop > 0 && settings.RobustSamples > 0)
            {
                int top = Math.Min(settings.RobustTop, candidates.Count);
                for (int i = 0; i < top; i++)
                {
                    for (int k = 0; k < settings.RobustSamples; k++)
                    {
                        queue.Add((candidates[i], WithError(candidates[i].Shot)));
                    }
                }
            }

            phase = Phase.Robust;
        }

        private void Finish()
        {
            Candidate chosen;
            if (settings.RobustTop > 0 && settings.RobustSamples > 0)
            {
                chosen = candidates[0];
                double best = double.NegativeInfinity;
                foreach (Candidate c in candidates)
                {
                    if (c.RobustCount == 0) continue;
                    double value = c.RobustSum / c.RobustCount;
                    if (value > best)
                    {
                        best = value;
                        chosen = c;
                    }
                }
            }
            else
            {
                int top = Math.Max(1, Math.Min(settings.PickAmongTop, candidates.Count));
                chosen = candidates[random.Next(top)];
            }

            Intended = chosen.Shot;
            IntendedScore = chosen.Score;
            Result = WithError(chosen.Shot);
            phase = Phase.Done;
        }

        private ShotInput WithError(ShotInput s)
        {
            double angle = s.Angle + Gaussian() * settings.AngleNoise;
            double power = s.Power * (1 + Gaussian() * settings.PowerNoise);
            angle = Math.Max(-maxAngle, Math.Min(maxAngle, angle));
            power = Math.Max(0.02, Math.Min(1, power));
            return new ShotInput(s.Seat, s.Offset, angle, power);
        }

        private double Gaussian()
        {
            double u1 = 1 - random.NextDouble();
            double u2 = random.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }

        /// <summary>Best score first; ties keep generation order (List.Sort is not stable, so compare the prior too).</summary>
        private static int ByScore(Candidate x, Candidate y)
        {
            int c = y.Score.CompareTo(x.Score);
            return c != 0 ? c : y.Prior.CompareTo(x.Prior);
        }
    }
}
