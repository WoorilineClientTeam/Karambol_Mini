using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Background music: one looped track for the menu and one for play, crossfaded when the screen changes.
    /// Either track may be left empty (silence there). Fades run on unscaled time, so they finish while the
    /// game is paused. Volume is the player's music setting, separate from the sound effects.
    /// </summary>
    public sealed class GameMusic : MonoBehaviour
    {
        public enum Track
        {
            None,
            Menu,
            Game,
        }

        [SerializeField] private AudioClip menuTrack;
        [SerializeField] private AudioClip gameTrack;

        [Tooltip("How loud the music sits under the effects at full music volume.")]
        [SerializeField, Range(0f, 1f)] private float mixLevel = 0.5f;

        [SerializeField] private float fadeSeconds = 1.2f;

        private AudioSource[] sources;
        private int active;
        private Track current = Track.None;
        private float volume = 0.6f;

        /// <summary>The player's music volume, 0 (off) to 1.</summary>
        public float Volume
        {
            get => volume;
            set => volume = Mathf.Clamp01(value);
        }

        /// <summary>The clip playing (or fading in) now; null for silence. For checks and tests.</summary>
        public AudioClip Playing => sources == null ? null : sources[active].clip;

        private void Awake()
        {
            sources = new AudioSource[2];
            for (int i = 0; i < sources.Length; i++)
            {
                var go = new GameObject($"Music {i}");
                go.transform.SetParent(transform, false);
                AudioSource s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.loop = true;
                s.spatialBlend = 0;
                s.volume = 0;
                s.ignoreListenerPause = true;
                sources[i] = s;
            }
        }

        /// <summary>Fades to a track (nothing happens if it is already playing).</summary>
        public void Play(Track track)
        {
            if (track == current || sources == null)
            {
                return;
            }

            current = track;
            AudioClip clip = track == Track.Menu ? menuTrack : track == Track.Game ? gameTrack : null;
            if (clip == sources[active].clip)
            {
                return;   // the same music for both screens carries straight on
            }

            active = 1 - active;
            AudioSource next = sources[active];
            next.clip = clip;
            next.volume = 0;
            if (clip != null) next.Play();
            else next.Stop();
        }

        private void Update()
        {
            float step = fadeSeconds > 0 ? Time.unscaledDeltaTime / fadeSeconds : 1;
            for (int i = 0; i < sources.Length; i++)
            {
                AudioSource s = sources[i];
                float target = i == active && s.clip != null ? volume * mixLevel : 0;
                s.volume = Mathf.MoveTowards(s.volume, target, step * Mathf.Max(mixLevel, 0.01f));
                if (i != active && s.isPlaying && s.volume <= 0)
                {
                    s.Stop();
                    s.clip = null;
                }
            }
        }
    }
}
