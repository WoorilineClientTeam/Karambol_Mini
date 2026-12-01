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

        /// <summary>
        /// A copy set to a match length. Full keeps this config's target and board limit (ICF: 25 points or 8
        /// boards). Medium plays to 9 points or 3 boards, and like ICF's 22 of 25 the queen bonus stops counting
        /// 3 points short of the target. Quick is a single board.
        /// </summary>
        public RulesConfig WithLength(MatchLength length)
        {
            RulesConfig r = Clone();
            switch (length)
            {
                case MatchLength.Quick:
                    r.MaxBoards = 1;
                    break;
                case MatchLength.Medium:
                    r.TargetScore = 9;
                    r.MaxBoards = 3;
                    r.QueenPointsBelowScore = 6;
                    break;
            }

            return r;
        }
    }

    /// <summary>How long a classic (ICF) match runs: singles and doubles.</summary>
    public enum MatchLength
    {
        /// <summary>One board.</summary>
        Quick = 0,

        /// <summary>First to 9 points, or 3 boards.</summary>
        Medium = 1,

        /// <summary>ICF: first to 25 points, or 8 boards.</summary>
        Full = 2,
    }
}
