using System.Linq;
using NUnit.Framework;

namespace Karambol.Core.Tests
{
    public class HintTests
    {
        private BoardSpec board;
        private CarromSimulation sim;
        private CarromGame game;

        [SetUp]
        public void SetUp()
        {
            board = new BoardSpec();
            sim = new CarromSimulation(board, new PhysicsConfig(), StandardLayout.Create(board));
            game = new CarromGame();
        }

        private int FirstOnBoard(DiscKind kind) => Enumerable.Range(0, sim.DiscCount).First(i => sim[i].Kind == kind && sim[i].IsOnBoard);

        [Test]
        public void SitterNearAPocket_HintPotsItAndTracesThePaths()
        {
            int white = FirstOnBoard(DiscKind.White);
            Disc d = sim[white];
            d.Position = new Vec2(0.28, 0.28);
            sim.SetDisc(white, d);

            ShotHint hint = new ShotHintPlanner(sim, game, seed: 7).PlanNow();

            Assert.That(hint.Pots, Is.True, $"hint {hint.Shot} pots nothing");
            Assert.That(hint.Target, Is.GreaterThanOrEqualTo(0));
            Assert.That(hint.StrikerPath.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(Vec2.Distance(hint.StrikerPath[0], board.StrikerPosition(hint.Shot.Seat, hint.Shot.Offset)), Is.LessThan(1e-9));
            Assert.That(hint.TargetPath.Count, Is.GreaterThanOrEqualTo(2));
            if (hint.TargetPocket >= 0)
            {
                Assert.That(Vec2.Distance(hint.TargetPath[hint.TargetPath.Count - 1], board.PocketCenter(hint.TargetPocket)), Is.LessThan(1e-9));
            }

            // Every coin that drops for the player has a path from where it was into a pocket.
            Assert.That(hint.PottedPaths.Count, Is.GreaterThanOrEqualTo(1));
            foreach (var path in hint.PottedPaths)
            {
                Assert.That(path.Count, Is.GreaterThanOrEqualTo(2));
                Vec2 last = path[path.Count - 1];
                Assert.That(Enumerable.Range(0, BoardSpec.PocketCount).Any(p => Vec2.Distance(last, board.PocketCenter(p)) < 1e-9), Is.True);
            }

            // The shot shown is the one that works: played as shown, it pots.
            sim.BeginShot(hint.Shot);
            Assert.That(sim.RunUntilSettled(), Is.True);
            StrokeOutcome o = game.ResolveStroke(sim, sim.Events);
            Assert.That(o.Foul, Is.EqualTo(FoulKind.None));
            Assert.That(o.OwnPocketed + (o.QueenPocketed ? 1 : 0), Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void Hint_DoesNotTouchTheRealBoardOrMatch()
        {
            Vec2 queenBefore = sim[FirstOnBoard(DiscKind.Queen)].Position;

            ShotHint hint = new ShotHintPlanner(sim, game, seed: 1).PlanNow();

            Assert.That(hint, Is.Not.Null);
            Assert.That(sim[FirstOnBoard(DiscKind.Queen)].Position, Is.EqualTo(queenBefore));
            Assert.That(sim.StrikerIndex, Is.EqualTo(-1));
            Assert.That(game.CurrentPlayer, Is.EqualTo(0));
            Assert.That(game.LastOutcome, Is.Null);
        }

        [Test]
        public void Allowance_IsThreePerPlayerPerMatch()
        {
            var hints = new HintAllowance();
            hints.Reset(2);

            for (int i = 0; i < HintAllowance.PerMatch; i++)
            {
                Assert.That(hints.TryUse(0), Is.True);
            }

            Assert.That(HintAllowance.PerMatch, Is.EqualTo(3));
            Assert.That(hints.TryUse(0), Is.False);
            Assert.That(hints.Left(0), Is.EqualTo(0));
            Assert.That(hints.Left(1), Is.EqualTo(3), "each player has their own");
            Assert.That(hints.TryUse(5), Is.False);

            hints.Reset(2);
            Assert.That(hints.Left(0), Is.EqualTo(3), "a new match gives them back");
        }
    }
}
