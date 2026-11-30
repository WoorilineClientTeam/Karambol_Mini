using System;
using System.Collections.Generic;

namespace Karambol.Core
{
    public enum QueenStatus : byte
    {
        OnBoard,

        /// <summary>Pocketed; <see cref="CarromGame.QueenPlayer"/> must pocket one of their own coins on the next stroke to keep it.</summary>
        AwaitingCover,

        /// <summary>Pocketed and covered by <see cref="CarromGame.QueenPlayer"/>.</summary>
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

    /// <summary>What one stroke did under the rules, for the HUD and for logs.</summary>
    public sealed class StrokeOutcome
    {
        public int Player;
        public DiscKind Color;

        public int OwnPocketed;
        public int OpponentPocketed;
        public bool QueenPocketed;
        public bool StrikerPocketed;

        public FoulKind Foul;
        public bool TurnContinues;

        /// <summary>Discs put back on the board (returned coins, penalty coins, a returned queen), in order.</summary>
        public readonly List<int> Returned = new List<int>();

        /// <summary>A penalty coin was owed instead of returned (the player had none pocketed yet).</summary>
        public bool PenaltyOwed;

        /// <summary>Own coins this stroke that went back to pay earlier penalties.</summary>
        public int DuesPaid;

        public bool QueenCovered;
        public bool QueenReturned;
        public bool QueenAwaitingCover;

        public bool BoardOver;
        public int BoardWinner = -1;
        public int BoardPoints;
        public bool QueenBonus;

        public bool MatchOver;
        public int MatchWinner = -1;
    }

    /// <summary>
    /// Singles carrom rules (ICF laws, simplified) on top of <see cref="CarromSimulation"/>.
    /// <para>
    /// After each stroke the game reads which discs were pocketed, decides fouls, the queen, penalties and
    /// whose turn it is, puts returned coins back on the board, and scores the board when one colour is cleared.
    /// The player who breaks a board plays white; the break alternates between boards.
    /// </para>
    /// </summary>
    public sealed class CarromGame
    {
        public const int PlayerCount = 2;

        private readonly int[] scores = new int[PlayerCount];
        private readonly int[] owed = new int[PlayerCount];

        public CarromGame(RulesConfig config = null)
        {
            Config = config ?? new RulesConfig();
            NewMatch();
        }

        private CarromGame(CarromGame other)
        {
            Config = other.Config;
            Array.Copy(other.scores, scores, scores.Length);
            Array.Copy(other.owed, owed, owed.Length);
            CurrentPlayer = other.CurrentPlayer;
            BreakingPlayer = other.BreakingPlayer;
            BoardNumber = other.BoardNumber;
            Queen = other.Queen;
            QueenPlayer = other.QueenPlayer;
            BoardOver = other.BoardOver;
            MatchOver = other.MatchOver;
            MatchWinner = other.MatchWinner;
            LastOutcome = other.LastOutcome;
        }

        /// <summary>Independent copy, for trying strokes without affecting the real match (AI search).</summary>
        public CarromGame Clone() => new CarromGame(this);

        public RulesConfig Config { get; }
        public int CurrentPlayer { get; private set; }
        public int BreakingPlayer { get; private set; }

        /// <summary>1-based number of the board being played.</summary>
        public int BoardNumber { get; private set; }

        public QueenStatus Queen { get; private set; }

        /// <summary>Who pocketed (awaiting cover) or covered the queen; -1 while it is on the board.</summary>
        public int QueenPlayer { get; private set; } = -1;

        public bool BoardOver { get; private set; }
        public bool MatchOver { get; private set; }
        public int MatchWinner { get; private set; } = -1;
        public StrokeOutcome LastOutcome { get; private set; }

        public int CurrentSeat => SeatOf(CurrentPlayer);

        /// <summary>Players sit opposite each other: player 0 south, player 1 north.</summary>
        public static int SeatOf(int player) => player == 0 ? 0 : 2;

        public static int Opponent(int player) => 1 - player;

        public int Score(int player) => scores[player];

        /// <summary>Penalty coins the player still owes (taken from the next own coin they pocket).</summary>
        public int Owed(int player) => owed[player];

        /// <summary>The breaking player plays white.</summary>
        public DiscKind ColorOf(int player) => player == BreakingPlayer ? DiscKind.White : DiscKind.Black;

        /// <summary>For handicaps, resuming a saved match and tests.</summary>
        public void SetScore(int player, int score) => scores[player] = score;

        public void NewMatch()
        {
            Array.Clear(scores, 0, scores.Length);
            MatchOver = false;
            MatchWinner = -1;
            BreakingPlayer = 0;
            BoardNumber = 1;
            ResetBoardState();
        }

        /// <summary>After a board is over: the other player breaks (and plays white). Lay the board out again alongside.</summary>
        public void StartNextBoard()
        {
            if (MatchOver)
            {
                throw new InvalidOperationException("The match is over.");
            }

            BreakingPlayer = Opponent(BreakingPlayer);
            BoardNumber++;
            ResetBoardState();
        }

        /// <summary>
        /// Gives up the current turn without a stroke (turn timer ran out). A queen awaiting this player's
        /// cover goes back to the centre.
        /// </summary>
        public void PassTurn(CarromSimulation sim)
        {
            if (BoardOver)
            {
                return;
            }

            if (Queen == QueenStatus.AwaitingCover && QueenPlayer == CurrentPlayer)
            {
                ReturnQueen(sim, null);
            }

            CurrentPlayer = Opponent(CurrentPlayer);
        }

        /// <summary>
        /// Applies the rules to the stroke the current player just made. <paramref name="events"/> are that
        /// stroke's events (<see cref="CarromSimulation.Events"/> after it settles). Returned discs are put back
        /// on the board in <paramref name="sim"/>.
        /// </summary>
        public StrokeOutcome ResolveStroke(CarromSimulation sim, IReadOnlyList<ShotEvent> events)
        {
            if (BoardOver)
            {
                throw new InvalidOperationException("The board is over; start the next board first.");
            }

            int player = CurrentPlayer;
            DiscKind own = ColorOf(player);
            DiscKind other = Other(own);
            var o = new StrokeOutcome { Player = player, Color = own };

            var ownThis = new List<int>();
            int queenIndex = -1;
            foreach (ShotEvent e in events)
            {
                if (e.Type != ShotEventType.Pocketed)
                {
                    continue;
                }

                DiscKind kind = sim[e.Disc].Kind;
                if (kind == own) ownThis.Add(e.Disc);
                else if (kind == other) o.OpponentPocketed++;
                else if (kind == DiscKind.Queen) queenIndex = e.Disc;
                else if (kind == DiscKind.Striker) o.StrikerPocketed = true;
            }

            o.OwnPocketed = ownThis.Count;
            o.QueenPocketed = queenIndex >= 0;
            int ownOffBefore = CountOff(sim, own) - ownThis.Count;
            bool queenWasAwaiting = Queen == QueenStatus.AwaitingCover && QueenPlayer == player;

            if (o.StrikerPocketed)
            {
                // Foul: this stroke's own coins come back, a queen pocketed now or awaiting cover comes back,
                // plus one penalty coin (owed if there is none to give).
                o.Foul = FoulKind.StrikerPocketed;
                foreach (int i in ownThis) Return(sim, i, o);
                if (o.QueenPocketed || queenWasAwaiting) ReturnQueen(sim, o);
                GivePenaltyCoin(sim, player, own, ownThis, o);
                o.TurnContinues = false;
            }
            else
            {
                if (queenWasAwaiting)
                {
                    if (ownThis.Count > 0) CoverQueen(player, o);
                    else ReturnQueen(sim, o);
                }

                if (o.QueenPocketed)
                {
                    if (ownThis.Count > 0)
                    {
                        CoverQueen(player, o);
                    }
                    else if (ownOffBefore > 0)
                    {
                        Queen = QueenStatus.AwaitingCover;
                        QueenPlayer = player;
                        o.QueenAwaitingCover = true;
                    }
                    else
                    {
                        // The queen only counts once the player has pocketed a coin of their own.
                        ReturnQueen(sim, o);
                    }
                }

                // Earlier penalties are paid from this stroke's own coins.
                int pay = Math.Min(owed[player], ownThis.Count);
                for (int k = 0; k < pay; k++)
                {
                    Return(sim, ownThis[ownThis.Count - 1 - k], o);
                }

                owed[player] -= pay;
                o.DuesPaid = pay;

                if (Config.LastCoinBeforeQueenIsFoul && ownThis.Count > pay && CountOnBoard(sim, own) == 0 && Queen != QueenStatus.Covered)
                {
                    o.Foul = FoulKind.LastCoinBeforeQueen;
                    var stillOff = new List<int>(ownThis.GetRange(0, ownThis.Count - pay));
                    int last = stillOff[stillOff.Count - 1];
                    Return(sim, last, o);
                    GivePenaltyCoin(sim, player, own, stillOff, o);
                    o.TurnContinues = false;
                }
                else
                {
                    o.TurnContinues = ownThis.Count > 0 || o.QueenAwaitingCover;
                }
            }

            ScoreBoardIfOver(sim, player, own, o);

            if (!o.BoardOver && !o.TurnContinues)
            {
                CurrentPlayer = Opponent(player);
            }

            LastOutcome = o;
            return o;
        }

        private void ScoreBoardIfOver(CarromSimulation sim, int player, DiscKind own, StrokeOutcome o)
        {
            int ownLeft = CountOnBoard(sim, own);
            int otherLeft = CountOnBoard(sim, Other(own));
            if (ownLeft > 0 && otherLeft > 0)
            {
                return;
            }

            // The player whose colour is cleared wins the board, whoever pocketed the last coin.
            int winner = ownLeft == 0 ? player : Opponent(player);
            int loserLeft = ownLeft == 0 ? otherLeft : ownLeft;
            bool queenBonus = Queen == QueenStatus.Covered && QueenPlayer == winner && scores[winner] < Config.QueenPointsBelowScore;
            int points = loserLeft + (queenBonus ? Config.QueenPoints : 0);

            scores[winner] += points;
            BoardOver = true;
            o.BoardOver = true;
            o.BoardWinner = winner;
            o.BoardPoints = points;
            o.QueenBonus = queenBonus;
            o.TurnContinues = false;

            if (scores[winner] >= Config.TargetScore)
            {
                EndMatch(winner, o);
            }
            else if (BoardNumber >= Config.MaxBoards && scores[0] != scores[1])
            {
                EndMatch(scores[0] > scores[1] ? 0 : 1, o);
            }
        }

        private void EndMatch(int winner, StrokeOutcome o)
        {
            MatchOver = true;
            MatchWinner = winner;
            o.MatchOver = true;
            o.MatchWinner = winner;
        }

        private void ResetBoardState()
        {
            CurrentPlayer = BreakingPlayer;
            Array.Clear(owed, 0, owed.Length);
            Queen = QueenStatus.OnBoard;
            QueenPlayer = -1;
            BoardOver = false;
            LastOutcome = null;
        }

        private void CoverQueen(int player, StrokeOutcome o)
        {
            Queen = QueenStatus.Covered;
            QueenPlayer = player;
            o.QueenCovered = true;
        }

        private void ReturnQueen(CarromSimulation sim, StrokeOutcome o)
        {
            for (int i = 0; i < sim.DiscCount; i++)
            {
                if (sim[i].Kind == DiscKind.Queen && !sim[i].IsOnBoard)
                {
                    Return(sim, i, o);
                }
            }

            Queen = QueenStatus.OnBoard;
            QueenPlayer = -1;
            if (o != null)
            {
                o.QueenReturned = true;
            }
        }

        /// <summary>Returns one of the player's coins pocketed before this stroke, or records it as owed.</summary>
        private void GivePenaltyCoin(CarromSimulation sim, int player, DiscKind own, List<int> exclude, StrokeOutcome o)
        {
            for (int i = 0; i < sim.DiscCount; i++)
            {
                if (sim[i].Kind == own && !sim[i].IsOnBoard && !exclude.Contains(i))
                {
                    Return(sim, i, o);
                    return;
                }
            }

            owed[player]++;
            o.PenaltyOwed = true;
        }

        private static void Return(CarromSimulation sim, int index, StrokeOutcome o)
        {
            CenterPlacement.ReturnToBoard(sim, index);
            o?.Returned.Add(index);
        }

        private static DiscKind Other(DiscKind color) => color == DiscKind.White ? DiscKind.Black : DiscKind.White;

        private static int CountOnBoard(CarromSimulation sim, DiscKind kind)
        {
            int n = 0;
            for (int i = 0; i < sim.DiscCount; i++)
            {
                if (sim[i].Kind == kind && sim[i].IsOnBoard) n++;
            }

            return n;
        }

        private static int CountOff(CarromSimulation sim, DiscKind kind)
        {
            int n = 0;
            for (int i = 0; i < sim.DiscCount; i++)
            {
                if (sim[i].Kind == kind && !sim[i].IsOnBoard) n++;
            }

            return n;
        }
    }
}
