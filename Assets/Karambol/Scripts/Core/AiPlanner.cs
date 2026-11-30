using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Karambol.Core
{
    /// <summary>
    /// Finds a shot for the current player by trying candidates on copies of the board.
    /// <list type="number">
    /// <item>Aimed shots: for each own coin (and the queen) and each pocket with a clear path, the striker spots
    /// that can hit the coin's "ghost" point straight on, at a few powers from an estimate of what the coin needs.</item>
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
        private readonly CarromGame baseGame;
        private readonly AiSettings settings;
        private readonly Random random;
        private readonly int player;
        private readonly int seat;
        private readonly DiscKind own;
        private readonly double maxAngle;
        private readonly List<Candidate> candidates = new List<Candidate>();
        private readonly List<(Candidate candidate, ShotInput shot)> queue = new List<(Candidate, ShotInput)>();
        private readonly Stopwatch watch = new Stopwatch();
        private Phase phase = Phase.Generate;
        private int cursor;

        public AiPlanner(CarromSimulation sim, CarromGame game, AiSettings settings, int seed)
        {
            baseSim = sim.Clone();
            baseGame = game.Clone();
            this.settings = settings ?? new AiSettings();
            random = new Random(seed);
            player = game.CurrentPlayer;
            seat = CarromGame.SeatOf(player);
            own = game.ColorOf(player);
            maxAngle = this.settings.MaxAimDegrees * Math.PI / 180;
        }

        public bool IsDone => phase == Phase.Done;

        /// <summary>The shot to play, execution error included. Valid once <see cref="IsDone"/>.</summary>
        public ShotInput Result { get; private set; }

        /// <summary>The shot the AI meant to play, before execution error.</summary>
        public ShotInput Intended { get; private set; }

        /// <summary>Score of the intended shot (higher is better; see <see cref="ScoreOutcome"/>).</summary>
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

            List<double> offsets = ClearOffsets(geo);
            AddPocketShots(geo, offsets);
            AddSpreadShots(geo);

            if (candidates.Count == 0)
            {
                StrikerPlacement.TryFindClearOffset(geo, seat, 0, out double fallback);
                candidates.Add(new Candidate { Shot = new ShotInput(seat, fallback, 0, 0.5) });
            }
        }

        private List<double> ClearOffsets(CarromSimulation geo)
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

        private void AddPocketShots(CarromSimulation geo, List<double> offsets)
        {
            BoardSpec board = geo.Board;
            PhysicsConfig physics = geo.Physics;
            double a = physics.TableDeceleration;
            double rs = board.StrikerRadius;
            double ms = board.StrikerMass;
            var aims = new List<Candidate>();

            for (int t = 0; t < geo.DiscCount; t++)
            {
                Disc target = geo[t];
                if (!target.IsOnBoard || (target.Kind != own && target.Kind != DiscKind.Queen))
                {
                    continue;
                }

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
                        double coinNeeds = Math.Sqrt(2 * a * Math.Max(0, coinDistance - board.PocketRadius)) * 1.1 + 0.05;
                        double transfer = (1 + physics.DiscRestitution) * ms / (ms + target.Mass) * cosCut;
                        double atImpact = coinNeeds / transfer;
                        double start = Math.Sqrt(atImpact * atImpact + 2 * a * strikerDistance);
                        double power = start / physics.MaxStrikerSpeed;

                        aims.Add(new Candidate
                        {
                            Shot = new ShotInput(seat, offset, angle, power),
                            Prior = cosCut - 0.4 * (strikerDistance + coinDistance),
                        });
                    }
                }
            }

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
                    candidates.Add(new Candidate { Shot = new ShotInput(seat, aim.Shot.Offset, aim.Shot.Angle, power), Prior = aim.Prior });
                    budget--;
                }
            }
        }

        private void AddSpreadShots(CarromSimulation geo)
        {
            var spread = new List<ShotInput>();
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
            CarromGame game = baseGame.Clone();
            sim.BeginShot(shot);
            if (!sim.RunUntilSettled())
            {
                sim.StopAllDiscs();
            }

            StrokeOutcome outcome = game.ResolveStroke(sim, sim.Events);
            Simulations++;
            return ScoreOutcome(outcome, sim, player, own);
        }

        /// <summary>
        /// How good a stroke's result is for <paramref name="me"/>: winning or losing the board dominates; then
        /// coins and the queen pocketed, fouls, keeping the turn, and where the coins are left.
        /// </summary>
        public static double ScoreOutcome(StrokeOutcome o, CarromSimulation after, int me, DiscKind myColor)
        {
            if (o.BoardOver)
            {
                return o.BoardWinner == me ? 1000 + 10 * o.BoardPoints : -1000 - 10 * o.BoardPoints;
            }

            double score = 10 * o.OwnPocketed - 7 * o.OpponentPocketed;
            if (o.QueenCovered) score += 18;
            if (o.QueenAwaitingCover) score += 5;
            if (o.Foul == FoulKind.StrikerPocketed) score -= 25;
            if (o.Foul == FoulKind.LastCoinBeforeQueen) score -= 20;
            if (o.PenaltyOwed) score -= 5;
            if (o.TurnContinues) score += 6;

            DiscKind theirColor = myColor == DiscKind.White ? DiscKind.Black : DiscKind.White;
            double mine = Leave(after, myColor);
            double theirs = Leave(after, theirColor);
            score += o.TurnContinues ? mine - 0.3 * theirs : 0.5 * mine - theirs;
            return score;
        }

        /// <summary>How many coins of a colour sit close to a pocket (easy pots next stroke).</summary>
        private static double Leave(CarromSimulation sim, DiscKind color)
        {
            BoardSpec board = sim.Board;
            double total = 0;
            for (int i = 0; i < sim.DiscCount; i++)
            {
                Disc d = sim[i];
                if (d.Kind != color || !d.IsOnBoard) continue;
                double nearest = double.MaxValue;
                for (int p = 0; p < BoardSpec.PocketCount; p++)
                {
                    nearest = Math.Min(nearest, Vec2.Distance(d.Position, board.PocketCenter(p)));
                }

                total += Math.Max(0, 1 - nearest / 0.35) * 1.5;
            }

            return total;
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
