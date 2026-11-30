using UnityEngine;

namespace Karambol.Game
{
    /// <summary>App-wide settings applied before the first scene loads.</summary>
    public static class AppSetup
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Init()
        {
            if (Application.isMobilePlatform)
            {
                // Mobile defaults to 30 fps; sliding discs and dragging need 60.
                Application.targetFrameRate = 60;

                // A turn can take a while to think about; do not let the screen dim mid-game.
                Screen.sleepTimeout = SleepTimeout.NeverSleep;
            }
        }
    }
}
