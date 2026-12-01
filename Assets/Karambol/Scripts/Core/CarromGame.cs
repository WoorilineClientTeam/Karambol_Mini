using System;
using System.Collections.Generic;

namespace Karambol.Core
{
    /// <summary>
    /// ICF carrom rules (simplified) for singles (2 players) and doubles (4 players in two teams).
    /// <para>
    /// After each stroke the game reads which discs were pocketed, decides fouls, the queen, penalties and
    /// whose turn it is, puts returned coins back on the board, and scores the board when one colour is cleared.
    /// In doubles, partners sit opposite (players 0 and 2 against 1 and 3), share a colour, a score and any owed
    /// coins, and play passes counter-clockwise. The side that breaks a board plays white; the break moves on to
    /// the next player each board.
    /// </para>
    /// </summary>
    public sealed class CarromGame : IMatch
    {
        public const int Sides = 2;

        private readonly int[] scores = new int[Sides];
        private readonly int[] owed = new int[Sides];

        public CarromGame(RulesConfig config = null, int playerCount = 2)
        {
            if (playerCount != 2 && playerCount != 4)
            {
                throw new ArgumentOutOfRangeException(nameof(playerCount), "ICF carrom is played by 2 (singles) or 4 (doubles).");
            }

            Config = config ?? new RulesConfig();
            PlayerCount = playerCount;
            NewMatch();
        }

        private CarromGame(CarromGame other)
        {
            Config = other.Config;
            PlayerCount = other.PlayerCount;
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
            BoardStrokes = other.BoardStrokes;
            LastOutcome = other.LastOutcome;
        }

        public RulesConfig Config { get; }
        public GameMode Mode => PlayerCount == 4 ? GameMode.Doubles : GameMode.Singles;
        public int PlayerCount { get; }
        public int SideCount => Sides;
        public int CurrentPlayer { get; private set; }
        public int BreakingPlayer { get; private set; }

        /// <summary>1-based number of the board being played.</summary>
        public int BoardNumber { get; private set; }

        public QueenStatus Queen { get; private set; }
        public int QueenPlayer { get; private set; } = -1;
        public bool BoardOver { get; private set; }
        public bool MatchOver { get; private set; }

        /// <summary>Winning side (team), or -1.</summary>
        public int MatchWinner { get; private set; } = -1;

        public StrokeOutcome LastOutcome { get; private set; }

        /// <summary>Strokes played on this board so far (a turn that timed out is not one).</summary>
        public int BoardStrokes { get; private set; }

        public bool IsBreak => BoardStrokes == 0;

        public int CurrentSeat => SeatOf(CurrentPlayer);
        public bool AnySeat => false;

        /// <summary>Singles: player 0 south, player 1 north. Doubles: players 0-3 counter-clockwise from south.</summary>
        public int SeatOf(int player) => MatchUtil.SeatFor(player, PlayerCount);

        /// <summary>Doubles: partners 0 and 2 are side 0, partners 1 and 3 side 1. Singles: the player.</summary>
        public int SideOf(int player) => PlayerCount == 4 ? player % 2 : player;

        public int NextPlayer(int player) => (player + 1) % PlayerCount;

        /// <summary>Score of a side (in singles, side = player).</summary>
        public int Score(int side) => scores[side];

        /// <summary>Penalty coins a side still owes (taken from its next own coin pocketed).</summary>
        public int Owed(int side) => owed[side];

        /// <summary>The breaking side plays white.</summary>
        public DiscKind ColorOfSide(int side) => side == SideOf(BreakingPlayer) ? DiscKind.White : DiscKind.Black;

        public DiscKind ColorOf(int player) => ColorOfSide(SideOf(player));

        public bool IsTarget(int player, DiscKind kind) => kind == ColorOf(player) || kind == DiscKind.Queen;

        /// <summary>For handicaps, resuming a saved match and tests.</summary>
        public void SetScore(int side, int score) => scores[side] = score;

        public IMatch CloneMatch() => new CarromGame(this);

        public CarromGame Clone() => new CarromGame(this);

        public void NewMatch()
        {
            Array.Clear(scores, 0, scores.Length);
            MatchOver = false;
            MatchWinner = -1;
            BreakingPlayer = 0;
            BoardNumber = 1;
            ResetBoardState();
        }

        /// <summary>After a board is over: the next player breaks (and that side plays white). Lay the board out again alongside.</summary>
        public void StartNextBoard()
        {
            if (MatchOver)
            {
                throw new InvalidOperationException("The match is over.");
            }

            BreakingPlayer = NextPlayer(BreakingPlayer);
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

            CurrentPlayer = NextPlayer(CurrentPlayer);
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

            BoardStrokes++;
            int player = CurrentPlayer;
            int side = SideOf(player);
            DiscKind own = ColorOf(player);
            DiscKind other = Other(own);
            var o = new StrokeOutcome { Player = player, Side = side, Color = own };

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
            int ownOffBefore = MatchUtil.CountOff(sim, own) - ownThis.Count;
            bool queenWasAwaiting = Queen == QueenStatus.AwaitingCover && QueenPlayer == player;

            if (o.StrikerPocketed)
            {
                // Foul: this stroke's own coins come back, a queen pocketed now or awaiting cover comes back,
                // plus one penalty coin (owed if there is none to give).
                o.Foul = FoulKind.StrikerPocketed;
                foreach (int i in ownThis) Return(sim, i, o);
                if (o.QueenPocketed || queenWasAwaiting) ReturnQueen(sim, o);
                GivePenaltyCoin(sim, side, own, ownThis, o);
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
                        // The queen only counts once the side has pocketed a coin of its own.
                        ReturnQueen(sim, o);
                    }
                }

                // Earlier penalties are paid from this stroke's own coins.
                int pay = Math.Min(owed[side], ownThis.Count);
                for (int k = 0; k < pay; k++)
                {
                    Return(sim, ownThis[ownThis.Count - 1 - k], o);
                }

                owed[side] -= pay;
                o.DuesPaid = pay;

                if (Config.LastCoinBeforeQueenIsFoul && ownThis.Count > pay && MatchUtil.CountOnBoard(sim, own) == 0 && Queen != QueenStatus.Covered)
                {
                    o.Foul = FoulKind.LastCoinBeforeQueen;
                    var stillOff = new List<int>(ownThis.GetRange(0, ownThis.Count - pay));
                    int last = stillOff[stillOff.Count - 1];
                    Return(sim, last, o);
                    GivePenaltyCoin(sim, side, own, stillOff, o);
                    o.TurnContinues = false;
                }
                else
                {
                    o.TurnContinues = ownThis.Count > 0 || o.QueenAwaitingCover;
                }
            }

            ScoreBoardIfOver(sim, side, own, o);

            if (!o.BoardOver && !o.TurnContinues)
            {
                CurrentPlayer = NextPlayer(player);
            }

            LastOutcome = o;
            return o;
        }

        /// <summary>
        /// AI scoring: winning or losing the board dominates; then own coins and the queen pocketed, fouls,
        /// keeping the turn, and how many coins each side has left near pockets.
        /// </summary>
        public double EvaluateForAi(StrokeOutcome o, CarromSimulation after, int player)
        {
            int side = SideOf(player);
            if (o.BoardOver)
            {
                return o.BoardWinner == side ? 1000 + 10 * o.BoardPoints : -1000 - 10 * o.BoardPoints;
            }

            double score = 10 * o.OwnPocketed - 7 * o.OpponentPocketed;
            if (o.QueenCovered) score += 18;
            if (o.QueenAwaitingCover) score += 5;
            if (o.Foul == FoulKind.StrikerPocketed) score -= 25;
            if (o.Foul == FoulKind.LastCoinBeforeQueen) score -= 20;
            if (o.PenaltyOwed) score -= 5;
            if (o.TurnContinues) score += 6;

            DiscKind mine = ColorOf(player);
            DiscKind theirs = Other(mine);
            double good = MatchUtil.NearPockets(after, k => k == mine);
            double bad = MatchUtil.NearPockets(after, k => k == theirs);
            score += o.TurnContinues ? good - 0.3 * bad : 0.5 * good - bad;
            return score;
        }

        public MatchState Capture() => new MatchState
        {
            Mode = Mode,
            PlayerCount = PlayerCount,
            CurrentPlayer = CurrentPlayer,
            BreakingPlayer = BreakingPlayer,
            BoardNumber = BoardNumber,
            Queen = Queen,
            QueenPlayer = QueenPlayer,
            BoardOver = BoardOver,
            MatchOver = MatchOver,
            MatchWinner = MatchWinner,
            Strokes = BoardStrokes,
            Scores = (int[])scores.Clone(),
            Owed = (int[])owed.Clone(),
        };

        public void Restore(MatchState s)
        {
            if (s.PlayerCount != PlayerCount || s.Mode != Mode)
            {
                throw new ArgumentException("Snapshot is for a different kind of match.");
            }

            CurrentPlayer = s.CurrentPlayer;
            BreakingPlayer = s.BreakingPlayer;
            BoardNumber = s.BoardNumber;
            Queen = s.Queen;
            QueenPlayer = s.QueenPlayer;
            BoardOver = s.BoardOver;
            MatchOver = s.MatchOver;
            MatchWinner = s.MatchWinner;
            BoardStrokes = s.Strokes;
            Array.Copy(s.Scores, scores, scores.Length);
            Array.Copy(s.Owed, owed, owed.Length);
        }

        private void ScoreBoardIfOver(CarromSimulation sim, int side, DiscKind own, StrokeOutcome o)
        {
            int ownLeft = MatchUtil.CountOnBoard(sim, own);
            int otherLeft = MatchUtil.CountOnBoard(sim, Other(own));
            if (ownLeft > 0 && otherLeft > 0)
            {
                return;
            }

            // The side whose colour is cleared wins the board, whoever pocketed the last coin.
            int winner = ownLeft == 0 ? side : 1 - side;
            int loserLeft = ownLeft == 0 ? otherLeft : ownLeft;
            bool queenBonus = Queen == QueenStatus.Covered && SideOf(QueenPlayer) == winner && scores[winner] < Config.QueenPointsBelowScore;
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
            BoardStrokes = 0;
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

        /// <summary>Returns one of the side's coins pocketed before this stroke, or records it as owed.</summary>
        private void GivePenaltyCoin(CarromSimulation sim, int side, DiscKind own, List<int> exclude, StrokeOutcome o)
        {
            for (int i = 0; i < sim.DiscCount; i++)
            {
                if (sim[i].Kind == own && !sim[i].IsOnBoard && !exclude.Contains(i))
                {
                    Return(sim, i, o);
                    return;
                }
            }

            owed[side]++;
            o.PenaltyOwed = true;
        }

        private static void Return(CarromSimulation sim, int index, StrokeOutcome o)
        {
            CenterPlacement.ReturnToBoard(sim, index);
            o?.Returned.Add(index);
        }

        private static DiscKind Other(DiscKind color) => color == DiscKind.White ? DiscKind.Black : DiscKind.White;
    }
}
