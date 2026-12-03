using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Plays the board's sounds from the simulation's events: clicks scaled by how hard discs meet, knocks off
    /// the frame, pockets (with a short vibration), the flick of each shot, and UI taps. Sounds are panned by
    /// where on the board they happen, as heard from the current player's seat.
    /// <para>
    /// The clips are recorded sounds (Kenney, CC0; see docs/CREDITS.md). A board, UI or jingle slot left empty
    /// is built in code by <see cref="SfxSynth"/> instead; the cues for fouls, the queen and turns are simply
    /// silent without a clip, and match results fall back to the board jingles.
    /// </para>
    /// </summary>
    public sealed class GameAudio : MonoBehaviour
    {
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private BoardCameraRig cameraRig;

        [Header("Clips (several = picked at random)")]
        [SerializeField] private AudioClip[] discHitClips;
        [SerializeField] private AudioClip[] cushionHitClips;
        [SerializeField] private AudioClip[] pocketClips;
        [SerializeField] private AudioClip[] flickClips;
        [SerializeField] private AudioClip uiTapClip;
        [SerializeField] private AudioClip winClip;
        [SerializeField] private AudioClip loseClip;

        [Tooltip("Played twice, a moment apart, when a person's turn is running out.")]
        [SerializeField] private AudioClip timeWarningClip;

        [Header("Cues")]
        [SerializeField] private AudioClip foulClip;
        [SerializeField] private AudioClip queenCoveredClip;

        [Tooltip("A person on this device is up.")]
        [SerializeField] private AudioClip yourTurnClip;

        [Tooltip("The match is decided (board jingles are used if empty).")]
        [SerializeField] private AudioClip matchWinClip;
        [SerializeField] private AudioClip matchLoseClip;

        [SerializeField] private int voices = 10;

        [Tooltip("Closing speed (m/s) that gives a full-volume click.")]
        [SerializeField] private float fullVolumeSpeed = 1.8f;

        [Tooltip("Hits softer than this fraction of full volume are not played.")]
        [SerializeField] private float quietest = 0.03f;

        [SerializeField, Range(0f, 1f)] private float stereoWidth = 0.6f;

        [Tooltip("Caps how many sounds start in one frame, so a big break does not pile up into noise.")]
        [SerializeField] private int maxPerFrame = 5;

        [Header("Sliding")]
        [Tooltip("Loop of discs sliding over the powder, under every shot (built in code when empty).")]
        [SerializeField] private AudioClip slideClip;

        [Tooltip("Loudest the slide gets, before the master volume.")]
        [SerializeField, Range(0f, 1f)] private float slideVolume = 0.35f;

        [Tooltip("Total speed of the moving discs (m/s) at which the slide is about two thirds of its loudest.")]
        [SerializeField] private float slideSpeed = 1.5f;

        private AudioSource slide;
        private float slideLevel;

        private AudioSource[] sources;
        private AudioClip[] clicks;
        private AudioClip[] thuds;
        private AudioClip[] pockets;
        private AudioClip[] flicks;
        private AudioClip uiTap;
        private AudioClip win;
        private AudioClip lose;
        private AudioClip timeWarning;
        private bool warningTicks;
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
            clicks = Pick(discHitClips, () => new[] { SfxSynth.DiscClick(0, rate), SfxSynth.DiscClick(1, rate), SfxSynth.DiscClick(2, rate) });
            thuds = Pick(cushionHitClips, () => new[] { SfxSynth.CushionThud(rate) });
            pockets = Pick(pocketClips, () => new[] { SfxSynth.Pocket(rate) });
            flicks = Pick(flickClips, () => new[] { SfxSynth.Flick(rate) });
            uiTap = uiTapClip != null ? uiTapClip : SfxSynth.UiTap(rate);
            win = winClip != null ? winClip : SfxSynth.Jingle(true, rate);
            lose = loseClip != null ? loseClip : SfxSynth.Jingle(false, rate);

            // The built-in warning already beeps twice; a recorded tick is played twice.
            warningTicks = timeWarningClip != null;
            timeWarning = warningTicks ? timeWarningClip : SfxSynth.TimeWarning(rate);

            // The slide loops all the time at the level the moving discs set (silent between shots).
            var slideObject = new GameObject("Slide");
            slideObject.transform.SetParent(transform, false);
            slide = slideObject.AddComponent<AudioSource>();
            slide.playOnAwake = false;
            slide.spatialBlend = 0;
            slide.loop = true;
            slide.volume = 0;
            slide.clip = slideClip != null ? slideClip : SfxSynth.PowderSlide(rate);
            slide.Play();
        }

        /// <summary>Slide level for the discs moving now: quick to swell, slower to die away.</summary>
        private void Update()
        {
            float target = 0;
            CarromSimulation sim = runner.Simulation;
            if (runner.IsShotRunning && sim != null && Time.timeScale > 0)
            {
                double motion = 0;
                for (int i = 0; i < sim.DiscCount; i++)
                {
                    Disc d = sim[i];
                    if (d.IsOnBoard) motion += System.Math.Min(d.Velocity.Length, 3.0);
                }

                target = 1 - Mathf.Exp(-(float)motion / slideSpeed);
            }

            float rate = target > slideLevel ? 18f : 6f;
            slideLevel += (target - slideLevel) * (1 - Mathf.Exp(-rate * Time.unscaledDeltaTime));

            // Slow motion sounds duller and softer.
            float slow = runner.TimeScale;
            slide.volume = slideLevel * slideVolume * Volume * Mathf.Lerp(0.5f, 1f, Mathf.Clamp01(slow));
            slide.pitch = (0.8f + 0.35f * slideLevel) * Mathf.Lerp(0.7f, 1f, Mathf.Clamp01(slow));
        }

        /// <summary>The assigned clips (empty slots dropped), or the built-in ones if there are none.</summary>
        private static AudioClip[] Pick(AudioClip[] assigned, System.Func<AudioClip[]> builtIn)
        {
            AudioClip[] set = assigned == null ? new AudioClip[0] : System.Array.FindAll(assigned, c => c != null);
            return set.Length > 0 ? set : builtIn();
        }

        private AudioClip Any(AudioClip[] set) => set[random.Next(set.Length)];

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

        /// <summary>A board ended; when it also decides the match, the match jingle plays instead.</summary>
        public void PlayBoardEnd(bool good, bool matchOver)
        {
            AudioClip match = good ? matchWinClip : matchLoseClip;
            Play(matchOver && match != null ? match : good ? win : lose, 0.7f, 0, 1);
        }

        /// <summary>A foul (the striker went into a pocket).</summary>
        public void PlayFoul() => Play(foulClip, 0.6f, 0, 1);

        public void PlayQueenCovered() => Play(queenCoveredClip, 0.6f, 0, 1);

        /// <summary>A person on this device is up (not used when the computer plays).</summary>
        public void PlayYourTurn() => Play(yourTurnClip, 0.45f, 0, 1);

        /// <summary>The turn timer is running low.</summary>
        public void PlayTimeWarning()
        {
            Play(timeWarning, 0.7f, 0, 1);
            if (warningTicks)
            {
                StartCoroutine(SecondTick());
            }
        }

        private System.Collections.IEnumerator SecondTick()
        {
            yield return new WaitForSecondsRealtime(0.18f);
            Play(timeWarning, 0.7f, 0, 1.12f);
        }

        private void OnShotStarted(ShotInput shot)
        {
            Play(Any(flicks), 0.25f + 0.5f * (float)shot.Power, 0, 0.95f + 0.1f * (float)random.NextDouble());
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
                    Play(Any(clicks), Mathf.Pow(v, 0.7f), pan, 0.94f + 0.12f * (float)random.NextDouble());
                    if (v > 0.6f) Haptics.Pulse(10);
                    break;
                }

                case ShotEventType.CushionHit:
                {
                    float v = Mathf.Clamp01((float)e.ImpactSpeed / fullVolumeSpeed);
                    if (v < quietest) return;
                    Play(Any(thuds), 0.85f * Mathf.Pow(v, 0.7f), pan, 0.95f + 0.1f * (float)random.NextDouble());
                    break;
                }

                case ShotEventType.Pocketed:
                    Play(Any(pockets), 0.9f, pan, 0.96f + 0.08f * (float)random.NextDouble());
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
