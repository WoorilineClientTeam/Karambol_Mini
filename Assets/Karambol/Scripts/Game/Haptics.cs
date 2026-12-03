using UnityEngine;

namespace Karambol.Game
{
    /// <summary>Short vibration pulses for impacts and pockets. Android only for now; elsewhere it does nothing.</summary>
    public static class Haptics
    {
        public static bool Enabled = true;

#if UNITY_ANDROID || UNITY_IOS
        // Never true: the reference makes Unity add the VIBRATE permission to Android builds. Handheld exists
        // only on phone platforms, so desktop builds leave it out.
        private static bool forcePermissionReference = false;
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
        private static AndroidJavaObject vibrator;
#endif

        /// <summary>Vibrates for about <paramref name="milliseconds"/> (Android). Errors are ignored: haptics are never worth a crash.</summary>
        public static void Pulse(int milliseconds)
        {
            if (!Enabled || milliseconds <= 0)
            {
                return;
            }

#if UNITY_ANDROID || UNITY_IOS
            if (forcePermissionReference)
            {
                Handheld.Vibrate();
            }
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (vibrator == null)
                {
                    using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                    using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                    vibrator = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
                }

                vibrator?.Call("vibrate", (long)milliseconds);
            }
            catch (System.Exception)
            {
                Enabled = false;
            }
#endif
        }
    }
}
