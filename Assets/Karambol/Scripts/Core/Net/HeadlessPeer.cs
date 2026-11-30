namespace Karambol.Core.Net
{
    /// <summary>
    /// A remote player with no screen: keeps a replica and, on its turn, picks a shot with the AI and sends it
    /// to the host. Stands in for real opponents when testing online play without a server, and in tests.
    /// </summary>
    public sealed class HeadlessPeer
    {
        private readonly AiDifficulty level;
        private readonly int seed;
        private AiPlanner planner;
        private int plannerTurn = -1;

        public HeadlessPeer(INetEndpoint net, BoardSpec board, PhysicsConfig physics, AiDifficulty level, int seed)
        {
            this.level = level;
            this.seed = seed;
            Replica = new MatchReplica(net, board, physics) { AutoPlayShots = true };
        }

        public MatchReplica Replica { get; }

        /// <summary>Thinks for up to <paramref name="budgetMs"/> when it is this peer's turn.</summary>
        public void Tick(double budgetMs)
        {
            if (!Replica.IsMyTurn)
            {
                return;
            }

            if (planner == null || plannerTurn != Replica.Turn)
            {
                planner = new AiPlanner(Replica.Simulation, Replica.Match, AiSettings.For(level), seed * 31 + Replica.Turn);
                plannerTurn = Replica.Turn;
            }

            if (planner.Step(budgetMs))
            {
                Replica.RequestShot(planner.Result);
                planner = null;
            }
        }
    }
}
