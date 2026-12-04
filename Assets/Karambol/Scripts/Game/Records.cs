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
            "trick10",     // 10 stars in the trick shots
            "trick30",     // 30 stars in the trick shots
            "trickall",    // every trick shot made
            "coins100",    // 100 coins pocketed in all
            "veteran",     // play 50 matches
        };

        /// <summary>Stars for the first two trick shot achievements.</summary>
        public const int TrickStarsFew = 10;
        public const int TrickStarsMany = 30;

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

        /// <summary>
        /// The first trick shots' ids in their first order: the first builds with trick shots kept stars by place
        /// ("trick.0" …), moved once to the ids.
        /// </summary>
        private static readonly string[] FirstTrickIds =
        {
            "clear-two", "bank-top", "combo-three", "clear-three", "double-line",
            "bank-behind", "combo-corner", "clear-four", "double-corners", "clear-six",
        };

        private static bool tricksMoved;

        private static void MoveTrickStars()
        {
            if (tricksMoved) return;
            tricksMoved = true;
            bool any = false;
            for (int i = 0; i < FirstTrickIds.Length; i++)
            {
                string old = Prefix + "trick." + i;
                if (!PlayerPrefs.HasKey(old)) continue;
                string key = Prefix + "trick." + FirstTrickIds[i];
                PlayerPrefs.SetInt(key, Mathf.Max(PlayerPrefs.GetInt(key, 0), PlayerPrefs.GetInt(old, 0)));
                PlayerPrefs.DeleteKey(old);
                any = true;
            }

            if (any) PlayerPrefs.Save();
        }

        /// <summary>Stars earned on a trick shot (by its id): 0 until it is made, then 1 to 3.</summary>
        public static int TrickStars(string id)
        {
            MoveTrickStars();
            return PlayerPrefs.GetInt(Prefix + "trick." + id, 0);
        }

        /// <summary>Keeps the more of the stars stored and <paramref name="stars"/>.</summary>
        public static void SetTrickStars(string id, int stars)
        {
            if (stars <= TrickStars(id)) return;
            PlayerPrefs.SetInt(Prefix + "trick." + id, stars);
            PlayerPrefs.Save();
        }

        /// <summary>Stars earned over all the trick shots.</summary>
        public static int TrickStarsTotal()
        {
            int total = 0;
            foreach (Karambol.Core.TrickShot shot in Karambol.Core.TrickShots.All) total += TrickStars(shot.Id);
            return total;
        }

        /// <summary>
        /// Unlocks the trick shot achievements the stars have earned (stars saved by older builds included): call
        /// it after a trick shot is made and when the list opens.
        /// </summary>
        public static void CountTrickStars()
        {
            int total = 0;
            bool all = true;
            foreach (Karambol.Core.TrickShot shot in Karambol.Core.TrickShots.All)
            {
                int stars = TrickStars(shot.Id);
                total += stars;
                if (stars == 0) all = false;
            }

            if (total >= TrickStarsFew) Unlock("trick10");
            if (total >= TrickStarsMany) Unlock("trick30");
            if (all) Unlock("trickall");
        }

        /// <summary>The first trick shot is open, and each one after it once the one before is made.</summary>
        public static bool TrickOpen(int index) => index <= 0 || TrickStars(Karambol.Core.TrickShots.All[index - 1].Id) > 0;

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
    /// Looks for the striker, the coins and the board, some free and some opened by an achievement. Names are string
    /// keys "skin.{id}", "coins.{id}" and "finish.{id}"; the choice is kept in <see cref="GameSettings"/>. Looks are
    /// only ever seen on this device: online, each player sees their own.
    /// </summary>
    public static class Cosmetics
    {
        public readonly struct Look
        {
            public readonly string Id;
            public readonly Color Tint;

            /// <summary>The achievement that opens it, or null when it is free.</summary>
            public readonly string UnlockedBy;

            /// <summary>A coin set's light and dark coins as one colour each, for the players' chips and the scores popping up.</summary>
            public readonly Color Light;
            public readonly Color Dark;

            public Look(string id, Color tint, string unlockedBy)
            {
                Id = id;
                Tint = tint;
                UnlockedBy = unlockedBy;
                Light = Color.white;
                Dark = Color.black;
            }

            public Look(string id, string unlockedBy, Color light, Color dark)
            {
                Id = id;
                Tint = Color.white;
                UnlockedBy = unlockedBy;
                Light = light;
                Dark = dark;
            }

            public bool Available => UnlockedBy == null || Records.Has(UnlockedBy);
        }

        /// <summary>The coin set everyone starts with: the coin prefabs' own materials.</summary>
        public const string ClassicCoins = "classic";

        /// <summary>
        /// Coin sets: the light coins, the dark coins and the queen together, each a colour map of its own made by
        /// tools/art/make_coin_maps.py (dark coins cannot be tinted lighter). <see cref="BoardView"/> holds the maps.
        /// The light coin is always clearly lighter than the dark one, and the queen differs from the dark coin in
        /// hue, not green against red.
        /// </summary>
        public static readonly Look[] Coins =
        {
            new Look(ClassicCoins, null, new Color32(242, 232, 213, 255), new Color32(40, 38, 36, 255)),
            new Look("maple", "clean", new Color32(226, 182, 118, 255), new Color32(92, 58, 38, 255)),
            new Look("marble", "queen10", new Color32(236, 238, 230, 255), new Color32(56, 56, 58, 255)),
            new Look("gem", "hard", new Color32(52, 196, 188, 255), new Color32(16, 52, 98, 255)),
            new Look("ebony", "trickall", new Color32(246, 240, 228, 255), new Color32(44, 33, 28, 255)),
        };

        /// <summary>
        /// Striker looks: colours multiplied into its face, so the rings and the dot still show, and faces of their
        /// own with the same rings and dot.
        /// </summary>
        public static readonly Look[] Strikers =
        {
            new Look("classic", Color.white, null),
            new Look("ruby", new Color(1f, 0.55f, 0.55f), "first_win"),
            new Look("sapphire", new Color(0.58f, 0.72f, 1f), "queen"),
            new Look("jade", new Color(0.6f, 0.95f, 0.7f), "triple"),
            new Look("gold", new Color(1f, 0.85f, 0.45f), "sweep"),
            new Look("amethyst", new Color(0.78f, 0.62f, 1f), "trick10"),

            // Faces of their own (BoardView's striker faces, made by tools/art/make_striker_faces.py), not tinted.
            new Look("marble", Color.white, "break2"),
            new Look("compass", Color.white, "solo_fast"),
            new Look("lapis", Color.white, "online_win"),
        };

        /// <summary>Board finishes: colours multiplied into the playing surface's wood, and woods of their own.</summary>
        public static readonly Look[] Boards =
        {
            new Look("natural", Color.white, null),
            new Look("walnut", new Color(0.72f, 0.58f, 0.46f), "regular"),
            new Look("honey", new Color(1f, 0.86f, 0.62f), "challenger"),
            new Look("rosewood", new Color(0.86f, 0.62f, 0.52f), "trick30"),

            // Woods of their own (BoardView's board woods, baked by Karambol > Bake Board Woods), not tinted.
            new Look("teak", Color.white, null),
            new Look("bamboo", Color.white, "coins100"),
            new Look("zebrawood", Color.white, "veteran"),
        };

        /// <summary>The chosen look, or the first (free) one if the choice is out of range or not open (yet).</summary>
        public static Look Chosen(Look[] looks, int index) =>
            index >= 0 && index < looks.Length && looks[index].Available ? looks[index] : looks[0];
    }
}
