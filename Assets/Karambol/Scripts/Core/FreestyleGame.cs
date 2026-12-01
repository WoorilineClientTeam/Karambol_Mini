using System;
using System.Collections.Generic;

namespace Karambol.Core
{
    /// <summary>Coin values for the points modes.</summary>
    [Serializable]
    public sealed class PointsConfig
    {
        public int White = 20;
        public int Black = 10;
        public int Queen = 50;

        /// <summary>Points lost for pocketing the striker (score never drops below zero).</summary>
        public int StrikerPenalty = 10;

        /// <summary>Solo: strokes added for pocketing the striker.</summary>
        public int SoloFoulStrokes = 2;

        public int ValueOf(DiscKind kind) => kind == DiscKind.White ? White : kind == DiscKind.Black ? Black : kind == DiscKind.Queen ? Queen : 0;
    }

    /// <summary>
    /// Points rules for free-for-all (2-4 players, each for themselves) and the solo challenge (1 player).
    /// <list type="bullet">
    /// <item>Any coin counts for whoever pockets it: white 20, black 10, the queen 50 once covered.</item>
    /// <item>Pocketing a coin earns another stroke.</item>
    /// <item>The queen must be covered by pocketing any coin in the same or the next stroke, or it goes back.
    /// If it is the last disc on the board it counts without a cover.</item>
    /// <item>Pocketing the striker is a foul: that stroke's discs go back to the centre and the player loses
    /// 10 points (solo: 2 extra strokes).</item>
    /// <item>A board ends when it is clear. Highest score wins (solo: fewer strokes is better).</item>
    /// <item>Solo: each stroke may be played from any side's base line.</item>
    /// </list>
    /// The game is one board, or a round of one board per player: the break moves on to the next player each
    /// board and points add up, so everybody plays every place in the turn order once. Who breaks first is up
    /// to the caller (drawn at random in the game), since a single board favours the early places.
    /// </summary>
    public sealed class FreestyleGame : IMatch
    {
        private readonly int[] scores;

        /// <param name="firstBreaker">Who breaks the first board.</param>
        /// <param name="round">One board per player instead of a single board (not solo).</param>
        public FreestyleGame(int playerCount, PointsConfig points = null, int firstBreaker = 0, bool round = false)
        {
            if (playerCount < 1 || playerCount > 4)
            {
                throw new ArgumentOutOfRangeException(nameof(playerCount));
            }

            if (firstBreaker < 0 || firstBreaker >= playerCount)
            {
                throw new ArgumentOutOfRangeException(nameof(firstBreaker));
            }

            PlayerCount = playerCount;
            Points = points ?? new PointsConfig();
            scores = new int[playerCount];
            Boards = round && playerCount > 1 ? playerCount : 1;
            BoardNumber = 1;
            BreakingPlayer = firstBreaker;
            CurrentPlayer = firstBreaker;
        }

        private FreestyleGame(FreestyleGame other)
        {
            PlayerCount = other.PlayerCount;
            Points = other.Points;
            scores = (int[])other.scores.Clone();
            CurrentPlayer = other.CurrentPlayer;
            BreakingPlayer = other.BreakingPlayer;
            Boards = other.Boards;
            BoardNumber = other.BoardNumber;
            Queen = other.Queen;
            QueenPlayer = other.QueenPlayer;
            BoardOver = other.BoardOver;
            MatchOver = other.MatchOver;
            MatchWinner = other.MatchWinner;
            Strokes = other.Strokes;
            LastOutcome = other.LastOutcome;
        }

        public PointsConfig Points { get; }
        public GameMode Mode => PlayerCount == 1 ? GameMode.Solo : GameMode.FreeForAll;
        public int PlayerCount { get; }
        public int SideCount => PlayerCount;
        public int CurrentPlayer { get; private set; }

        /// <summary>Who broke (or breaks) the board being played.</summary>
        public int BreakingPlayer { get; private set; }

        /// <summary>Boards in the game: 1, or one per player for a round.</summary>
        public int Boards { get; }

        public int CurrentSeat => SeatOf(CurrentPlayer);

        /// <summary>Solo: any side, so no coin is ever stuck behind the player's base line.</summary>
        public bool AnySeat => PlayerCount == 1;
        public int BoardNumber { get; private set; }
        public QueenStatus Queen { get; private set; }
        public int QueenPlayer { get; private set; } = -1;
        public bool BoardOver { get; private set; }
        public bool MatchOver { get; private set; }
        public int MatchWinner { get; private set; } = -1;
        public StrokeOutcome LastOutcome { get; private set; }

        /// <summary>Strokes taken on this board so far (solo: penalties and timeouts included).</summary>
        public int Strokes { get; private set; }

        public bool IsBreak => Strokes == 0;

        public int SideOf(int player) => player;

        public int SeatOf(int player) => PlayerCount == 1 ? 0 : MatchUtil.SeatFor(player, PlayerCount);

        public int Score(int side) => scores[side];

        public int Owed(int side) => 0;

        public DiscKind ColorOf(int player) => DiscKind.Striker;

        public bool IsTarget(int player, DiscKind kind) => kind != DiscKind.Striker;

        public IMatch CloneMatch() => new FreestyleGame(this);

        /// <summary>A round goes on: the next player breaks a fresh board and the scores carry over. Lay the board out again alongside.</summary>
        public void StartNextBoard()
        {
            if (MatchOver)
            {
                throw new InvalidOperationException("The game is over.");
            }

            BreakingPlayer = (BreakingPlayer + 1) % PlayerCount;
            BoardNumber++;
            CurrentPlayer = BreakingPlayer;
            Queen = QueenStatus.OnBoard;
            QueenPlayer = -1;
            BoardOver = false;
            Strokes = 0;
            LastOutcome = null;
        }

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

            if (PlayerCount == 1)
            {
                Strokes++;
            }

            CurrentPlayer = (CurrentPlayer + 1) % PlayerCount;
        }

        public StrokeOutcome ResolveStroke(CarromSimulation sim, IReadOnlyList<ShotEvent> events)
        {
            if (BoardOver)
            {
                throw new InvalidOperationException("The game is over.");
            }

            int player = CurrentPlayer;
            var o = new StrokeOutcome { Player = player, Side = player };
            var coinsThis = new List<int>();
            int queenIndex = -1;
            foreach (ShotEvent e in events)
            {
                if (e.Type != ShotEventType.Pocketed) continue;
                DiscKind kind = sim[e.Disc].Kind;
                if (kind == DiscKind.White || kind == DiscKind.Black) coinsThis.Add(e.Disc);
                else if (kind == DiscKind.Queen) queenIndex = e.Disc;
                else if (kind == DiscKind.Striker) o.StrikerPocketed = true;
            }

            o.OwnPocketed = coinsThis.Count;
            o.QueenPocketed = queenIndex >= 0;
            bool queenWasAwaiting = Queen == QueenStatus.AwaitingCover && QueenPlayer == player;
            Strokes++;

            if (o.StrikerPocketed)
            {
                o.Foul = FoulKind.StrikerPocketed;
                foreach (int i in coinsThis) Return(sim, i, o);
                if (o.QueenPocketed || queenWasAwaiting) ReturnQueen(sim, o);
                int before = scores[player];
                scores[player] = Math.Max(0, scores[player] - Points.StrikerPenalty);
                o.PointsScored = scores[player] - before;
                if (PlayerCount == 1) Strokes += Points.SoloFoulStrokes;
                o.TurnContinues = PlayerCount == 1;
            }
            else
            {
                int earned = 0;
                foreach (int i in coinsThis) earned += Points.ValueOf(sim[i].Kind);

                if (queenWasAwaiting)
                {
                    if (coinsThis.Count > 0) { CoverQueen(player, o); earned += Points.Queen; }
                    else ReturnQueen(sim, o);
                }

                if (o.QueenPocketed)
                {
                    bool lastDisc = MatchUtil.CountOnBoard(sim, DiscKind.White) + MatchUtil.CountOnBoard(sim, DiscKind.Black) == 0;
                    if (coinsThis.Count > 0 || lastDisc)
                    {
                        CoverQueen(player, o);
                        earned += Points.Queen;
                    }
                    else
                    {
                        Queen = QueenStatus.AwaitingCover;
                        QueenPlayer = player;
                        o.QueenAwaitingCover = true;
                    }
                }

                scores[player] += earned;
                o.PointsScored = earned;
                o.TurnContinues = PlayerCount == 1 || coinsThis.Count > 0 || o.QueenAwaitingCover || o.QueenCovered;
            }

            o.Strokes = Strokes;
            FinishIfClear(sim, o);
            if (!o.BoardOver && !o.TurnContinues)
            {
                CurrentPlayer = (player + 1) % PlayerCount;
            }

            LastOutcome = o;
            return o;
        }

        public double EvaluateForAi(StrokeOutcome o, CarromSimulation after, int player)
        {
            if (o.MatchOver)
            {
                return o.MatchWinner == player ? 1000 : -500;
            }

            double score = o.PointsScored;
            if (o.QueenAwaitingCover) score += 15;
            if (o.Foul != FoulKind.None) score -= 15;
            if (o.TurnContinues) score += 8;

            // Coins left near pockets are good if this player shoots again, and a gift to the next player if not.
            double near = MatchUtil.NearPockets(after, k => k != DiscKind.Striker) * 6;
            score += PlayerCount == 1 || o.TurnContinues ? near : -0.8 * near;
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
            Strokes = Strokes,
            Scores = (int[])scores.Clone(),
            Owed = Array.Empty<int>(),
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
            Strokes = s.Strokes;
            Array.Copy(s.Scores, scores, scores.Length);
        }

        private void FinishIfClear(CarromSimulation sim, StrokeOutcome o)
        {
            int left = MatchUtil.CountOnBoard(sim, DiscKind.White) + MatchUtil.CountOnBoard(sim, DiscKind.Black) + MatchUtil.CountOnBoard(sim, DiscKind.Queen);
            if (left > 0 || Queen == QueenStatus.AwaitingCover)
            {
                return;
            }

            BoardOver = true;
            int best = -1;
            bool tie = false;
            for (int p = 0; p < PlayerCount; p++)
            {
                if (best < 0 || scores[p] > scores[best]) { best = p; tie = false; }
                else if (scores[p] == scores[best]) tie = true;
            }

            // Mid-round, the board "winner" is whoever leads so far; the game is decided after the last board.
            int leader = tie ? -1 : best;
            o.BoardOver = true;
            o.BoardWinner = leader;
            o.BoardPoints = leader >= 0 ? scores[leader] : 0;
            o.TurnContinues = false;
            if (BoardNumber >= Boards)
            {
                MatchOver = true;
                MatchWinner = leader;
                o.MatchOver = true;
                o.MatchWinner = leader;
            }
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
                    CenterPlacement.ReturnToBoard(sim, i);
                    o?.Returned.Add(i);
                }
            }

            Queen = QueenStatus.OnBoard;
            QueenPlayer = -1;
            if (o != null) o.QueenReturned = true;
        }

        private static void Return(CarromSimulation sim, int index, StrokeOutcome o)
        {
            CenterPlacement.ReturnToBoard(sim, index);
            o.Returned.Add(index);
        }
    }
}
