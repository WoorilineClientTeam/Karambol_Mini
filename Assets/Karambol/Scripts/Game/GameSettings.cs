using System;
using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>Player preferences, saved with PlayerPrefs. <see cref="Changed"/> fires after any change.</summary>
    public static class GameSettings
    {
        private const string Prefix = "karambol.";

        public static event Action Changed;

        /// <summary>
        /// The name other players see online (<see cref="Karambol.Core.Net.PlayerNames.Clean"/>). Until one is
        /// chosen it is "Player" and four digits, made once and kept.
        /// </summary>
        public static string Nickname
        {
            get
            {
                string saved = Karambol.Core.Net.PlayerNames.Clean(PlayerPrefs.GetString(Prefix + "nickname", ""));
                if (saved.Length > 0) return saved;
                string made = "Player" + UnityEngine.Random.Range(1000, 10000);
                PlayerPrefs.SetString(Prefix + "nickname", made);
                PlayerPrefs.Save();
                return made;
            }
            set
            {
                string name = Karambol.Core.Net.PlayerNames.Clean(value);
                if (name.Length == 0) return;
                PlayerPrefs.SetString(Prefix + "nickname", name);
                Save();
            }
        }

        public static bool Sound
        {
            get => GetBool("sound", true);
            set => SetBool("sound", value);
        }

        public static float Volume
        {
            get => PlayerPrefs.GetFloat(Prefix + "volume", 0.8f);
            set { PlayerPrefs.SetFloat(Prefix + "volume", Mathf.Clamp01(value)); Save(); }
        }

        /// <summary>Background music on or off (separate from the sound effects).</summary>
        public static bool Music
        {
            get => GetBool("music", true);
            set => SetBool("music", value);
        }

        public static float MusicVolume
        {
            get => PlayerPrefs.GetFloat(Prefix + "musicVolume", 0.6f);
            set { PlayerPrefs.SetFloat(Prefix + "musicVolume", Mathf.Clamp01(value)); Save(); }
        }

        /// <summary>The platform's High quality level (post-processing, anti-aliasing, reflections) or its Low one.</summary>
        public static bool HighGraphics
        {
            get => GetBool("highGraphics", true);
            set => SetBool("highGraphics", value);
        }

        public static bool Vibration
        {
            get => GetBool("vibration", true);
            set => SetBool("vibration", value);
        }

        /// <summary>Show where the first hit sends the coin and the striker while aiming.</summary>
        public static bool AimGuide
        {
            get => GetBool("aimGuide", true);
            set => SetBool("aimGuide", value);
        }

        /// <summary>Close-ups and slow motion for special shots (see <see cref="ShotDirector"/>).</summary>
        public static bool ShotHighlights
        {
            get => GetBool("shotHighlights", true);
            set => SetBool("shotHighlights", value);
        }

        /// <summary>Accessibility: the texts read during play about a fifth bigger.</summary>
        public static bool BigText
        {
            get => GetBool("bigText", false);
            set => SetBool("bigText", value);
        }

        /// <summary>Accessibility: the top bar's buttons on the left, for a left thumb.</summary>
        public static bool LeftHanded
        {
            get => GetBool("leftHanded", false);
            set => SetBool("leftHanded", value);
        }

        /// <summary>Accessibility: aim line width, 0 thin, 1 normal, 2 thick.</summary>
        public static int AimLineWidth
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "aimLineWidth", 1), 0, 2);
            set { PlayerPrefs.SetInt(Prefix + "aimLineWidth", Mathf.Clamp(value, 0, 2)); Save(); }
        }

        /// <summary>Chosen striker look (index into <see cref="Cosmetics.Strikers"/>).</summary>
        public static int StrikerSkin
        {
            get => PlayerPrefs.GetInt(Prefix + "strikerSkin", 0);
            set { PlayerPrefs.SetInt(Prefix + "strikerSkin", value); Save(); }
        }

        /// <summary>Chosen coin set (index into <see cref="Cosmetics.Coins"/>).</summary>
        public static int CoinSet
        {
            get => PlayerPrefs.GetInt(Prefix + "coinSet", 0);
            set { PlayerPrefs.SetInt(Prefix + "coinSet", value); Save(); }
        }

        /// <summary>Chosen board finish (index into <see cref="Cosmetics.Boards"/>).</summary>
        public static int BoardFinish
        {
            get => PlayerPrefs.GetInt(Prefix + "boardFinish", 0);
            set { PlayerPrefs.SetInt(Prefix + "boardFinish", value); Save(); }
        }

        /// <summary>The camera shakes a little on the break.</summary>
        public static bool ScreenShake
        {
            get => GetBool("screenShake", true);
            set => SetBool("screenShake", value);
        }

        /// <summary>30-second turn limit for human players.</summary>
        public static bool TurnTimer
        {
            get => GetBool("turnTimer", true);
            set => SetBool("turnTimer", value);
        }

        /// <summary>Powder on the board, 0 (little: discs drag) to 1 (lots: they glide). See <see cref="BoardPowder"/>.</summary>
        public static float Powder
        {
            get => Mathf.Clamp01(PlayerPrefs.GetFloat(Prefix + "powder", (float)BoardPowder.Default));
            set { PlayerPrefs.SetFloat(Prefix + "powder", Mathf.Clamp01(value)); Save(); }
        }

        /// <summary>Shots wipe powder off, so the board slows during a board and is powdered again for the next.</summary>
        public static bool PowderWear
        {
            get => GetBool("powderWear", true);
            set => SetBool("powderWear", value);
        }

        /// <summary>Developer overlay and keyboard shortcuts.</summary>
        public static bool DebugInfo
        {
            get => GetBool("debug", false);
            set => SetBool("debug", value);
        }

        // Last menu choices, so the menu opens the way the player left it.

        /// <summary>Menu: how long a classic match runs. Before Medium existed it was saved as 0 = quick, 1 = full.</summary>
        public static MatchLength LastMatchLength
        {
            get
            {
                int fallback = PlayerPrefs.GetInt(Prefix + "matchLength", 0) == 1 ? (int)MatchLength.Full : (int)MatchLength.Quick;
                return (MatchLength)Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "length", fallback), 0, (int)MatchLength.Full);
            }
            set
            {
                PlayerPrefs.SetInt(Prefix + "length", (int)value);
                PlayerPrefs.DeleteKey(Prefix + "matchLength");
                Save();
            }
        }

        /// <summary>Menu: points games are a round (one board per player, the break moving on) rather than one board.</summary>
        public static bool PointsRound
        {
            get => GetBool("pointsRound", false);
            set => SetBool("pointsRound", value);
        }

        /// <summary>Menu: seats at the board, 0 = one (solo challenge), 1 = two, 2 = four.</summary>
        public static int LastPlayers
        {
            get => PlayerPrefs.GetInt(Prefix + "players", 1);
            set { PlayerPrefs.SetInt(Prefix + "players", value); Save(); }
        }

        /// <summary>Menu: 0 = classic (doubles with four), 1 = points. Solo has no choice.</summary>
        public static int LastGame
        {
            get => PlayerPrefs.GetInt(Prefix + "game", 0);
            set { PlayerPrefs.SetInt(Prefix + "game", value); Save(); }
        }

        /// <summary>Menu: play over the (test) network instead of on this device.</summary>
        public static bool PlayOnline
        {
            get => GetBool("online", false);
            set => SetBool("online", value);
        }

        // Who sits in each seat: a person, or the computer at a level.
        public const int SeatPerson = 0;
        public const int SeatEasy = 1;
        public const int SeatNormal = 2;
        public const int SeatHard = 3;

        /// <summary>A person in the first seat, Normal computers in the others.</summary>
        public static int[] DefaultSeats(int count)
        {
            var seats = new int[count];
            for (int i = 1; i < count; i++) seats[i] = SeatNormal;
            return seats;
        }

        /// <summary>The seat setup last used for a board of <paramref name="count"/> (1, 2 or 4) players.</summary>
        public static int[] Seats(int count)
        {
            int[] seats = DefaultSeats(count);
            string saved = PlayerPrefs.GetString(Prefix + "seats" + count, "");
            for (int i = 0; i < count && i < saved.Length; i++)
            {
                if (saved[i] >= '0' && saved[i] <= '3') seats[i] = saved[i] - '0';
            }

            return seats;
        }

        public static void SetSeats(int[] seats)
        {
            PlayerPrefs.SetString(Prefix + "seats" + seats.Length, string.Concat(seats));
            Save();
        }

        /// <summary>
        /// Once: turns the old menu choices (one kind of opponent and one computer level for every seat, and
        /// "1 player vs Computer") into seat setups.
        /// </summary>
        public static void MigrateMenu()
        {
            if (PlayerPrefs.GetInt(Prefix + "menuVersion", 1) >= 2)
            {
                return;
            }

            if (PlayerPrefs.HasKey(Prefix + "players"))
            {
                int level = Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "difficulty", 1), 0, 2) + 1;
                int opponent = PlayerPrefs.GetInt(Prefix + "opponent", 0);   // computer, same device, online, watch
                foreach (int count in new[] { 2, 4 })
                {
                    var seats = new int[count];
                    for (int i = 0; i < count; i++)
                    {
                        seats[i] = opponent == 1 ? SeatPerson : opponent == 3 || i > 0 ? level : SeatPerson;
                    }

                    PlayerPrefs.SetString(Prefix + "seats" + count, string.Concat(seats));
                }

                if (opponent == 2) PlayerPrefs.SetInt(Prefix + "online", 1);

                // "1 player vs Computer" is now two seats, the second a computer.
                if (PlayerPrefs.GetInt(Prefix + "players", 0) == 0 && PlayerPrefs.GetInt(Prefix + "game", 0) == 0)
                {
                    PlayerPrefs.SetInt(Prefix + "players", 1);
                    PlayerPrefs.SetString(Prefix + "seats2", $"{SeatPerson}{level}");
                }
                else if (PlayerPrefs.GetInt(Prefix + "players", 0) == 0)
                {
                    PlayerPrefs.SetInt(Prefix + "game", 0);   // solo: the game choice is free again for 2 and 4
                }
            }

            PlayerPrefs.DeleteKey(Prefix + "opponent");
            PlayerPrefs.DeleteKey(Prefix + "difficulty");
            PlayerPrefs.SetInt(Prefix + "menuVersion", 2);
            PlayerPrefs.Save();
        }

        /// <summary>Camera view preset (see <see cref="CameraPreset"/>).</summary>
        public static int CameraView
        {
            get => PlayerPrefs.GetInt(Prefix + "cameraView", 0);
            set { PlayerPrefs.SetInt(Prefix + "cameraView", value); Save(); }
        }

        /// <summary>Solo challenge: fewest strokes to clear the board (0 = none yet).</summary>
        public static int BestSoloStrokes
        {
            get => PlayerPrefs.GetInt(Prefix + "bestSolo", 0);
            set { PlayerPrefs.SetInt(Prefix + "bestSolo", value); Save(); }
        }

        private static bool GetBool(string key, bool fallback) => PlayerPrefs.GetInt(Prefix + key, fallback ? 1 : 0) != 0;

        private static void SetBool(string key, bool value)
        {
            PlayerPrefs.SetInt(Prefix + key, value ? 1 : 0);
            Save();
        }

        private static void Save()
        {
            PlayerPrefs.Save();
            Changed?.Invoke();
        }
    }
}
