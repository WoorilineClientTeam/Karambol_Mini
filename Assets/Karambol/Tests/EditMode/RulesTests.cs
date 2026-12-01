using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    /// <summary>
    /// Rules are tested by setting pocketed discs directly in a simulation and handing the game the matching
    /// pocket events, as if the stroke had happened.
    /// </summary>
    public class RulesTests
    {
        private BoardSpec board;
        private CarromSimulation sim;
        private CarromGame game;
        private List<ShotEvent> stroke;

        [SetUp]
        public void SetUp()
        {
            board = new BoardSpec();
            sim = new CarromSimulation(board, new PhysicsConfig(), StandardLayout.Create(board));
            sim.PlaceStriker(0, 0);
            game = new CarromGame();
            stroke = new List<ShotEvent>();
        }

        // ---- helpers ----

        private int[] Coins(DiscKind kind) => Enumerable.Range(0, sim.DiscCount).Where(i => sim[i].Kind == kind).ToArray();

        private int Queen => Coins(DiscKind.Queen)[0];

        private int OnBoard(DiscKind kind) => Coins(kind).Count(i => sim[i].IsOnBoard);

        /// <summary>Pocket a disc as part of the stroke being built.</summary>
        private void Pocket(int index)
        {
            SetPocketed(index);
            stroke.Add(new ShotEvent(stroke.Count * 0.1, ShotEventType.Pocketed, index, 0, sim[index].Position, 1));
        }

        /// <summary>Pocket a disc before the stroke being tested (no event).</summary>
        private void SetPocketed(int index)
        {
            Disc d = sim[index];
            d.State = DiscState.Pocketed;
            d.PocketIndex = 0;
            sim.SetDisc(index, d);
        }

        private void PocketStriker() => Pocket(sim.StrikerIndex);

        private StrokeOutcome Resolve()
        {
            StrokeOutcome o = game.ResolveStroke(sim, stroke);
            stroke = new List<ShotEvent>();
            sim.PlaceStriker(game.CurrentSeat, 0);
            return o;
        }

        private void AssertNoOverlaps()
        {
            for (int i = 0; i < sim.DiscCount; i++)
            {
                if (!sim[i].IsOnBoard || i == sim.StrikerIndex) continue;
                for (int j = i + 1; j < sim.DiscCount; j++)
                {
                    if (!sim[j].IsOnBoard || j == sim.StrikerIndex) continue;
                    double gap = Vec2.Distance(sim[i].Position, sim[j].Position) - sim[i].Radius - sim[j].Radius;
                    Assert.That(gap, Is.GreaterThan(-1e-9), $"discs {i} and {j} overlap");
                }
            }
        }

        // ---- turns ----

        [Test]
        public void BreakingPlayerPlaysWhite()
        {
            Assert.That(game.CurrentPlayer, Is.EqualTo(0));
            Assert.That(game.ColorOf(0), Is.EqualTo(DiscKind.White));
            Assert.That(game.ColorOf(1), Is.EqualTo(DiscKind.Black));
        }

        [Test]
        public void PocketingOwnCoin_PlaysAgain()
        {
            Pocket(Coins(DiscKind.White)[0]);

            StrokeOutcome o = Resolve();

            Assert.That(o.TurnContinues, Is.True);
            Assert.That(o.Foul, Is.EqualTo(FoulKind.None));
            Assert.That(game.CurrentPlayer, Is.EqualTo(0));
        }

        [Test]
        public void PocketingNothing_PassesTheTurn()
        {
            StrokeOutcome o = Resolve();

            Assert.That(o.TurnContinues, Is.False);
            Assert.That(game.CurrentPlayer, Is.EqualTo(1));
            Assert.That(game.CurrentSeat, Is.EqualTo(2));
        }

        [Test]
        public void PocketingOnlyOpponentsCoin_PassesTheTurnAndTheCoinStaysOut()
        {
            int black = Coins(DiscKind.Black)[0];
            Pocket(black);

            StrokeOutcome o = Resolve();

            Assert.That(o.TurnContinues, Is.False);
            Assert.That(sim[black].IsOnBoard, Is.False);
            Assert.That(game.CurrentPlayer, Is.EqualTo(1));
        }

        [Test]
        public void PocketingOwnAndOpponentsCoin_PlaysAgain()
        {
            Pocket(Coins(DiscKind.White)[0]);
            Pocket(Coins(DiscKind.Black)[0]);

            Assert.That(Resolve().TurnContinues, Is.True);
        }

        // ---- striker foul ----

        [Test]
        public void StrikerPocketed_WithNothingToGiveBack_OwesAPenalty()
        {
            PocketStriker();

            StrokeOutcome o = Resolve();

            Assert.That(o.Foul, Is.EqualTo(FoulKind.StrikerPocketed));
            Assert.That(o.PenaltyOwed, Is.True);
            Assert.That(game.Owed(0), Is.EqualTo(1));
            Assert.That(game.CurrentPlayer, Is.EqualTo(1));
        }

        [Test]
        public void StrikerPocketed_ReturnsThisStrokesCoinsPlusAPenaltyCoin()
        {
            int[] whites = Coins(DiscKind.White);
            SetPocketed(whites[0]);
            Pocket(whites[1]);
            PocketStriker();

            StrokeOutcome o = Resolve();

            Assert.That(o.Foul, Is.EqualTo(FoulKind.StrikerPocketed));
            Assert.That(o.Returned, Is.EquivalentTo(new[] { whites[1], whites[0] }));
            Assert.That(OnBoard(DiscKind.White), Is.EqualTo(9));
            Assert.That(game.Owed(0), Is.Zero);
            Assert.That(game.CurrentPlayer, Is.EqualTo(1));
            AssertNoOverlaps();
        }

        [Test]
        public void OwedPenalty_IsPaidWithTheNextOwnCoin()
        {
            PocketStriker();
            Resolve();                       // player 0 owes one
            Resolve();                       // player 1 misses
            int white = Coins(DiscKind.White)[0];
            Pocket(white);

            StrokeOutcome o = Resolve();

            Assert.That(o.DuesPaid, Is.EqualTo(1));
            Assert.That(sim[white].IsOnBoard, Is.True, "the coin goes back to pay the penalty");
            Assert.That(game.Owed(0), Is.Zero);
            Assert.That(o.TurnContinues, Is.True, "pocketing an own coin still earns another stroke");
        }

        // ---- queen ----

        [Test]
        public void QueenBeforeFirstOwnCoin_GoesBack()
        {
            Pocket(Queen);

            StrokeOutcome o = Resolve();

            Assert.That(o.QueenReturned, Is.True);
            Assert.That(sim[Queen].IsOnBoard, Is.True);
            Assert.That(sim[Queen].Position, Is.EqualTo(Vec2.Zero), "the centre spot is free again, so it goes there");
            Assert.That(game.Queen, Is.EqualTo(QueenStatus.OnBoard));
            Assert.That(o.TurnContinues, Is.False);
        }

        [Test]
        public void QueenWithOwnCoinInTheSameStroke_IsCovered()
        {
            Pocket(Queen);
            Pocket(Coins(DiscKind.White)[0]);

            StrokeOutcome o = Resolve();

            Assert.That(o.QueenCovered, Is.True);
            Assert.That(game.Queen, Is.EqualTo(QueenStatus.Covered));
            Assert.That(game.QueenPlayer, Is.EqualTo(0));
            Assert.That(o.TurnContinues, Is.True);
        }

        [Test]
        public void QueenThenOwnCoinNextStroke_IsCovered()
        {
            int[] whites = Coins(DiscKind.White);
            SetPocketed(whites[0]);
            Pocket(Queen);

            StrokeOutcome first = Resolve();
            Assert.That(first.QueenAwaitingCover, Is.True);
            Assert.That(first.TurnContinues, Is.True, "the player gets a stroke to cover");

            Pocket(whites[1]);
            StrokeOutcome second = Resolve();

            Assert.That(second.QueenCovered, Is.True);
            Assert.That(game.Queen, Is.EqualTo(QueenStatus.Covered));
        }

        [Test]
        public void QueenNotCovered_GoesBackAndTurnPasses()
        {
            SetPocketed(Coins(DiscKind.White)[0]);
            Pocket(Queen);
            Resolve();

            Pocket(Coins(DiscKind.Black)[0]);
            StrokeOutcome o = Resolve();

            Assert.That(o.QueenReturned, Is.True);
            Assert.That(sim[Queen].IsOnBoard, Is.True);
            Assert.That(game.Queen, Is.EqualTo(QueenStatus.OnBoard));
            Assert.That(game.CurrentPlayer, Is.EqualTo(1));
        }

        [Test]
        public void TheFirstStrokeOfEachBoardIsTheBreak()
        {
            Assert.That(game.IsBreak, Is.True);

            game.PassTurn(sim);
            Assert.That(game.IsBreak, Is.True, "a timeout is not a stroke: the next player breaks");
            Assert.That(game.CurrentPlayer, Is.EqualTo(1));

            Resolve();
            Assert.That(game.IsBreak, Is.False);
            Assert.That(game.CloneMatch().IsBreak, Is.False);

            var restored = new CarromGame();
            restored.Restore(game.Capture());
            Assert.That(restored.IsBreak, Is.False, "replicas learn it from the host's state");

            game.StartNextBoard();
            Assert.That(game.IsBreak, Is.True);
        }

        [Test]
        public void PointsGame_TheFirstStrokeIsTheBreak()
        {
            var points = new FreestyleGame(4);
            Assert.That(points.IsBreak, Is.True);

            points.PassTurn(sim);
            Assert.That(points.IsBreak, Is.True);

            points.ResolveStroke(sim, new List<ShotEvent>());
            Assert.That(points.IsBreak, Is.False);

            var restored = new FreestyleGame(4);
            restored.Restore(points.Capture());
            Assert.That(restored.IsBreak, Is.False);
        }

        [Test]
        public void PointsRound_TheBreakMovesOnAndPointsAddUp()
        {
            var points = new FreestyleGame(2, null, firstBreaker: 1, round: true);
            Assert.That(points.Boards, Is.EqualTo(2));
            Assert.That(points.CurrentPlayer, Is.EqualTo(1), "the drawn player breaks first");

            // Board 1: player 2 clears the board in one stroke (queen covered): 9 x 20 + 9 x 10 + 50.
            foreach (int i in Enumerable.Range(0, sim.DiscCount).Where(i => i != sim.StrikerIndex)) Pocket(i);
            StrokeOutcome o = points.ResolveStroke(sim, stroke);
            stroke = new List<ShotEvent>();

            Assert.That(o.BoardOver, Is.True);
            Assert.That(o.MatchOver, Is.False, "one board each");
            Assert.That(o.BoardWinner, Is.EqualTo(1), "leads so far");
            Assert.That(points.Score(1), Is.EqualTo(320));

            var restored = new FreestyleGame(2, null, 0, true);
            restored.Restore(points.Capture());
            Assert.That((restored.BreakingPlayer, restored.BoardOver, restored.MatchOver), Is.EqualTo((1, true, false)));

            points.StartNextBoard();
            Assert.That(points.BoardNumber, Is.EqualTo(2));
            Assert.That(points.CurrentPlayer, Is.EqualTo(0), "the break moves on");
            Assert.That(points.IsBreak, Is.True);
            Assert.That(points.Queen, Is.EqualTo(QueenStatus.OnBoard));
            Assert.That(points.Score(1), Is.EqualTo(320), "points carry over");

            // Board 2: player 1 takes all but one black (310) and misses; player 2 pockets the last black (+10).
            sim = new CarromSimulation(board, new PhysicsConfig(), StandardLayout.ForBreaker(board, points.CurrentSeat));
            int lastBlack = Coins(DiscKind.Black)[8];
            foreach (int i in Enumerable.Range(0, sim.DiscCount).Where(i => i != sim.StrikerIndex && i != lastBlack)) Pocket(i);
            points.ResolveStroke(sim, stroke);
            stroke = new List<ShotEvent>();
            points.ResolveStroke(sim, stroke);
            Assert.That(points.CurrentPlayer, Is.EqualTo(1));
            Pocket(lastBlack);
            o = points.ResolveStroke(sim, stroke);

            Assert.That(o.MatchOver, Is.True);
            Assert.That((points.Score(0), points.Score(1)), Is.EqualTo((310, 330)));
            Assert.That(points.MatchWinner, Is.EqualTo(1));
            Assert.Throws<System.InvalidOperationException>(() => points.StartNextBoard());
        }

        [Test]
        public void PointsSingleBoard_EndsTheGameAfterOneBoard()
        {
            var points = new FreestyleGame(4, null, firstBreaker: 3);
            Assert.That(points.CurrentPlayer, Is.EqualTo(3));
            foreach (int i in Enumerable.Range(0, sim.DiscCount).Where(i => i != sim.StrikerIndex)) Pocket(i);

            StrokeOutcome o = points.ResolveStroke(sim, stroke);

            Assert.That(o.MatchOver, Is.True);
            Assert.That(points.MatchWinner, Is.EqualTo(3));
        }

        [Test]
        public void TimeRunningOutWhileAwaitingCover_ReturnsTheQueen()
        {
            SetPocketed(Coins(DiscKind.White)[0]);
            Pocket(Queen);
            Resolve();

            game.PassTurn(sim);

            Assert.That(sim[Queen].IsOnBoard, Is.True);
            Assert.That(game.Queen, Is.EqualTo(QueenStatus.OnBoard));
            Assert.That(game.CurrentPlayer, Is.EqualTo(1));
        }

        [Test]
        public void StrikerFoulWhileAwaitingCover_ReturnsTheQueen()
        {
            SetPocketed(Coins(DiscKind.White)[0]);
            Pocket(Queen);
            Resolve();

            PocketStriker();
            StrokeOutcome o = Resolve();

            Assert.That(o.QueenReturned, Is.True);
            Assert.That(sim[Queen].IsOnBoard, Is.True);
        }

        // ---- last coin ----

        [Test]
        public void LastCoinBeforeQueen_IsAFoul()
        {
            int[] whites = Coins(DiscKind.White);
            for (int k = 0; k < 8; k++) SetPocketed(whites[k]);
            Pocket(whites[8]);

            StrokeOutcome o = Resolve();

            Assert.That(o.Foul, Is.EqualTo(FoulKind.LastCoinBeforeQueen));
            Assert.That(OnBoard(DiscKind.White), Is.EqualTo(2), "the last coin and a penalty coin come back");
            Assert.That(o.BoardOver, Is.False);
            Assert.That(game.CurrentPlayer, Is.EqualTo(1));
        }

        [Test]
        public void LastCoinBeforeQueen_EndsTheBoardWhenThatRuleIsOff()
        {
            game = new CarromGame(new RulesConfig { LastCoinBeforeQueenIsFoul = false });
            int[] whites = Coins(DiscKind.White);
            for (int k = 0; k < 8; k++) SetPocketed(whites[k]);
            Pocket(whites[8]);

            StrokeOutcome o = Resolve();

            Assert.That(o.BoardOver, Is.True);
            Assert.That(o.BoardWinner, Is.EqualTo(0));
            Assert.That(o.QueenBonus, Is.False);
        }

        // ---- scoring ----

        [Test]
        public void ClearingOwnCoinsAfterCoveringQueen_WinsTheBoardWithQueenBonus()
        {
            int[] whites = Coins(DiscKind.White);
            int[] blacks = Coins(DiscKind.Black);
            Pocket(Queen);
            Pocket(whites[0]);
            Resolve();                                   // queen covered by player 0
            for (int k = 1; k < 8; k++) SetPocketed(whites[k]);
            for (int k = 0; k < 5; k++) SetPocketed(blacks[k]);
            Pocket(whites[8]);

            StrokeOutcome o = Resolve();

            Assert.That(o.BoardOver, Is.True);
            Assert.That(o.BoardWinner, Is.EqualTo(0));
            Assert.That(o.QueenBonus, Is.True);
            Assert.That(o.BoardPoints, Is.EqualTo(4 + 3), "4 black coins left plus the queen");
            Assert.That(game.Score(0), Is.EqualTo(7));
            Assert.That(game.BoardOver, Is.True);
        }

        [Test]
        public void QueenBonus_StopsCountingFrom22Points()
        {
            game.SetScore(0, 22);
            int[] whites = Coins(DiscKind.White);
            Pocket(Queen);
            Pocket(whites[0]);
            Resolve();
            for (int k = 1; k < 8; k++) SetPocketed(whites[k]);
            Pocket(whites[8]);

            StrokeOutcome o = Resolve();

            Assert.That(o.QueenBonus, Is.False);
            Assert.That(o.BoardPoints, Is.EqualTo(9));
        }

        [Test]
        public void PocketingTheOpponentsLastCoin_LosesTheBoard()
        {
            int[] blacks = Coins(DiscKind.Black);
            for (int k = 0; k < 8; k++) SetPocketed(blacks[k]);
            Pocket(blacks[8]);

            StrokeOutcome o = Resolve();

            Assert.That(o.BoardOver, Is.True);
            Assert.That(o.BoardWinner, Is.EqualTo(1));
            Assert.That(o.BoardPoints, Is.EqualTo(9), "all 9 white coins still on the board");
        }

        [Test]
        public void ReachingTheTarget_EndsTheMatch()
        {
            game.SetScore(0, 20);
            int[] whites = Coins(DiscKind.White);
            Pocket(Queen);
            Pocket(whites[0]);
            Resolve();
            for (int k = 1; k < 8; k++) SetPocketed(whites[k]);
            Pocket(whites[8]);

            StrokeOutcome o = Resolve();

            Assert.That(o.MatchOver, Is.True);
            Assert.That(game.MatchWinner, Is.EqualTo(0));
            Assert.That(game.Score(0), Is.EqualTo(20 + 9 + 3));
        }

        // ---- match length ----

        [Test]
        public void MatchLengths_SetTheTargetAndBoardLimit()
        {
            RulesConfig full = new RulesConfig().WithLength(MatchLength.Full);
            RulesConfig medium = new RulesConfig().WithLength(MatchLength.Medium);
            RulesConfig quick = new RulesConfig().WithLength(MatchLength.Quick);

            Assert.That((full.TargetScore, full.MaxBoards, full.QueenPointsBelowScore), Is.EqualTo((25, 8, 22)));
            Assert.That((medium.TargetScore, medium.MaxBoards, medium.QueenPointsBelowScore), Is.EqualTo((9, 3, 6)));
            Assert.That(quick.MaxBoards, Is.EqualTo(1));
        }

        [Test]
        public void MediumMatch_EndsAtNinePoints()
        {
            game = new CarromGame(new RulesConfig().WithLength(MatchLength.Medium));
            int[] blacks = Coins(DiscKind.Black);
            for (int k = 0; k < 8; k++) SetPocketed(blacks[k]);
            Pocket(blacks[8]);

            StrokeOutcome o = Resolve();

            Assert.That(o.BoardPoints, Is.EqualTo(9));
            Assert.That(o.MatchOver, Is.True, "a full match would play on from 9 points");
            Assert.That(game.MatchWinner, Is.EqualTo(1));
        }

        [Test]
        public void MediumMatch_EndsAfterTheThirdBoard()
        {
            game = new CarromGame(new RulesConfig().WithLength(MatchLength.Medium));
            game.SetScore(0, 2);
            game.StartNextBoard();
            game.StartNextBoard();
            Assert.That(game.BoardNumber, Is.EqualTo(3));
            Assert.That(game.CurrentPlayer, Is.EqualTo(0));

            int[] whites = Coins(DiscKind.White);
            int[] blacks = Coins(DiscKind.Black);
            Pocket(Queen);
            Pocket(whites[0]);
            Resolve();
            for (int k = 1; k < 8; k++) SetPocketed(whites[k]);
            for (int k = 0; k < 8; k++) SetPocketed(blacks[k]);
            Pocket(whites[8]);

            StrokeOutcome o = Resolve();

            Assert.That(o.BoardPoints, Is.EqualTo(1 + 3), "1 black left plus the queen (below 6 points)");
            Assert.That(game.Score(0), Is.EqualTo(6));
            Assert.That(o.MatchOver, Is.True);
            Assert.That(game.MatchWinner, Is.EqualTo(0));
        }

        [Test]
        public void MediumMatch_QueenBonusStopsCountingFrom6Points()
        {
            game = new CarromGame(new RulesConfig().WithLength(MatchLength.Medium));
            game.SetScore(0, 6);
            int[] whites = Coins(DiscKind.White);
            int[] blacks = Coins(DiscKind.Black);
            Pocket(Queen);
            Pocket(whites[0]);
            Resolve();
            for (int k = 1; k < 8; k++) SetPocketed(whites[k]);
            for (int k = 0; k < 7; k++) SetPocketed(blacks[k]);
            Pocket(whites[8]);

            StrokeOutcome o = Resolve();

            Assert.That(o.QueenBonus, Is.False);
            Assert.That(o.BoardPoints, Is.EqualTo(2));
            Assert.That(o.MatchOver, Is.False, "8 points: not there yet");
        }

        [Test]
        public void NextBoard_TheOtherPlayerBreaksWithWhite()
        {
            int[] blacks = Coins(DiscKind.Black);
            for (int k = 0; k < 8; k++) SetPocketed(blacks[k]);
            Pocket(blacks[8]);
            Resolve();

            game.StartNextBoard();

            Assert.That(game.BoardNumber, Is.EqualTo(2));
            Assert.That(game.CurrentPlayer, Is.EqualTo(1));
            Assert.That(game.ColorOf(1), Is.EqualTo(DiscKind.White));
            Assert.That(game.Queen, Is.EqualTo(QueenStatus.OnBoard));
            Assert.That(game.Score(1), Is.EqualTo(9), "scores carry over");
        }

        // ---- centre placement ----

        [Test]
        public void ReturnedCoin_GoesToTheCentreWhenFree()
        {
            var empty = new CarromSimulation(board, new PhysicsConfig(), new[] { Disc.Create(DiscKind.White, new Vec2(0.2, 0.2), board) });
            Disc d = empty[0];
            d.State = DiscState.Pocketed;
            empty.SetDisc(0, d);

            Vec2 spot = CenterPlacement.ReturnToBoard(empty, 0);

            Assert.That(spot, Is.EqualTo(Vec2.Zero));
            Assert.That(empty[0].IsOnBoard, Is.True);
        }

        [Test]
        public void ReturnedCoins_FindFreeSpotsNearTheCentre()
        {
            int[] whites = Coins(DiscKind.White);
            for (int k = 0; k < 4; k++) SetPocketed(whites[k]);

            foreach (int i in whites.Take(4))
            {
                Vec2 spot = CenterPlacement.ReturnToBoard(sim, i);
                Assert.That(spot.Length, Is.LessThan(board.OuterCircleRadius + 2 * board.CoinRadius), "should stay close to the centre");
            }

            AssertNoOverlaps();
        }
    }
}
