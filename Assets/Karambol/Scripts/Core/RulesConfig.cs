using System;

namespace Karambol.Core
{
    /// <summary>Match rules. Defaults follow the ICF laws for singles, simplified where noted.</summary>
    [Serializable]
    public sealed class RulesConfig
    {
        /// <summary>First player to reach this many points wins the match. ICF: 25.</summary>
        public int TargetScore = 25;

        /// <summary>The match also ends after this many boards (higher score wins; a tie plays on). ICF: 8.</summary>
        public int MaxBoards = 8;

        /// <summary>Bonus for winning a board after covering the queen. ICF: 3.</summary>
        public int QueenPoints = 3;

        /// <summary>The queen bonus only counts while the board winner's match score is below this. ICF: 22.</summary>
        public int QueenPointsBelowScore = 22;

        /// <summary>
        /// Pocketing your own last coin while the queen is still uncovered is a foul: that coin and a penalty
        /// coin go back to the centre. Turn off for a casual game where it simply ends the board.
        /// </summary>
        public bool LastCoinBeforeQueenIsFoul = true;

        public RulesConfig Clone() => (RulesConfig)MemberwiseClone();
    }
}
