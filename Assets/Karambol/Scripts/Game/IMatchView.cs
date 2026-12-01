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

        /// <summary>Played by the computer (local AI or the host's bot).</summary>
        bool IsComputer(int player);

        bool AiThinking { get; }
        float TurnTimeLeft { get; }

        /// <summary>Seconds the current turn allows; 0 when it is not timed.</summary>
        float TurnTimeLimit { get; }
        string LastMessage { get; }

        /// <summary>Short description of the match for the HUD, e.g. "Board 2 of 8 · to 25" or "Online · points".</summary>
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

    /// <summary>Plain-language descriptions of strokes, shared by the local and online match runners.</summary>
    public static class MatchText
    {
        public static string Describe(IMatchView view, StrokeOutcome o)
        {
            IMatch m = view.Match;
            string who = view.NameOf(o.Player);
            bool you = who == "You";
            var text = new System.Text.StringBuilder();

            if (o.Foul == FoulKind.StrikerPocketed)
            {
                text.Append("Foul! ").Append(who).Append(" pocketed the striker");
                if (m.Mode == GameMode.FreeForAll) text.Append($" ({o.PointsScored} points)");
                else if (m.Mode == GameMode.Solo) text.Append(" (+2 strokes)");
                else if (o.Returned.Count > 0) text.Append(", ").Append(Plural(o.Returned.Count, "coin")).Append(" back to the centre");
                if (o.PenaltyOwed) text.Append(", owes a coin");
                text.Append('.');
            }
            else if (o.Foul == FoulKind.LastCoinBeforeQueen)
            {
                text.Append("Foul! ").Append(who).Append(" pocketed the last coin before covering the queen.");
            }
            else if (o.OwnPocketed + o.OpponentPocketed == 0 && !o.QueenPocketed)
            {
                text.Append(who).Append(" missed.");
            }
            else if (m.Mode == GameMode.FreeForAll || m.Mode == GameMode.Solo)
            {
                text.Append(who).Append(" pocketed ").Append(Plural(o.OwnPocketed, "coin"));
                if (o.QueenPocketed) text.Append(" and the queen");
                if (o.PointsScored != 0) text.Append($": +{o.PointsScored}");
                text.Append('.');
            }
            else
            {
                DiscKind theirs = o.Color == DiscKind.White ? DiscKind.Black : DiscKind.White;
                text.Append(who).Append(" pocketed");
                bool any = false;
                if (o.OwnPocketed > 0) { text.Append(' ').Append(Plural(o.OwnPocketed, o.Color.ToString().ToLowerInvariant())); any = true; }
                if (o.OpponentPocketed > 0) { text.Append(any ? " and " : " ").Append(Plural(o.OpponentPocketed, theirs.ToString().ToLowerInvariant())); any = true; }
                if (o.QueenPocketed) text.Append(any ? " and the queen" : " the queen");
                text.Append('.');
            }

            if (o.DuesPaid > 0) text.Append(" Paid back ").Append(Plural(o.DuesPaid, "owed coin")).Append('.');
            if (o.QueenAwaitingCover) text.Append(" Cover the queen now!");
            if (o.QueenCovered) text.Append(" Queen covered!");
            if (o.QueenReturned) text.Append(" The queen goes back.");

            if (!o.BoardOver && m.Mode != GameMode.Solo)
            {
                text.Append(o.TurnContinues ? $" {who} {(you ? "play" : "plays")} again." : $" {view.NameOf(m.CurrentPlayer)} to play.");
            }

            return text.ToString();
        }

        public static string Plural(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";

        /// <summary>
        /// Where a classic match stands, e.g. "Board 2 of 3 · to 9". A match still tied after its last board
        /// plays on: "Board 4, tie-break · to 9".
        /// </summary>
        public static string Progress(CarromGame game)
        {
            RulesConfig rules = game.Config;
            string board = game.BoardNumber <= rules.MaxBoards
                ? $"Board {game.BoardNumber} of {rules.MaxBoards}"
                : $"Board {game.BoardNumber}, tie-break";
            return $"{board} · to {rules.TargetScore}";
        }

        /// <summary>"Points · free for all" for a single board, "Points · round, board 2 of 4" for a round.</summary>
        public static string PointsProgress(FreestyleGame game, string prefix) => game.Boards == 1
            ? $"{prefix} · free for all"
            : $"{prefix} · round, board {game.BoardNumber} of {game.Boards}";
    }
}
