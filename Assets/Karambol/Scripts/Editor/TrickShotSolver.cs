using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Karambol.Core;

namespace Karambol.EditorTools
{
    /// <summary>
    /// Finds a solution for a trick shot layout, for making new trick shots (run it from an editor script, then
    /// paste the printed solution into <see cref="TrickShots.All"/>; the tests replay it).
    /// <list type="bullet">
    /// <item>A one-stroke goal: every striker spot, aim and power on a grid. The answer is the hit with the most
    /// hits around it (so the hint is not a knife edge), and how many of all strokes make it (the difficulty).</item>
    /// <item>A clear: the Hard computer, stroke by stroke, without its aiming noise.</item>
    /// </list>
    /// Shots are rounded to the digits printed before they are checked, so what is printed is what was checked.
    /// </summary>
    public static class TrickShotSolver
    {
        private const double OffsetStep = 0.01;
        private const double AngleStep = 0.015;
        private static readonly double[] Powers = { 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1.0 };

        // A fixed striker spot leaves only aim and power: a finer grid of those.
        private const double FixedAngleStep = 0.005;
        private static readonly double[] FixedPowers = { 0.25, 0.3, 0.35, 0.4, 0.45, 0.5, 0.55, 0.6, 0.65, 0.7, 0.75, 0.8, 0.85, 0.9, 0.95, 1.0 };

        /// <summary>A report line, then the solution as C#, or why there is none.</summary>
        public static string Solve(TrickShot puzzle, int seed = 1)
        {
            var board = new BoardSpec();
            PhysicsConfig physics = TrickShots.Physics(new PhysicsConfig());
            return puzzle.OneStroke ? SolveOneStroke(puzzle, board, physics) : SolveClear(puzzle, board, physics, seed);
        }

        private static string SolveOneStroke(TrickShot puzzle, BoardSpec board, PhysicsConfig physics)
        {
            Disc[] layout = puzzle.Layout(board);
            var start = new CarromSimulation(board, physics, layout);
            var clock = Stopwatch.StartNew();
            bool fixedSpot = puzzle.FixedOffset.HasValue;
            double angleStep = fixedSpot ? FixedAngleStep : AngleStep;
            double[] powers = fixedSpot ? FixedPowers : Powers;
            int maxAngle = (int)Math.Floor(AimMath.DefaultMaxAngle / angleStep);
            int maxOffset = fixedSpot ? 0 : (int)Math.Floor(board.StrikerMaxOffset / OffsetStep);
            double OffsetOf(int o) => fixedSpot ? puzzle.FixedOffset.Value : o * OffsetStep;
            var hits = new HashSet<(int o, int a, int p)>();
            int tried = 0;
            for (int o = -maxOffset; o <= maxOffset; o++)
            {
                double offset = OffsetOf(o);
                if (!StrikerPlacement.IsClear(start, 0, offset)) continue;
                for (int a = -maxAngle; a <= maxAngle; a++)
                {
                    for (int p = 0; p < powers.Length; p++)
                    {
                        tried++;
                        if (Makes(puzzle, layout, start, new ShotInput(0, offset, a * angleStep, powers[p]))) hits.Add((o, a, p));
                    }
                }
            }

            string head = $"{puzzle.Goal}: {hits.Count} of {tried} strokes make it ({100.0 * hits.Count / Math.Max(1, tried):0.00}%), {clock.Elapsed.TotalSeconds:0.0}s";
            if (hits.Count == 0) return head + " | NO SOLUTION";

            // The hit with the most hits next to it; ties go to the softer stroke, then nearer the middle.
            (int o, int a, int p) best = default;
            int bestScore = -1;
            foreach (var h in hits)
            {
                int around = 0;
                for (int dO = -1; dO <= 1; dO++)
                for (int dA = -2; dA <= 2; dA++)
                for (int dP = -1; dP <= 1; dP++)
                {
                    if (hits.Contains((h.o + dO, h.a + dA, h.p + dP))) around++;
                }

                int score = around * 1000 - h.p * 10 - Math.Abs(h.o);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = h;
                }
            }

            ShotInput shot = Rounded(new ShotInput(0, OffsetOf(best.o), best.a * angleStep, powers[best.p]));
            bool ok = Makes(puzzle, layout, start, shot);
            return $"{head}, best has {bestScore / 1000} of 45 around | {(ok ? Code(shot) : "ROUNDED SHOT FAILS")}";
        }

        private static bool Makes(TrickShot puzzle, Disc[] layout, CarromSimulation start, ShotInput shot)
        {
            CarromSimulation sim = start.Clone();
            sim.BeginShot(shot);
            if (!sim.RunUntilSettled()) sim.StopAllDiscs();
            return TrickShot.Achieves(puzzle.Goal, layout, sim.Events, sim.StrikerIndex, sim.Board);
        }

        private static string SolveClear(TrickShot puzzle, BoardSpec board, PhysicsConfig physics, int seed)
        {
            var sim = new CarromSimulation(board, physics, puzzle.Layout(board));
            var game = new TrickShotGame(puzzle, board);
            AiSettings settings = AiSettings.For(AiDifficulty.Hard);
            settings.AngleNoise = 0;
            settings.PowerNoise = 0;
            var shots = new List<ShotInput>();
            var clock = Stopwatch.StartNew();
            while (!game.MatchOver && shots.Count < 20)
            {
                ShotInput shot = Rounded(new AiPlanner(sim, game, settings, seed + shots.Count * 7919).PlanNow());
                sim.BeginShot(shot);
                if (!sim.RunUntilSettled()) sim.StopAllDiscs();
                game.ResolveStroke(sim, sim.Events);
                shots.Add(shot);
            }

            string head = $"Clear: {(game.MatchOver ? "cleared" : "NOT cleared")} in {game.Count} strokes ({shots.Count} shots), {clock.Elapsed.TotalSeconds:0.0}s";
            var code = new StringBuilder();
            foreach (ShotInput s in shots) code.Append(code.Length > 0 ? ", " : "").Append(Code(s));
            return head + " | " + code;
        }

        private static ShotInput Rounded(ShotInput s) =>
            new ShotInput(s.Seat, Math.Round(s.Offset, 4), Math.Round(s.Angle, 4), Math.Round(s.Power, 3));

        private static string Code(ShotInput s) => string.Format(CultureInfo.InvariantCulture,
            "new ShotInput(0, {0:0.0###}, {1:0.0###}, {2:0.0##})", s.Offset, s.Angle, s.Power);
    }
}
