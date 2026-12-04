using System;
using System.Collections.Generic;

namespace Karambol.Core
{
    /// <summary>What a trick shot asks for.</summary>
    public enum TrickGoal : byte
    {
        /// <summary>Pocket every coin, in as few strokes as possible.</summary>
        Clear,

        /// <summary>In one stroke, pocket a coin off a cushion: the coin banks, or the striker banks into it.</summary>
        Bank,

        /// <summary>In one stroke, pocket a coin by knocking another coin (not the striker) into it.</summary>
        Combination,

        /// <summary>Pocket two coins or more in one stroke.</summary>
        Double,
    }

    /// <summary>
    /// One trick shot: a few coins laid out on the board, played solo from the south base line (seat 0), and a goal.
    /// A one-stroke goal is tried again from the same layout until it is made; <see cref="TrickGoal.Clear"/> is
    /// one board. <see cref="Solution"/> makes it (stroke by stroke for a clear) with <see cref="TrickShots.Physics"/>:
    /// the tests check it, and the hint shows it.
    /// </summary>
    public sealed class TrickShot
    {
        public TrickShot(TrickGoal goal, int par, (DiscKind kind, double x, double y)[] coins, params ShotInput[] solution)
        {
            Goal = goal;
            Par = par;
            Coins = coins ?? throw new ArgumentNullException(nameof(coins));
            Solution = solution ?? Array.Empty<ShotInput>();
        }

        public TrickGoal Goal { get; }

        /// <summary>A clear: strokes for two stars (the solution's count gives three).</summary>
        public int Par { get; }

        /// <summary>The coins and where they stand (board metres, seat 0 at negative y).</summary>
        public IReadOnlyList<(DiscKind kind, double x, double y)> Coins { get; }

        /// <summary>Strokes that make the goal from the layout: one for a one-stroke goal, a clear's every stroke.</summary>
        public IReadOnlyList<ShotInput> Solution { get; }

        /// <summary>Every attempt is a single stroke from the layout.</summary>
        public bool OneStroke => Goal != TrickGoal.Clear;

        /// <summary>Strokes (a clear) or attempts that earn three stars.</summary>
        public int Best => OneStroke ? 1 : Math.Max(1, Solution.Count);

        /// <summary>The striker in the middle of the south base line, then the coins in order.</summary>
        public Disc[] Layout(BoardSpec board)
        {
            var discs = new Disc[Coins.Count + 1];
            discs[0] = Disc.Create(DiscKind.Striker, board.StrikerPosition(0, 0), board);
            for (int i = 0; i < Coins.Count; i++)
            {
                discs[i + 1] = Disc.Create(Coins[i].kind, new Vec2(Coins[i].x, Coins[i].y), board);
            }

            return discs;
        }

        /// <summary>
        /// Stars for making it: a clear in <paramref name="count"/> strokes (three at the solution's count, two
        /// within <see cref="Par"/>), or a one-stroke goal on attempt <paramref name="count"/> (three first time,
        /// two within three attempts). Always at least one.
        /// </summary>
        public int Stars(int count) => OneStroke
            ? count <= 1 ? 3 : count <= 3 ? 2 : 1
            : count <= Best ? 3 : count <= Par ? 2 : 1;

        /// <summary>
        /// Whether one stroke made a one-stroke goal: from its <paramref name="events"/> and the discs as they stood
        /// before it (<paramref name="before"/>, indexed like the simulation's). A stroke that pockets the striker
        /// never counts.
        /// </summary>
        public static bool Achieves(TrickGoal goal, IReadOnlyList<Disc> before, IReadOnlyList<ShotEvent> events, int striker, BoardSpec board)
        {
            if (goal == TrickGoal.Clear) return false;
            int drops = 0;
            bool special = false;
            HighlightReason wanted = goal == TrickGoal.Bank ? HighlightReason.Bank : HighlightReason.Combination;
            foreach (ShotEvent e in events)
            {
                if (e.Type != ShotEventType.Pocketed) continue;
                if (e.Disc == striker) return false;
                drops++;
                if (goal != TrickGoal.Double && (ShotHighlight.DropReasons(events, striker, e, before[e.Disc].Position, board) & wanted) != 0)
                {
                    special = true;
                }
            }

            return goal == TrickGoal.Double ? drops >= 2 : special;
        }
    }

    /// <summary>The trick shots, easiest first. Each opens when the one before it is made.</summary>
    public static class TrickShots
    {
        /// <summary>Powder on the board for every trick shot (the usual amount), whatever the player's setting.</summary>
        public const double Powder = BoardPowder.Default;

        /// <summary>
        /// <paramref name="basis"/> with the trick shots' powder and no wear, so a stroke always plays the same and
        /// every solution holds.
        /// </summary>
        public static PhysicsConfig Physics(PhysicsConfig basis)
        {
            PhysicsConfig physics = (basis ?? new PhysicsConfig()).Clone();
            physics.TableDeceleration = BoardPowder.ToDeceleration(Powder);
            physics.PowderWearFactor = 1;
            return physics;
        }

        private const DiscKind W = DiscKind.White;
        private const DiscKind B = DiscKind.Black;

        /// <summary>
        /// Easiest first. The solutions come from the editor's TrickShotSolver: for the one-stroke goals, of every
        /// striker spot, aim and power on its grid, these make it: bank on top 2.3%, the three-coin combination
        /// 1.4%, the double in line 0.9%, the bank behind the line 0.8%, the diagonal combination 0.7%, the double
        /// far apart 0.25%. The clears' solutions are the Hard computer's strokes.
        /// </summary>
        public static readonly TrickShot[] All =
        {
            // 1. Two coins, two pockets.
            new TrickShot(TrickGoal.Clear, 3, new[] { (W, -0.12, 0.10), (B, 0.14, 0.18) },
                new ShotInput(0, 0.1521, 1.1007, 0.559), new ShotInput(0, 0.0913, -0.3824, 0.227)),

            // 2. A coin by the far cushion: send it off a side cushion.
            new TrickShot(TrickGoal.Bank, 0, new[] { (W, 0.0, 0.29) },
                new ShotInput(0, -0.15, -0.285, 0.9)),

            // 3. Three coins on the diagonal: knock one into another.
            new TrickShot(TrickGoal.Combination, 0, new[] { (W, 0.0, 0.0), (B, 0.12, 0.12), (W, 0.27, 0.27) },
                new ShotInput(0, 0.1, 1.215, 0.9)),

            // 4. Three coins spread out.
            new TrickShot(TrickGoal.Clear, 4, new[] { (W, -0.20, 0.02), (B, 0.05, 0.20), (W, 0.22, -0.05) },
                new ShotInput(0, -0.0913, 0.3739, 0.208), new ShotInput(0, -0.09, -0.294, 0.85)),

            // 5. Two coins touching in line with a pocket.
            new TrickShot(TrickGoal.Double, 0, new[] { (W, 0.26, 0.26), (B, 0.2375, 0.2375) },
                new ShotInput(0, -0.14, -0.645, 0.9)),

            // 6. A coin behind the base line: the striker can only reach it off a cushion.
            new TrickShot(TrickGoal.Bank, 0, new[] { (W, -0.15, -0.31) },
                new ShotInput(0, -0.16, -0.075, 0.9)),

            // 7. One coin in the middle, one near the corner: the first drives the second in.
            new TrickShot(TrickGoal.Combination, 0, new[] { (W, 0.05, 0.05), (B, 0.25, 0.25) },
                new ShotInput(0, -0.08, -0.36, 0.6)),

            // 8. Four coins, two of them on the cushions.
            new TrickShot(TrickGoal.Clear, 6, new[] { (W, -0.30, 0.10), (B, 0.28, 0.24), (W, 0.0, 0.05), (B, -0.10, 0.28) },
                new ShotInput(0, 0.2167, 0.5985, 0.41), new ShotInput(0, -0.2167, 0.2377, 0.208),
                new ShotInput(0, 0.0304, -0.463, 0.229), new ShotInput(0, 0.2167, 0.6494, 0.274)),

            // 9. Two coins in the two far corners, one stroke.
            new TrickShot(TrickGoal.Double, 0, new[] { (W, -0.27, 0.27), (B, 0.27, 0.27) },
                new ShotInput(0, -0.17, -1.11, 0.9)),

            // 10. Six coins all over the board.
            new TrickShot(TrickGoal.Clear, 7, new[] { (W, -0.25, 0.25), (B, 0.25, 0.25), (W, -0.15, -0.05), (B, 0.15, -0.08), (W, 0.0, 0.18), (B, 0.30, -0.15) },
                new ShotInput(0, 0.0, 0.6, 0.935), new ShotInput(0, -0.2167, -0.4152, 0.281), new ShotInput(0, 0.0608, -0.4877, 0.203),
                new ShotInput(0, 0.2167, -0.8795, 0.338), new ShotInput(0, -0.1217, -0.6276, 0.245)),
        };

        public static int IndexOf(TrickShot shot) => Array.IndexOf(All, shot);
    }
}
