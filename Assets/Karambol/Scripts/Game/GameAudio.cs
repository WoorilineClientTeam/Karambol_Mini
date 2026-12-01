using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Plays the board's sounds from the simulation's events: clicks scaled by how hard discs meet, knocks off
    /// the frame, pockets (with a short vibration), the flick of each shot, and UI taps. Sounds are panned by
    /// where on the board they happen, as heard from the current player's seat.
    /// </summary>
    public sealed class GameAudio : MonoBehaviour
    {
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private BoardCameraRig cameraRig;

        [SerializeField] private int voices = 10;

        [Tooltip("Closing speed (m/s) that gives a full-volume click.")]
        [SerializeField] private float fullVolumeSpeed = 1.8f;

        [Tooltip("Hits softer than this fraction of full volume are not played.")]
        [SerializeField] private float quietest = 0.03f;

        [SerializeField, Range(0f, 1f)] private float stereoWidth = 0.6f;

        [Tooltip("Caps how many sounds start in one frame, so a big break does not pile up into noise.")]
        [SerializeField] private int maxPerFrame = 5;

        private AudioSource[] sources;
        private AudioClip[] clicks;
        private AudioClip thud;
        private AudioClip pocket;
        private AudioClip flick;
        private AudioClip uiTap;
        private AudioClip win;
        private AudioClip lose;
        private AudioClip timeWarning;
        private int nextSource;
        private int frame = -1;
        private int playedThisFrame;
        private System.Random random = new System.Random(1);

        /// <summary>Master volume, 0 to 1 (0 is silent).</summary>
        public float Volume { get; set; } = 0.8f;

        /// <summary>Sounds started since the scene loaded (diagnostics and tests).</summary>
        public int SoundsPlayed { get; private set; }

        private void Awake()
        {
            sources = new AudioSource[Mathf.Max(1, voices)];
            for (int i = 0; i < sources.Length; i++)
            {
                var go = new GameObject($"Voice {i}");
                go.transform.SetParent(transform, false);
                AudioSource s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.spatialBlend = 0;
                sources[i] = s;
            }

            int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            clicks = new[] { SfxSynth.DiscClick(0, rate), SfxSynth.DiscClick(1, rate), SfxSynth.DiscClick(2, rate) };
            thud = SfxSynth.CushionThud(rate);
            pocket = SfxSynth.Pocket(rate);
            flick = SfxSynth.Flick(rate);
            uiTap = SfxSynth.UiTap(rate);
            win = SfxSynth.Jingle(true, rate);
            lose = SfxSynth.Jingle(false, rate);
            timeWarning = SfxSynth.TimeWarning(rate);
        }

        private void OnEnable()
        {
            runner.EventRaised += OnShotEvent;
            runner.ShotStarted += OnShotStarted;
        }

        private void OnDisable()
        {
            runner.EventRaised -= OnShotEvent;
            runner.ShotStarted -= OnShotStarted;
        }

        public void PlayUi() => Play(uiTap, 0.5f, 0, 1);

        public void PlayBoardEnd(bool good) => Play(good ? win : lose, 0.7f, 0, 1);

        /// <summary>The turn timer is running low.</summary>
        public void PlayTimeWarning() => Play(timeWarning, 0.6f, 0, 1);

        private void OnShotStarted(ShotInput shot)
        {
            Play(flick, 0.25f + 0.5f * (float)shot.Power, 0, 1);
        }

        private void OnShotEvent(ShotEvent e)
        {
            float pan = Pan(e.Point);
            switch (e.Type)
            {
                case ShotEventType.DiscHit:
                {
                    float v = Mathf.Clamp01((float)e.ImpactSpeed / fullVolumeSpeed);
                    if (v < quietest) return;
                    Play(clicks[random.Next(clicks.Length)], Mathf.Pow(v, 0.7f), pan, 0.94f + 0.12f * (float)random.NextDouble());
                    if (v > 0.6f) Haptics.Pulse(10);
                    break;
                }

                case ShotEventType.CushionHit:
                {
                    float v = Mathf.Clamp01((float)e.ImpactSpeed / fullVolumeSpeed);
                    if (v < quietest) return;
                    Play(thud, 0.85f * Mathf.Pow(v, 0.7f), pan, 0.95f + 0.1f * (float)random.NextDouble());
                    break;
                }

                case ShotEventType.Pocketed:
                    Play(pocket, 0.9f, pan, 1);
                    Haptics.Pulse(30);
                    break;
            }
        }

        private float Pan(Vec2 point)
        {
            int seat = cameraRig != null ? cameraRig.Seat : 0;
            double across = Vec2.Dot(point, BoardSpec.SeatRight(seat)) / runner.Board.HalfSize;
            return Mathf.Clamp((float)across, -1, 1) * stereoWidth;
        }

        private void Play(AudioClip clip, float volume, float pan, float pitch)
        {
            if (clip == null || Volume <= 0 || volume <= 0)
            {
                return;
            }

            if (frame != Time.frameCount)
            {
                frame = Time.frameCount;
                playedThisFrame = 0;
            }

            if (playedThisFrame >= maxPerFrame)
            {
                return;
            }

            playedThisFrame++;
            SoundsPlayed++;
            AudioSource s = sources[nextSource];
            nextSource = (nextSource + 1) % sources.Length;
            s.pitch = pitch;
            s.panStereo = pan;
            s.PlayOneShot(clip, Mathf.Clamp01(volume) * Volume);
        }
    }
}
