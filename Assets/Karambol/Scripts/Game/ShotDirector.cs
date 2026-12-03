using System;
using System.Collections;
using Karambol.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Karambol.Game
{
    /// <summary>
    /// Turns a highlight shot into a short show. As a shot is fired it is run ahead on a copy
    /// (<see cref="ShotHighlight.Find"/>); if a coin is going to drop in a special way, the camera closes in on
    /// its pocket just before it gets there, playback slows round the drop, the pocket and the phone celebrate
    /// it, and the view eases back. A tap skips it. A lesser highlight straight after another one is left out,
    /// so the show stays special. Only playback changes: the shot's result is the same either way.
    /// <para>
    /// The close-up also looks in lower, and (where the quality level allows) the focus pulls in: a Gaussian
    /// depth of field whose blur starts far behind and comes up to just past the pocket as the camera closes in,
    /// so the pocket stays sharp and what lies beyond it softens. It follows the camera out again.
    /// </para>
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

        [Tooltip("Degrees the close-up looks in lower than the player's view (depth shows better from low down).")]
        [SerializeField] private float closeUpLower = 18f;

        [Tooltip("Global volume with a Gaussian depth of field, off except during a close-up.")]
        [SerializeField] private Volume focusVolume;

        private ShotHighlight plan;
        private float normalScale = 1;
        private bool closedIn;
        private bool dropped;
        private float releaseAt = -1;
        private int strokesSince = 100;
        private DepthOfField focus;
        private float focusRadius;
        private bool focusWarmed;

        /// <summary>The match on show (its state before the stroke tells who shoots and what counts).</summary>
        public Func<IMatch> MatchSource { get; set; }

        /// <summary>The highlight's coin just dropped (say what was special about it).</summary>
        public event Action<ShotHighlight> Dropped;

        /// <summary>The highlight being shown, or null.</summary>
        public ShotHighlight Current => plan;

        /// <summary>Highlights shown so far (diagnostics and tests).</summary>
        public int Shown { get; private set; }

        /// <summary>
        /// The focus blur's largest radius for this quality level (URP Gaussian, 0.5 to 1.5), or 0 for none. The
        /// first time it is allowed, it is run once unseen so its buffers exist before the first close-up.
        /// </summary>
        public void SetFocusBlur(float maxRadius)
        {
            focusRadius = maxRadius > 0 ? Mathf.Clamp(maxRadius, 0.5f, 1.5f) : 0;
            if (focusRadius > 0 && !focusWarmed && isActiveAndEnabled && Focus() != null)
            {
                StartCoroutine(WarmFocus());
            }
        }

        private void Awake()
        {
            if (runner == null) runner = FindFirstObjectByType<SimulationRunner>();
            if (cameraRig == null) cameraRig = FindFirstObjectByType<BoardCameraRig>();
            if (effects == null) effects = FindFirstObjectByType<BoardEffects>();
        }

        private void Start()
        {
            // The quality level may have been applied before this was active: warm the blur up now.
            if (focusRadius > 0 && !focusWarmed && Focus() != null) StartCoroutine(WarmFocus());
        }

        private void OnEnable()
        {
            runner.ShotStarted += OnShotStarted;
            runner.EventRaised += OnShotEvent;
            runner.ShotSettled += OnShotSettled;
            runner.ReplayFinished += Stop;   // a replay never settles, and may be cut short mid-show
        }

        private void OnDisable()
        {
            runner.ShotStarted -= OnShotStarted;
            runner.EventRaised -= OnShotEvent;
            runner.ShotSettled -= OnShotSettled;
            runner.ReplayFinished -= Stop;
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
                cameraRig.CloseUp(plan.Focus, (float)plan.Zoom, closeUpLower);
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

        private void LateUpdate()
        {
            if (focusVolume == null || !focusWarmed)
            {
                return;
            }

            // The blur rides on the close-up, in and out: it starts far behind and comes up to just past the point.
            float w = focusRadius > 0 ? cameraRig.CloseUpWeight : 0;
            bool on = w > 0.01f;
            if (focusVolume.enabled != on) focusVolume.enabled = on;
            if (!on || Focus() == null)
            {
                return;
            }

            float distance = Vector3.Distance(cameraRig.Camera.transform.position, cameraRig.CloseUpWorldPoint);
            float start = Mathf.Lerp(distance * 4f, distance * 1.03f, w);
            focus.gaussianStart.value = start;
            focus.gaussianEnd.value = start + distance * 0.45f;
            focus.gaussianMaxRadius.value = focusRadius;
        }

        /// <summary>The volume's own copy of its depth of field (so the asset is never changed), or null.</summary>
        private DepthOfField Focus()
        {
            if (focus == null && focusVolume != null) focusVolume.profile.TryGet(out focus);
            return focus;
        }

        /// <summary>Two frames with the blur on but out of sight, so its buffers are made before it is needed.</summary>
        private IEnumerator WarmFocus()
        {
            focus.gaussianStart.value = 1e5f;
            focus.gaussianEnd.value = 1e5f + 1;
            focusVolume.enabled = true;
            yield return null;
            yield return null;
            focusVolume.enabled = false;
            focusWarmed = true;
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
