using System;
using System.Collections.Generic;

namespace Karambol.Core
{
    /// <summary>
    /// A trick shot played solo from the south base line, under the solo points rules (<see cref="FreestyleGame"/>)
    /// for what each stroke pockets and fouls.
    /// <list type="bullet">
    /// <item>A clear (<see cref="TrickGoal.Clear"/>) is one board: made when the board is clear, counted in strokes.</item>
    /// <item>A one-stroke goal ends the board after every stroke: made when the stroke meets the goal, otherwise the
    /// next board is the same layout again (<see cref="StartNextBoard"/>) and the next attempt.</item>
    /// </list>
    /// The board is laid out by the caller from <see cref="TrickShot.Layout"/>, so disc indices match it.
    /// </summary>
    public sealed class TrickShotGame : IMatch
    {
        private readonly Disc[] start;
        private FreestyleGame board;

        public TrickShotGame(TrickShot puzzle, BoardSpec boardSpec)
        {
            Puzzle = puzzle ?? throw new ArgumentNullException(nameof(puzzle));
            start = puzzle.Layout(boardSpec ?? throw new ArgumentNullException(nameof(boardSpec)));
            board = new FreestyleGame(1);
            Attempt = 1;
        }

        private TrickShotGame(TrickShotGame other)
        {
            Puzzle = other.Puzzle;
            start = other.start;
            board = (FreestyleGame)other.board.CloneMatch();
            Attempt = other.Attempt;
            BoardOver = other.BoardOver;
            Made = other.Made;
            LastOutcome = other.LastOutcome;
            LastMiss = other.LastMiss;
        }

        public TrickShot Puzzle { get; }

        /// <summary>The attempt being played (one-stroke goals; always 1 for a clear).</summary>
        public int Attempt { get; private set; }

        /// <summary>The goal is met: the match is over.</summary>
        public bool Made { get; private set; }

        /// <summary>Why the last one-stroke attempt missed (<see cref="TrickMiss.None"/> when made, or for a clear).</summary>
        public TrickMiss LastMiss { get; private set; }

        /// <summary>What the stars go by: strokes on the board (a clear) or attempts (a one-stroke goal).</summary>
        public int Count => Puzzle.OneStroke ? Attempt : board.Strokes;

        public GameMode Mode => GameMode.Solo;
        public int PlayerCount => 1;
        public int SideCount => 1;
        public int SideOf(int player) => 0;
        public int SeatOf(int player) => 0;
        public int CurrentPlayer => 0;
        public int CurrentSeat => 0;

        /// <summary>Always the south base line: the layouts are made for it.</summary>
        public bool AnySeat => false;

        public bool IsBreak => board.IsBreak;
        public int BoardNumber => Attempt;
        public bool BoardOver { get; private set; }
        public bool MatchOver => Made;
        public int MatchWinner => Made ? 0 : -1;
        public QueenStatus Queen => board.Queen;
        public int QueenPlayer => board.QueenPlayer;
        public StrokeOutcome LastOutcome { get; private set; }

        public int Score(int side) => board.Score(0);
        public int Owed(int side) => 0;
        public DiscKind ColorOf(int player) => DiscKind.Striker;
        public bool IsTarget(int player, DiscKind kind) => kind != DiscKind.Striker;

        public StrokeOutcome ResolveStroke(CarromSimulation sim, IReadOnlyList<ShotEvent> events)
        {
            if (BoardOver)
            {
                throw new InvalidOperationException("The board is over.");
            }

            StrokeOutcome o = board.ResolveStroke(sim, events);
            if (Puzzle.OneStroke)
            {
                // Every attempt is one stroke from the layout as laid out, so it is what stood before this one.
                LastMiss = TrickShot.Judge(Puzzle.Goal, start, events, sim.StrikerIndex, sim.Board);
                Made = LastMiss == TrickMiss.None;
                o.Strokes = Attempt;
                o.TurnContinues = false;
                o.BoardOver = true;
                o.BoardWinner = Made ? 0 : -1;
                o.MatchOver = Made;
                o.MatchWinner = Made ? 0 : -1;
            }
            else
            {
                Made = o.BoardOver;
            }

            BoardOver = o.BoardOver;
            LastOutcome = o;
            return o;
        }

        public void PassTurn(CarromSimulation sim) => board.PassTurn(sim);

        /// <summary>A one-stroke goal missed: the next attempt, on the same layout (laid out again by the caller).</summary>
        public void StartNextBoard()
        {
            if (!Puzzle.OneStroke || Made || !BoardOver)
            {
                throw new InvalidOperationException("No next attempt.");
            }

            Attempt++;
            board = new FreestyleGame(1);
            BoardOver = false;
            LastOutcome = null;
        }

        public double EvaluateForAi(StrokeOutcome outcome, CarromSimulation after, int player)
        {
            if (outcome.MatchOver) return 1000;
            if (Puzzle.OneStroke) return outcome.OwnPocketed - (outcome.StrikerPocketed ? 5 : 0);
            return board.EvaluateForAi(outcome, after, player);
        }

        public IMatch CloneMatch() => new TrickShotGame(this);

        public MatchState Capture()
        {
            MatchState state = board.Capture();
            state.BoardNumber = Attempt;
            state.BoardOver = BoardOver;
            state.MatchOver = Made;
            state.MatchWinner = MatchWinner;
            return state;
        }

        public void Restore(MatchState state)
        {
            board.Restore(state);
            Attempt = Math.Max(1, state.BoardNumber);
            BoardOver = state.BoardOver;
            Made = state.MatchOver;
        }
    }
}
