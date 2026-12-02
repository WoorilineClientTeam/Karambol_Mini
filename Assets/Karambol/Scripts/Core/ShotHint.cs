using System;
using System.Collections.Generic;

namespace Karambol.Core
{
    /// <summary>
    /// A shot suggested to a person, and where it sends things: the striker's path to the first disc it meets
    /// (cushion bounces included), that disc's path, and the path of every coin it pockets for the player
    /// (which may be another coin, knocked in by the first).
    /// </summary>
    public sealed class ShotHint
    {
        public ShotHint(ShotInput shot, IReadOnlyList<Vec2> strikerPath, int target, IReadOnlyList<Vec2> targetPath, int targetPocket,
            bool targetPotted, IReadOnlyList<IReadOnlyList<Vec2>> pottedPaths, bool pots)
        {
            Shot = shot;
            StrikerPath = strikerPath;
            Target = target;
            TargetPath = targetPath;
            TargetPocket = targetPocket;
            TargetPotted = targetPotted;
            PottedPaths = pottedPaths;
            Pots = pots;
        }

        public ShotInput Shot { get; }

        /// <summary>Striker centre from its spot to where it first touches a disc (or where it ends up if it touches none).</summary>
        public IReadOnlyList<Vec2> StrikerPath { get; }

        /// <summary>The first disc the striker hits, or -1.</summary>
        public int Target { get; }

        /// <summary>That disc's centre from where it was until it stops or reaches its pocket; empty without a target.</summary>
        public IReadOnlyList<Vec2> TargetPath { get; }

        /// <summary>The pocket the first disc drops into, or -1.</summary>
        public int TargetPocket { get; }

        /// <summary>True when the first disc is one the player wants and it drops (its path is then in <see cref="PottedPaths"/>).</summary>
        public bool TargetPotted { get; }

        /// <summary>Each coin the player wants that drops (the first disc too), from where it was to its pocket.</summary>
        public IReadOnlyList<IReadOnlyList<Vec2>> PottedPaths { get; }

        /// <summary>True when the shot pockets something the player wants, without a foul.</summary>
        public bool Pots { get; }

        /// <summary>Time between the points of a path, in seconds.</summary>
        private const double SampleInterval = 1.0 / 30;

        /// <summary>Plays <paramref name="shot"/> on copies of the board and match and records where things go.</summary>
        public static ShotHint Trace(CarromSimulation board, IMatch match, ShotInput shot)
        {
            CarromSimulation sim = board.Clone();
            IMatch game = match.CloneMatch();
            int player = game.CurrentPlayer;
            Disc[] start = sim.CopyDiscs();
            sim.BeginShot(shot);

            int striker = sim.StrikerIndex;
            int count = sim.DiscCount;
            var paths = new List<Vec2>[count];
            var pocketOf = new int[count];
            for (int i = 0; i < count; i++) pocketOf[i] = -1;

            List<Vec2> PathOf(int i) => paths[i] ??= new List<Vec2> { start[i].Position };

            void Sample()
            {
                for (int i = 0; i < count; i++)
                {
                    Disc d = sim[i];
                    if (i == striker || pocketOf[i] >= 0 || !d.IsOnBoard) continue;
                    if (d.IsMoving)
                    {
                        PathOf(i).Add(d.Position);
                    }
                    else if (paths[i] != null && paths[i][paths[i].Count - 1] != d.Position)
                    {
                        paths[i].Add(d.Position);
                    }
                }
            }

            var strikerPath = new List<Vec2> { sim[striker].Position };
            int target = -1;
            int seen = 0;
            double nextSample = SampleInterval;
            double end = sim.Physics.MaxShotDuration;

            while (!sim.IsSettled && sim.Time < end)
            {
                sim.Step();
                for (; seen < sim.Events.Count; seen++)
                {
                    ShotEvent e = sim.Events[seen];
                    if (target < 0)
                    {
                        if (e.Type == ShotEventType.DiscHit && (e.Disc == striker || e.Other == striker))
                        {
                            target = e.Disc == striker ? e.Other : e.Disc;
                            strikerPath.Add(sim[striker].Position);
                        }
                        else if (e.Type == ShotEventType.CushionHit && e.Disc == striker)
                        {
                            strikerPath.Add(sim[striker].Position);
                        }
                    }

                    if (e.Type == ShotEventType.Pocketed && e.Disc != striker && e.Disc < count && pocketOf[e.Disc] < 0)
                    {
                        PathOf(e.Disc).Add(sim.Board.PocketCenter(e.Other));
                        pocketOf[e.Disc] = e.Other;
                    }
                }

                if (sim.Time >= nextSample)
                {
                    nextSample += SampleInterval;
                    Sample();
                }
            }

            Sample();
            if (target < 0)
            {
                strikerPath.Add(sim[striker].Position);
            }

            if (!sim.IsSettled)
            {
                sim.StopAllDiscs();
            }

            var potted = new List<IReadOnlyList<Vec2>>();
            for (int i = 0; i < count; i++)
            {
                if (pocketOf[i] >= 0 && game.IsTarget(player, start[i].Kind)) potted.Add(paths[i]);
            }

            IReadOnlyList<Vec2> targetPath = target >= 0 ? (IReadOnlyList<Vec2>)PathOf(target) : Array.Empty<Vec2>();
            int targetPocket = target >= 0 ? pocketOf[target] : -1;
            bool targetPotted = targetPocket >= 0 && game.IsTarget(player, start[target].Kind);

            StrokeOutcome o = game.ResolveStroke(sim, sim.Events);
            bool pots = o.Foul == FoulKind.None && (o.OwnPocketed > 0 || o.QueenPocketed || o.PointsScored > 0);
            return new ShotHint(shot, strikerPath, target, targetPath, targetPocket, targetPotted, potted, pots);
        }
    }

    /// <summary>
    /// Finds a hint with the computer's hardest search, then shows the shot as meant (no shaky hands). Among the
    /// best shots it prefers ones that still work when played a little off, at about a person's accuracy.
    /// Like <see cref="AiPlanner"/> it works in <see cref="Step"/> calls with a time budget.
    /// </summary>
    public sealed class ShotHintPlanner
    {
        private readonly CarromSimulation board;
        private readonly IMatch match;
        private readonly AiPlanner planner;

        public ShotHintPlanner(CarromSimulation sim, IMatch game, int seed)
        {
            board = sim.Clone();
            match = game.CloneMatch();
            planner = new AiPlanner(board, match, Settings(), seed);
        }

        public bool IsDone => Result != null;

        /// <summary>The hint, once <see cref="IsDone"/>.</summary>
        public ShotHint Result { get; private set; }

        public static AiSettings Settings()
        {
            AiSettings s = AiSettings.For(AiDifficulty.Hard);
            s.RobustTop = 6;
            s.RobustSamples = 4;
            s.AngleNoise = 0.012;
            s.PowerNoise = 0.08;
            s.PickAmongTop = 1;
            s.BankRisk = 7;   // a person's hand is less steady than the computer's
            return s;
        }

        /// <summary>Does up to roughly <paramref name="budgetMs"/> of work. Returns true when the hint is ready.</summary>
        public bool Step(double budgetMs)
        {
            if (Result == null && planner.Step(budgetMs))
            {
                Result = ShotHint.Trace(board, match, planner.Intended);
            }

            return IsDone;
        }

        /// <summary>Plans in one go (tests, tools).</summary>
        public ShotHint PlanNow()
        {
            Step(double.PositiveInfinity);
            return Result;
        }
    }

    /// <summary>How many hints each player has left in a match.</summary>
    public sealed class HintAllowance
    {
        public const int PerMatch = 3;

        private int[] used = Array.Empty<int>();

        public int Left(int player) => player >= 0 && player < used.Length ? Math.Max(0, PerMatch - used[player]) : PerMatch;

        /// <summary>A new match: everyone gets <see cref="PerMatch"/> again.</summary>
        public void Reset(int players) => used = new int[Math.Max(0, players)];

        public bool TryUse(int player)
        {
            if (player < 0 || player >= used.Length || Left(player) == 0)
            {
                return false;
            }

            used[player]++;
            return true;
        }
    }
}
