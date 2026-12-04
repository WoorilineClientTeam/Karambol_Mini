using System;
using System.Collections.Generic;

namespace Karambol.Core
{
    /// <summary>Why a shot is worth a close-up.</summary>
    [Flags]
    public enum HighlightReason : byte
    {
        None = 0,

        /// <summary>The queen went in (and stays in: not returned for a foul or too early).</summary>
        Queen = 1,

        /// <summary>The stroke wins the board for the player's side.</summary>
        Finish = 2,

        /// <summary>Off a cushion: the coin, or the striker on its way to the coin.</summary>
        Bank = 4,

        /// <summary>Another coin, not the striker, sent the coin in.</summary>
        Combination = 8,

        /// <summary>Two or more of the player's coins in one stroke.</summary>
        Several = 16,

        /// <summary>The coin crossed most of the board.</summary>
        Long = 32,
    }

    /// <summary>
    /// A shot worth showing up close, found the moment it is fired. The simulation is deterministic, so a copy
    /// run to rest says exactly which coin drops into which pocket and when; a copy of the match says whether
    /// the rules count it. The view can then close in on that pocket before the coin gets there and slow the
    /// playback around the drop (<see cref="PlaybackScale"/>). Plain pots, the break (unless the queen goes
    /// in) and fouls are not highlights.
    /// </summary>
    public sealed class ShotHighlight
    {
        /// <summary>Playback speed at the slowest.</summary>
        public const double SlowScale = 0.35;

        /// <summary>Shot seconds of full slow motion before the drop, and after it.</summary>
        public const double SlowBefore = 0.25;
        public const double SlowAfter = 0.15;

        /// <summary>Shot seconds to slow down, and to speed up again.</summary>
        public const double Ramp = 0.1;

        /// <summary>The camera starts closing in this long (shot seconds) before the drop.</summary>
        public const double Lead = 0.7;

        /// <summary>A coin that travels at least this far (metres, straight to its pocket) makes a long shot.</summary>
        public const double LongDistance = 0.6;

        /// <summary>
        /// A cushion hit this close to the pocket (metres) is the coin grazing the cushion on its way in (or
        /// rolling along it), not a bank.
        /// </summary>
        public const double MouthDistance = 0.15;

        /// <summary>A bank meets the cushion at least this fast (m/s, along the normal); slower is a roll along it.</summary>
        public const double BankImpact = 0.3;

        /// <summary>For a combination, the coin that sent this one in must itself have travelled this far (metres).</summary>
        public const double CombinationRun = 0.15;

        /// <summary>After a striker bank, the coin must still travel this far (metres) to its pocket: not a tap off the lip.</summary>
        public const double BankedCoinRun = 0.15;

        /// <summary>Other drops this close in time (shot seconds) to the main one are framed with it.</summary>
        private const double Together = 0.35;

        private const double CloseZoom = 1.8;
        private const double SideZoom = 1.25;

        public ShotHighlight(HighlightReason reasons, HighlightReason main, int disc, int pocket, double time, double shotLength, Vec2 focus, double zoom, int count)
        {
            Reasons = reasons;
            Worth = WorthOf(reasons, count);
            Main = main;
            Disc = disc;
            Pocket = pocket;
            Time = time;
            ShotLength = shotLength;
            Focus = focus;
            Zoom = zoom;
            Count = count;
            ExtraSeconds = SlowMotionCost(shotLength);
        }

        /// <summary>Everything that made the shot special.</summary>
        public HighlightReason Reasons { get; }

        /// <summary>How special: 2 is one clever shot, 3 or more the queen, the winning coin, three coins at once, or several things together.</summary>
        public int Worth { get; }

        /// <summary>The one to announce.</summary>
        public HighlightReason Main { get; }

        /// <summary>The disc the camera follows, and the pocket it drops into.</summary>
        public int Disc { get; }
        public int Pocket { get; }

        /// <summary>Shot time (seconds) when it drops.</summary>
        public double Time { get; }

        /// <summary>How long the whole shot runs (shot seconds).</summary>
        public double ShotLength { get; }

        /// <summary>The board point to look at (the pocket, or between pockets when several drop together).</summary>
        public Vec2 Focus { get; }

        /// <summary>How far to close in (1 = the whole board).</summary>
        public double Zoom { get; }

        /// <summary>The player's coins (and queen) pocketed in the stroke.</summary>
        public int Count { get; }

        /// <summary>Real seconds the slow motion adds to the shot's playback (a host waits that much longer).</summary>
        public double ExtraSeconds { get; }

        /// <summary>When the camera starts closing in (shot seconds).</summary>
        public double CameraStart => Math.Max(0, Time - Lead);

        /// <summary>When playback is back to full speed (shot seconds).</summary>
        public double SlowEnd => Time + SlowAfter + Ramp;

        /// <summary>Playback speed at shot time <paramref name="t"/>: 1, easing down to <see cref="SlowScale"/> round the drop and back.</summary>
        public double PlaybackScale(double t)
        {
            double from = Time - SlowBefore, to = Time + SlowAfter;
            if (t <= from - Ramp || t >= to + Ramp) return 1;
            if (t < from) return 1 + (SlowScale - 1) * (t - (from - Ramp)) / Ramp;
            if (t > to) return SlowScale + (1 - SlowScale) * (t - to) / Ramp;
            return SlowScale;
        }

        private double SlowMotionCost(double shotLength)
        {
            // Real time = ∫ dt / scale(t); only the part the shot actually plays counts.
            const double dt = 0.001;
            double start = Math.Max(0, Time - SlowBefore - Ramp), end = Math.Min(shotLength, Time + SlowAfter + Ramp);
            double extra = 0;
            for (double t = start + dt * 0.5; t < end; t += dt)
            {
                extra += (1 / PlaybackScale(t) - 1) * dt;
            }

            return extra;
        }

        /// <summary>
        /// The highlight of the shot just begun on <paramref name="sim"/> (after <see cref="CarromSimulation.BeginShot"/>,
        /// before any step) for <paramref name="match"/> as it stands before the stroke, or null. Neither is changed.
        /// </summary>
        public static ShotHighlight Find(CarromSimulation sim, IMatch match)
        {
            if (sim == null || match == null || match.BoardOver)
            {
                return null;
            }

            int player = match.CurrentPlayer;
            bool isBreak = match.IsBreak;
            int striker = sim.StrikerIndex;
            CarromSimulation after = sim.Clone();
            if (!after.RunUntilSettled())
            {
                after.StopAllDiscs();
            }

            double length = after.Time;
            var events = new List<ShotEvent>(after.Events);
            StrokeOutcome outcome = match.CloneMatch().ResolveStroke(after, events);
            if (outcome == null || outcome.Foul != FoulKind.None || outcome.StrikerPocketed)
            {
                return null;
            }

            bool queenStays = outcome.QueenPocketed && !outcome.QueenReturned;
            var drops = new List<ShotEvent>();
            foreach (ShotEvent e in events)
            {
                if (e.Type != ShotEventType.Pocketed || e.Disc == striker) continue;
                DiscKind kind = sim[e.Disc].Kind;
                if (kind == DiscKind.Queen ? queenStays : match.IsTarget(player, kind)) drops.Add(e);
            }

            if (drops.Count == 0)
            {
                return null;
            }

            bool finish = outcome.BoardOver && outcome.BoardWinner >= 0 && outcome.BoardWinner == outcome.Side;
            HighlightReason all = HighlightReason.None;
            int key = -1;
            HighlightReason keyReasons = HighlightReason.None;
            for (int i = 0; i < drops.Count; i++)
            {
                ShotEvent d = drops[i];
                HighlightReason r = HighlightReason.None;
                if (sim[d.Disc].Kind == DiscKind.Queen) r |= HighlightReason.Queen;
                if (finish && i == drops.Count - 1) r |= HighlightReason.Finish;
                if (!isBreak) r |= DropReasons(events, striker, d, sim[d.Disc].Position, sim.Board);

                all |= r;
                if (key < 0 || Rank(r) > Rank(keyReasons))
                {
                    key = i;
                    keyReasons = r;
                }
            }

            if (!isBreak && drops.Count >= 2) all |= HighlightReason.Several;
            if (WorthOf(all, drops.Count) < 2)
            {
                return null;   // e.g. only a long pot, or only two plain coins: nice, but not every time
            }

            ShotEvent main = drops[key];
            HighlightReason announce = MainReason(keyReasons | (all & HighlightReason.Several));

            // Frame the main pocket, and any other pocket a coin drops into at about the same time.
            var pockets = new List<int> { main.Other };
            foreach (ShotEvent d in drops)
            {
                if (Math.Abs(d.Time - main.Time) <= Together && !pockets.Contains(d.Other)) pockets.Add(d.Other);
            }

            Vec2 focus = Vec2.Zero;
            foreach (int p in pockets) focus = focus + sim.Board.PocketCenter(p);
            focus = focus * (1.0 / pockets.Count);
            double spread = 0;
            foreach (int p in pockets) spread = Math.Max(spread, (sim.Board.PocketCenter(p) - sim.Board.PocketCenter(main.Other)).Length);
            double zoom = spread < 1e-6 ? CloseZoom : spread < sim.Board.HalfSize * 2 ? SideZoom : 1;
            if (zoom <= 1) focus = Vec2.Zero;

            return new ShotHighlight(all, announce, main.Disc, main.Other, main.Time, length, focus, zoom, drops.Count);
        }

        /// <summary>
        /// How a coin got to its pocket: off a cushion (it banked away from the pocket's mouth, or the striker banked
        /// into it from a good way off), sent in by another coin that had come a fair way, or from far off. From the
        /// stroke's <paramref name="events"/>, the <paramref name="drop"/> (its pocketing) and where the coin stood
        /// before the stroke. The trick shots judge their goals with it too.
        /// </summary>
        public static HighlightReason DropReasons(IReadOnlyList<ShotEvent> events, int striker, ShotEvent drop, Vec2 from, BoardSpec board)
        {
            HighlightReason r = HighlightReason.None;
            Vec2 pocket = board.PocketCenter(drop.Other);
            int by = FirstTouchedBy(events, drop.Disc, drop.Time, out ShotEvent hit);
            double run = (from - pocket).Length;
            bool strikerBank = StrikerBankedFirst(events, striker) && by == striker && run >= BankedCoinRun;
            if (BankedBefore(events, drop.Disc, drop.Time, pocket) || strikerBank) r |= HighlightReason.Bank;
            if (by >= 0 && by != striker && RunBefore(events, by, hit) >= CombinationRun) r |= HighlightReason.Combination;
            if (run >= LongDistance) r |= HighlightReason.Long;
            return r;
        }

        /// <summary>How special the stroke is: a highlight needs 2 (one clever shot, or two lesser things together).</summary>
        private static int WorthOf(HighlightReason r, int count)
        {
            int worth = 0;
            if ((r & HighlightReason.Queen) != 0) worth += 3;
            if ((r & HighlightReason.Finish) != 0) worth += 3;
            if ((r & HighlightReason.Bank) != 0) worth += 2;
            if ((r & HighlightReason.Combination) != 0) worth += 2;
            if ((r & HighlightReason.Several) != 0) worth += count >= 3 ? 2 : 1;
            if ((r & HighlightReason.Long) != 0) worth += 1;
            return worth;
        }

        /// <summary>Which drop the camera follows: the queen, the winning coin, then the cleverer shots.</summary>
        private static int Rank(HighlightReason r)
        {
            if ((r & HighlightReason.Queen) != 0) return 6;
            if ((r & HighlightReason.Finish) != 0) return 5;
            if ((r & HighlightReason.Bank) != 0) return 4;
            if ((r & HighlightReason.Combination) != 0) return 3;
            if ((r & HighlightReason.Long) != 0) return 2;
            return 1;
        }

        private static HighlightReason MainReason(HighlightReason r)
        {
            foreach (HighlightReason one in new[] { HighlightReason.Queen, HighlightReason.Finish, HighlightReason.Bank, HighlightReason.Combination, HighlightReason.Several, HighlightReason.Long })
            {
                if ((r & one) != 0) return one;
            }

            return HighlightReason.None;
        }

        /// <summary>The striker's first event is a cushion, before it touched any disc.</summary>
        private static bool StrikerBankedFirst(IReadOnlyList<ShotEvent> events, int striker)
        {
            foreach (ShotEvent e in events)
            {
                if (e.Type == ShotEventType.CushionHit && e.Disc == striker) return true;
                if (e.Type == ShotEventType.DiscHit && (e.Disc == striker || e.Other == striker)) return false;
            }

            return false;
        }

        /// <summary>The disc that first touched <paramref name="disc"/> before <paramref name="time"/> (and that contact), or -1.</summary>
        private static int FirstTouchedBy(IReadOnlyList<ShotEvent> events, int disc, double time, out ShotEvent hit)
        {
            foreach (ShotEvent e in events)
            {
                if (e.Time > time) break;
                if (e.Type != ShotEventType.DiscHit) continue;
                hit = e;
                if (e.Disc == disc) return e.Other;
                if (e.Other == disc) return e.Disc;
            }

            hit = default;
            return -1;
        }

        /// <summary>How far <paramref name="disc"/> had come since its first contact when it made <paramref name="hit"/>.</summary>
        private static double RunBefore(IReadOnlyList<ShotEvent> events, int disc, ShotEvent hit)
        {
            foreach (ShotEvent e in events)
            {
                if (e.Time > hit.Time) break;
                bool involves = e.Type == ShotEventType.DiscHit ? e.Disc == disc || e.Other == disc : e.Disc == disc;
                if (involves) return (hit.Point - e.Point).Length;
            }

            return 0;
        }

        /// <summary>The disc bounced off a cushion, away from the pocket's mouth, before it dropped.</summary>
        private static bool BankedBefore(IReadOnlyList<ShotEvent> events, int disc, double time, Vec2 pocket)
        {
            foreach (ShotEvent e in events)
            {
                if (e.Time > time) break;
                if (e.Type == ShotEventType.CushionHit && e.Disc == disc && e.ImpactSpeed >= BankImpact && (e.Point - pocket).Length > MouthDistance) return true;
            }

            return false;
        }
    }
}
