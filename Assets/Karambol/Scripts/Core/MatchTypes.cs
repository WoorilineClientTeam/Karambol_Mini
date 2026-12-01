using System;
using System.Collections.Generic;

namespace Karambol.Core
{
    public enum GameMode : byte
    {
        /// <summary>Two players, ICF rules: each player has a colour.</summary>
        Singles,

        /// <summary>Four players in two teams (partners sit opposite), ICF rules: each team has a colour.</summary>
        Doubles,

        /// <summary>Two to four players each for themselves; every coin is worth points to whoever pockets it.</summary>
        FreeForAll,

        /// <summary>One player clears the board in as few strokes as possible.</summary>
        Solo,
    }

    public enum QueenStatus : byte
    {
        OnBoard,

        /// <summary>Pocketed; <see cref="IMatch.QueenPlayer"/> must pocket a coin that counts for them on the next stroke to keep it.</summary>
        AwaitingCover,

        /// <summary>Pocketed and covered by <see cref="IMatch.QueenPlayer"/>.</summary>
        Covered,
    }

    public enum FoulKind : byte
    {
        None,

        /// <summary>The striker went into a pocket.</summary>
        StrikerPocketed,

        /// <summary>The player's last coin went in while the queen was still uncovered.</summary>
        LastCoinBeforeQueen,
    }

    /// <summary>What one stroke did under the rules, for the HUD, the AI and logs.</summary>
    public sealed class StrokeOutcome
    {
        public int Player;

        /// <summary>The scoring side the player belongs to (team in doubles, the player otherwise).</summary>
        public int Side;

        /// <summary>The player's colour in the ICF modes; <see cref="DiscKind.Striker"/> when colours do not matter.</summary>
        public DiscKind Color = DiscKind.Striker;

        /// <summary>Coins that counted for the player (their colour, or any coin in points modes).</summary>
        public int OwnPocketed;
        public int OpponentPocketed;
        public bool QueenPocketed;
        public bool StrikerPocketed;

        public FoulKind Foul;
        public bool TurnContinues;

        /// <summary>Discs put back on the board (returned coins, penalty coins, a returned queen), in order.</summary>
        public readonly List<int> Returned = new List<int>();

        /// <summary>A penalty coin was owed instead of returned (nothing pocketed yet to give back).</summary>
        public bool PenaltyOwed;

        /// <summary>Own coins this stroke that went back to pay earlier penalties.</summary>
        public int DuesPaid;

        public bool QueenCovered;
        public bool QueenReturned;
        public bool QueenAwaitingCover;

        /// <summary>Points mode: points this stroke earned (after any penalty).</summary>
        public int PointsScored;

        /// <summary>Solo: strokes counted so far, penalties included.</summary>
        public int Strokes;

        public bool BoardOver;

        /// <summary>Winning side of the board, or -1 (a points-mode tie).</summary>
        public int BoardWinner = -1;
        public int BoardPoints;
        public bool QueenBonus;

        public bool MatchOver;
        public int MatchWinner = -1;
    }

    /// <summary>Everything about a match that is not on the board, for snapshots (online sync, saves).</summary>
    [Serializable]
    public sealed class MatchState
    {
        public GameMode Mode;
        public int PlayerCount;
        public int CurrentPlayer;
        public int BreakingPlayer;
        public int BoardNumber;
        public QueenStatus Queen;
        public int QueenPlayer;
        public bool BoardOver;
        public bool MatchOver;
        public int MatchWinner;

        /// <summary>Strokes played: on this board (ICF modes) or in the game (points; solo adds penalty strokes and timeouts).</summary>
        public int Strokes;
        public int[] Scores = Array.Empty<int>();
        public int[] Owed = Array.Empty<int>();
    }

    /// <summary>
    /// A set of rules running a match on a <see cref="CarromSimulation"/>: whose turn it is, what a stroke did,
    /// scores and the end of boards and the match. The game, the AI and the network layer only use this.
    /// </summary>
    public interface IMatch
    {
        GameMode Mode { get; }
        int PlayerCount { get; }

        /// <summary>Scoring sides: two teams in the ICF modes, one per player in points modes.</summary>
        int SideCount { get; }

        int SideOf(int player);
        int SeatOf(int player);

        int CurrentPlayer { get; }

        /// <summary>Where the current player shoots from (the default side when <see cref="AnySeat"/>).</summary>
        int CurrentSeat { get; }

        /// <summary>
        /// The current player may shoot from any side's base line, not only <see cref="CurrentSeat"/> (the solo
        /// challenge: otherwise coins that drift behind the player's own base line could only be reached by
        /// banking off the far cushion).
        /// </summary>
        bool AnySeat { get; }

        /// <summary>
        /// No stroke has been played on this board yet: the next one is the break. A turn that runs out of time is
        /// not a stroke, so the next player then breaks. The turn timer leaves the break alone.
        /// </summary>
        bool IsBreak { get; }
        int BoardNumber { get; }
        bool BoardOver { get; }
        bool MatchOver { get; }

        /// <summary>Winning side, or -1 (none yet, or a tie).</summary>
        int MatchWinner { get; }

        QueenStatus Queen { get; }

        /// <summary>Who pocketed (awaiting cover) or covered the queen; -1 while it is on the board.</summary>
        int QueenPlayer { get; }

        StrokeOutcome LastOutcome { get; }

        int Score(int side);

        /// <summary>Penalty coins a side still owes (ICF modes); 0 elsewhere.</summary>
        int Owed(int side);

        /// <summary>The colour a player must pocket, or <see cref="DiscKind.Striker"/> when any coin counts.</summary>
        DiscKind ColorOf(int player);

        /// <summary>Would pocketing a disc of this kind help this player (AI target choice)?</summary>
        bool IsTarget(int player, DiscKind kind);

        StrokeOutcome ResolveStroke(CarromSimulation sim, IReadOnlyList<ShotEvent> events);

        /// <summary>Gives up the current turn without a stroke (timer ran out).</summary>
        void PassTurn(CarromSimulation sim);

        void StartNextBoard();

        /// <summary>How good a stroke's result is for <paramref name="player"/>; higher is better (AI search).</summary>
        double EvaluateForAi(StrokeOutcome outcome, CarromSimulation after, int player);

        IMatch CloneMatch();

        MatchState Capture();
        void Restore(MatchState state);
    }

    /// <summary>Helpers shared by the rule sets.</summary>
    public static class MatchUtil
    {
        public static int CountOnBoard(CarromSimulation sim, DiscKind kind)
        {
            int n = 0;
            for (int i = 0; i < sim.DiscCount; i++)
            {
                if (sim[i].Kind == kind && sim[i].IsOnBoard) n++;
            }

            return n;
        }

        public static int CountOff(CarromSimulation sim, DiscKind kind)
        {
            int n = 0;
            for (int i = 0; i < sim.DiscCount; i++)
            {
                if (sim[i].Kind == kind && !sim[i].IsOnBoard) n++;
            }

            return n;
        }

        /// <summary>Seats used by <paramref name="players"/> players: opposite each other for two, counter-clockwise otherwise.</summary>
        public static int SeatFor(int player, int players) => players == 2 ? (player == 0 ? 0 : 2) : player;

        /// <summary>How many coins of a colour sit close to a pocket (easy pots next stroke).</summary>
        public static double NearPockets(CarromSimulation sim, Func<DiscKind, bool> counts)
        {
            BoardSpec board = sim.Board;
            double total = 0;
            for (int i = 0; i < sim.DiscCount; i++)
            {
                Disc d = sim[i];
                if (!d.IsOnBoard || d.Kind == DiscKind.Striker || !counts(d.Kind)) continue;
                double nearest = double.MaxValue;
                for (int p = 0; p < BoardSpec.PocketCount; p++)
                {
                    nearest = Math.Min(nearest, Vec2.Distance(d.Position, board.PocketCenter(p)));
                }

                total += Math.Max(0, 1 - nearest / 0.35) * 1.5;
            }

            return total;
        }
    }
}
