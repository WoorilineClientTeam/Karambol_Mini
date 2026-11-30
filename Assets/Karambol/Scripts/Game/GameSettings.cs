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
        public static int LastOpponent
        {
            get => PlayerPrefs.GetInt(Prefix + "opponent", 0);
            set { PlayerPrefs.SetInt(Prefix + "opponent", value); Save(); }
        }

        public static int LastDifficulty
        {
            get => PlayerPrefs.GetInt(Prefix + "difficulty", 1);
            set { PlayerPrefs.SetInt(Prefix + "difficulty", value); Save(); }
        }

        public static int LastMatchLength
        {
            get => PlayerPrefs.GetInt(Prefix + "matchLength", 0);
            set { PlayerPrefs.SetInt(Prefix + "matchLength", value); Save(); }
        }

        /// <summary>Menu: 0 = one player, 1 = two, 2 = four.</summary>
        public static int LastPlayers
        {
            get => PlayerPrefs.GetInt(Prefix + "players", 0);
            set { PlayerPrefs.SetInt(Prefix + "players", value); Save(); }
        }

        /// <summary>Menu: 0 = classic (or vs computer for one player), 1 = points (or solo challenge).</summary>
        public static int LastGame
        {
            get => PlayerPrefs.GetInt(Prefix + "game", 0);
            set { PlayerPrefs.SetInt(Prefix + "game", value); Save(); }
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
