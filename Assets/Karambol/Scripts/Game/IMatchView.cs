using System;
using Karambol.Core;

namespace Karambol.Game
{
    /// <summary>
    /// What the HUD and result screens need from whatever is running the match: a local match
    /// (<see cref="TurnManager"/>) or an online one (<see cref="OnlineMatchController"/>).
    /// </summary>
    public interface IMatchView
    {
        IMatch Match { get; }
        CarromSimulation Simulation { get; }

        string NameOf(int player);

        /// <summary>A scoring side's label: the player, or both partners' names in doubles.</summary>
        string SideName(int side);

        /// <summary>A person playing on this device.</summary>
        bool IsLocalHuman(int player);

        /// <summary>The one person on this device ("You"); grammar and messages address them directly.</summary>
        bool IsYou(int player);

        /// <summary>Played by the computer (local AI or the host's bot).</summary>
        bool IsComputer(int player);

        bool AiThinking { get; }
        float TurnTimeLeft { get; }

        /// <summary>Seconds the current turn allows; 0 when it is not timed.</summary>
        float TurnTimeLimit { get; }
        string LastMessage { get; }

        /// <summary>Short description of the match for the HUD (localized), e.g. "Board 2 of 8 · to 25".</summary>
        string MatchLabel { get; }

        /// <summary>The next board starts by itself (watch mode, online host).</summary>
        bool AutoContinueBoards { get; }

        event Action TurnStarted;
        event Action<StrokeOutcome> StrokeResolved;
        event Action<StrokeOutcome> BoardEnded;

        void ContinueToNextBoard();
        void Restart();
        void Stop();
    }

    /// <summary>Plain-language descriptions of strokes, shared by the local and online match runners (localized).</summary>
    public static class MatchText
    {
        /// <summary>"Trick shot 3 · Bank shot".</summary>
        public static string TrickTitle(TrickShot shot) => Loc.T("trick.mode", TrickShots.IndexOf(shot) + 1, TrickGoalName(shot.Goal));

        /// <summary>"Bank shot": the goal's short name.</summary>
        public static string TrickGoalName(TrickGoal goal) => Loc.T("trick.goal." + goal.ToString().ToLowerInvariant());

        /// <summary>What to do, for a clear the strokes for two and three stars, and whether the striker's spot is set.</summary>
        public static string TrickHelp(TrickShot shot)
        {
            string goal = shot.Goal == TrickGoal.Clear
                ? Loc.T("trick.help.clear", shot.Par, shot.Best)
                : Loc.T("trick.help." + shot.Goal.ToString().ToLowerInvariant());
            return shot.FixedOffset.HasValue ? Loc.Sentences(new[] { goal, Loc.T("trick.fixed") }) : goal;
        }

        /// <summary>Why the attempt missed: "In, but not off a cushion."</summary>
        public static string TrickMissText(TrickMiss miss) => Loc.T("trick.miss." + miss.ToString().ToLowerInvariant());

        public static string Describe(IMatchView view, StrokeOutcome o)
        {
            IMatch m = view.Match;
            string who = view.NameOf(o.Player);
            bool you = view.IsYou(o.Player);
            var parts = new System.Collections.Generic.List<string>();

            if (o.Foul == FoulKind.StrikerPocketed)
            {
                parts.Add(Loc.T("msg.foul.striker", who));
                if (m.Mode == GameMode.FreeForAll) parts.Add(Loc.T("msg.foul.points", o.PointsScored));
                else if (m.Mode == GameMode.Solo) parts.Add(Loc.T("msg.foul.solo"));
                else if (o.Returned.Count > 0) parts.Add(Loc.T("msg.foul.returned", Loc.Count("count.coin", o.Returned.Count)));
                if (o.PenaltyOwed) parts.Add(Loc.T("msg.foul.owes"));
            }
            else if (o.Foul == FoulKind.LastCoinBeforeQueen)
            {
                parts.Add(Loc.T("msg.foul.lastcoin", who));
            }
            else if (o.OwnPocketed + o.OpponentPocketed == 0 && !o.QueenPocketed)
            {
                parts.Add(Loc.T("msg.missed", who));
            }
            else
            {
                var items = new System.Collections.Generic.List<string>();
                bool points = m.Mode == GameMode.FreeForAll || m.Mode == GameMode.Solo;
                if (points)
                {
                    if (o.OwnPocketed > 0 || !o.QueenPocketed) items.Add(Loc.Count("count.coin", o.OwnPocketed));
                }
                else
                {
                    string own = o.Color == DiscKind.White ? "count.white" : "count.black";
                    string theirs = o.Color == DiscKind.White ? "count.black" : "count.white";
                    if (o.OwnPocketed > 0) items.Add(Loc.Count(own, o.OwnPocketed));
                    if (o.OpponentPocketed > 0) items.Add(Loc.Count(theirs, o.OpponentPocketed));
                }

                if (o.QueenPocketed) items.Add(Loc.T("item.queen"));
                parts.Add(points && o.PointsScored != 0
                    ? Loc.T("msg.pocketed.points", who, Loc.List(items), o.PointsScored)
                    : Loc.T("msg.pocketed", who, Loc.List(items)));
            }

            if (o.DuesPaid > 0) parts.Add(Loc.T("msg.duespaid", Loc.Count("count.owed", o.DuesPaid)));
            if (o.QueenAwaitingCover) parts.Add(Loc.T("msg.coverqueen"));
            if (o.QueenCovered) parts.Add(Loc.T("banner.queencovered"));
            if (o.QueenReturned) parts.Add(Loc.T("msg.queenback"));

            if (!o.BoardOver && m.Mode != GameMode.Solo)
            {
                parts.Add(o.TurnContinues
                    ? you ? Loc.T("msg.again.you") : Loc.T("msg.again", who)
                    : Loc.T("msg.next", view.NameOf(m.CurrentPlayer)));
            }

            return Loc.Sentences(parts);
        }

        /// <summary>
        /// Where a classic match stands, e.g. "Board 2 of 3 · to 9". A match still tied after its last board
        /// plays on: "Board 4, tie-break · to 9".
        /// </summary>
        public static string Progress(CarromGame game)
        {
            RulesConfig rules = game.Config;
            return game.BoardNumber <= rules.MaxBoards
                ? Loc.T("label.boardof", game.BoardNumber, rules.MaxBoards, rules.TargetScore)
                : Loc.T("label.tiebreak", game.BoardNumber, rules.TargetScore);
        }

        /// <summary>"Points · free for all" for a single board, "Points · round, board 2 of 4" for a round.</summary>
        public static string PointsProgress(FreestyleGame game) => game.Boards == 1
            ? Loc.T("label.points.single")
            : Loc.T("label.points.round", game.BoardNumber, game.Boards);

        /// <summary>"You break with white." / "Computer 2 breaks." (points games have no colours).</summary>
        public static string BreakText(IMatchView view, int player)
        {
            bool points = view.Match.Mode == GameMode.FreeForAll;
            return view.IsYou(player)
                ? Loc.T(points ? "msg.break.points.you" : "msg.break.you")
                : Loc.T(points ? "msg.break.points" : "msg.break", view.NameOf(player));
        }
    }
}
