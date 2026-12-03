using System;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// What a player has done on this device, kept in PlayerPrefs: running totals for the records screen, the
    /// achievements unlocked, and the cosmetics they open. Only people playing here count (never the computer).
    /// </summary>
    public static class Records
    {
        private const string Prefix = "karambol.records.";

        /// <summary>Running totals shown on the records screen, in display order (string keys "stat.*").</summary>
        public enum Stat
        {
            Matches,
            MatchesWon,
            BoardsWon,
            CoinsPocketed,
            QueensCovered,
            BestStroke,
            Fouls,
            OnlineWins,
        }

        /// <summary>One achievement: its id (string keys "ach.{id}" and "ach.{id}.desc").</summary>
        public static readonly string[] Achievements =
        {
            "first_win",   // win a match
            "queen",       // cover the queen
            "triple",      // three or more coins in one stroke
            "break2",      // two or more coins on the break
            "sweep",       // win a board worth 9 points or more (the opponent pocketed nothing)
            "hard",        // win a match against a Hard computer
            "clean",       // win a match without a foul
            "solo_fast",   // clear the solo board in 15 strokes or fewer
            "queen10",     // cover the queen 10 times
            "regular",     // play 10 matches
            "online_win",  // win a match against people online
            "challenger",  // finish the day's challenge within its par
        };

        /// <summary>Raised when an achievement is unlocked (its id), for the toast.</summary>
        public static event Action<string> Unlocked;

        public static int Get(Stat stat) => PlayerPrefs.GetInt(Prefix + stat, 0);

        public static void Add(Stat stat, int amount = 1)
        {
            if (amount == 0) return;
            PlayerPrefs.SetInt(Prefix + stat, Get(stat) + amount);
            PlayerPrefs.Save();
        }

        /// <summary>Keeps the larger of the stored value and <paramref name="value"/>.</summary>
        public static void Max(Stat stat, int value)
        {
            if (value <= Get(stat)) return;
            PlayerPrefs.SetInt(Prefix + stat, value);
            PlayerPrefs.Save();
        }

        public static bool Has(string achievement) => PlayerPrefs.GetInt(Prefix + "ach." + achievement, 0) != 0;

        public static int UnlockedCount
        {
            get
            {
                int n = 0;
                foreach (string a in Achievements) if (Has(a)) n++;
                return n;
            }
        }

        /// <summary>Unlocks an achievement (once): saved, and announced through <see cref="Unlocked"/>.</summary>
        public static void Unlock(string achievement)
        {
            if (Has(achievement)) return;
            PlayerPrefs.SetInt(Prefix + "ach." + achievement, 1);
            PlayerPrefs.Save();
            Unlocked?.Invoke(achievement);
        }

        /// <summary>Best strokes for the day's challenge of <paramref name="day"/> (yyyymmdd), 0 if not finished.</summary>
        public static int ChallengeBest(int day) => PlayerPrefs.GetInt(Prefix + "challenge." + day, 0);

        public static void SetChallengeBest(int day, int strokes)
        {
            int best = ChallengeBest(day);
            if (best != 0 && best <= strokes) return;
            PlayerPrefs.SetInt(Prefix + "challenge." + day, strokes);
            PlayerPrefs.Save();
        }
    }

    /// <summary>
    /// Looks for the striker and the board, some free and some opened by an achievement. Names are string keys
    /// "skin.{id}" and "finish.{id}"; the choice is kept in <see cref="GameSettings"/>.
    /// </summary>
    public static class Cosmetics
    {
        public readonly struct Look
        {
            public readonly string Id;
            public readonly Color Tint;

            /// <summary>The achievement that opens it, or null when it is free.</summary>
            public readonly string UnlockedBy;

            public Look(string id, Color tint, string unlockedBy)
            {
                Id = id;
                Tint = tint;
                UnlockedBy = unlockedBy;
            }

            public bool Available => UnlockedBy == null || Records.Has(UnlockedBy);
        }

        /// <summary>Striker colours: multiplied into its face, so the rings and the dot still show.</summary>
        public static readonly Look[] Strikers =
        {
            new Look("classic", Color.white, null),
            new Look("ruby", new Color(1f, 0.55f, 0.55f), "first_win"),
            new Look("sapphire", new Color(0.58f, 0.72f, 1f), "queen"),
            new Look("jade", new Color(0.6f, 0.95f, 0.7f), "triple"),
            new Look("gold", new Color(1f, 0.85f, 0.45f), "sweep"),
        };

        /// <summary>Board finishes: multiplied into the playing surface's wood.</summary>
        public static readonly Look[] Boards =
        {
            new Look("natural", Color.white, null),
            new Look("walnut", new Color(0.72f, 0.58f, 0.46f), "regular"),
            new Look("honey", new Color(1f, 0.86f, 0.62f), "challenger"),
        };

        /// <summary>The chosen look, or the first (free) one if the choice is out of range or not open (yet).</summary>
        public static Look Chosen(Look[] looks, int index) =>
            index >= 0 && index < looks.Length && looks[index].Available ? looks[index] : looks[0];
    }
}
