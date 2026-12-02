using System;
using Karambol.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Karambol.Game
{
    /// <summary>
    /// Turns a highlight shot into a short show. As a shot is fired it is run ahead on a copy
    /// (<see cref="ShotHighlight.Find"/>); if a coin is going to drop in a special way, the camera closes in on
    /// its pocket just before it gets there, playback slows round the drop, the pocket and the phone celebrate
    /// it, and the view eases back. A tap skips it. A lesser highlight straight after another one is left out,
    /// so the show stays special. Only playback changes: the shot's result is the same either way.
    /// </summary>
    [DefaultExecutionOrder(-150)]   // before the runner steps, so the playback speed applies to this frame
    public sealed class ShotDirector : MonoBehaviour
    {
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private BoardCameraRig cameraRig;
        [SerializeField] private BoardEffects effects;

        [Tooltip("Seconds the close-up stays after the drop and the slow motion, before easing back.")]
        [SerializeField] private float hold = 0.6f;

        [Tooltip("A lesser highlight (worth 2) this few strokes after the last one shown is left out.")]
        [SerializeField] private int spacing = 2;

        private ShotHighlight plan;
        private float normalScale = 1;
        private bool closedIn;
        private bool dropped;
        private float releaseAt = -1;
        private int strokesSince = 100;

        /// <summary>The match on show (its state before the stroke tells who shoots and what counts).</summary>
        public Func<IMatch> MatchSource { get; set; }

        /// <summary>The highlight's coin just dropped (say what was special about it).</summary>
        public event Action<ShotHighlight> Dropped;

        /// <summary>The highlight being shown, or null.</summary>
        public ShotHighlight Current => plan;

        /// <summary>Highlights shown so far (diagnostics and tests).</summary>
        public int Shown { get; private set; }

        private void Awake()
        {
            if (runner == null) runner = FindFirstObjectByType<SimulationRunner>();
            if (cameraRig == null) cameraRig = FindFirstObjectByType<BoardCameraRig>();
            if (effects == null) effects = FindFirstObjectByType<BoardEffects>();
        }

        private void OnEnable()
        {
            runner.ShotStarted += OnShotStarted;
            runner.EventRaised += OnShotEvent;
            runner.ShotSettled += OnShotSettled;
        }

        private void OnDisable()
        {
            runner.ShotStarted -= OnShotStarted;
            runner.EventRaised -= OnShotEvent;
            runner.ShotSettled -= OnShotSettled;
            Stop();
        }

        private void OnShotStarted(ShotInput shot)
        {
            Stop();
            strokesSince++;
            if (!GameSettings.ShotHighlights)
            {
                return;
            }

            ShotHighlight h = ShotHighlight.Find(runner.Simulation, MatchSource?.Invoke());
            if (h == null || (h.Worth < 3 && strokesSince <= spacing))
            {
                return;
            }

            plan = h;
            strokesSince = 0;
            Shown++;
            normalScale = runner.TimeScale;
        }

        private void Update()
        {
            if (plan == null)
            {
                return;
            }

            if (SkipPressed())
            {
                Stop();
                return;
            }

            double t = runner.Simulation.Time;
            if (runner.IsShotRunning)
            {
                runner.TimeScale = normalScale * (float)plan.PlaybackScale(t);
            }

            if (!closedIn && t >= plan.CameraStart)
            {
                cameraRig.CloseUp(plan.Focus, (float)plan.Zoom);
                closedIn = true;
            }

            bool over = !runner.IsShotRunning || (dropped && t >= plan.SlowEnd);
            if (releaseAt < 0 && over)
            {
                releaseAt = Time.unscaledTime + hold;
            }

            if (releaseAt >= 0 && Time.unscaledTime >= releaseAt)
            {
                Stop();
            }
        }

        private void OnShotEvent(ShotEvent e)
        {
            if (plan == null || dropped || e.Type != ShotEventType.Pocketed || e.Disc != plan.Disc)
            {
                return;
            }

            dropped = true;
            Haptics.Pulse(45);
            if (effects != null) effects.Celebrate(e.Other, runner.Simulation[e.Disc].Kind);
            Dropped?.Invoke(plan);
        }

        private void OnShotSettled()
        {
            if (plan != null) runner.TimeScale = normalScale;
        }

        /// <summary>A tap (not on a button) during the show skips it.</summary>
        private static bool SkipPressed()
        {
            Pointer pointer = Pointer.current;
            if (pointer == null || !pointer.press.wasPressedThisFrame)
            {
                return false;
            }

            Vector2 at = pointer.position.ReadValue();
            return StrikerController.PointerBlocked == null || !StrikerController.PointerBlocked(at);
        }

        /// <summary>Back to full speed and the player's own view.</summary>
        public void Stop()
        {
            if (plan != null) runner.TimeScale = normalScale;
            if (closedIn) cameraRig.EndCloseUp();
            plan = null;
            closedIn = false;
            dropped = false;
            releaseAt = -1;
        }
    }
}
