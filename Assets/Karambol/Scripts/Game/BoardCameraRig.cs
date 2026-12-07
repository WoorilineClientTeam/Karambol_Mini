using System;
using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    public enum CameraPreset
    {
        /// <summary>From behind the seat, slightly tilted.</summary>
        Standard,

        /// <summary>Straight down.</summary>
        Top,

        /// <summary>Low behind the seat, looking along the board.</summary>
        Low,

        /// <summary>Tilted and turned to one side.</summary>
        Side,
    }

    /// <summary>
    /// Looks at the board from behind the current seat, at the distance that fits the whole board and frame
    /// between the HUD bars. On top of that the player can choose a view preset, zoom in (around a point),
    /// pan while zoomed, and orbit (turn round the board and change the tilt). Every change eases in, a seat
    /// change swings the camera round, and zoom and pan reset when the seat changes or a shot is fired.
    /// <para>
    /// A close-up (<see cref="CloseUp"/>, for a highlight shot) sits on top of all that: the view eases towards
    /// a board point and back again, leaving the player's own view as it was.
    /// </para>
    /// </summary>
    [RequireComponent(typeof(Camera))]
    [DefaultExecutionOrder(200)]
    public sealed class BoardCameraRig : MonoBehaviour
    {
        [SerializeField] private BoardView board;
        [SerializeField] private int seat;

        [Tooltip("Space kept around the frame, as a fraction of the screen.")]
        [SerializeField, Range(0f, 0.3f)] private float margin = 0.04f;

        [Tooltip("Roughly how long a turn to another seat or a view change takes (seconds).")]
        [SerializeField] private float turnTime = 0.5f;

        [SerializeField] private float maxZoom = 3.5f;
        [SerializeField] private float maxYaw = 60f;
        [SerializeField] private float minTilt;
        [SerializeField] private float maxTilt = 48f;

        [Tooltip("Zoom back out to the whole board when a shot is fired, so its result is visible.")]
        [SerializeField] private bool zoomOutOnShot = true;

        // (tilt, yaw) for each preset, in degrees.
        private static readonly (float tilt, float yaw)[] Presets =
        {
            (25f, 0f),
            (0f, 0f),
            (34f, 0f),
            (30f, 20f),
        };

        private Camera cam;
        private Quaternion rotation;
        private bool initialised;
        private float insetTop;
        private float insetBottom;
        private CameraPreset preset;

        private float targetTilt = 25f;
        private float targetYaw;
        private float targetZoom = 1f;
        private Vec2 targetFocus;
        private float tilt = 25f;
        private float yaw;
        private float zoom = 1f;
        private Vec2 focus;

        private Vec2 closeUpFocus;
        private float closeUpZoom = 1f;
        private float closeUpTarget;
        private float closeUpWeight;
        private float closeUpTilt;

        public Camera Camera => cam;

        /// <summary>The preset last chosen (free orbiting keeps it, but the view may differ).</summary>
        public CameraPreset Preset => preset;

        /// <summary>True when the player zoomed or orbited away from the preset.</summary>
        public bool IsAdjusted => targetZoom > 1.001f || Math.Abs(targetTilt - Presets[(int)preset].tilt) > 0.5f || Math.Abs(targetYaw - Presets[(int)preset].yaw) > 0.5f;

        public float Zoom => targetZoom;

        public event Action<CameraPreset> PresetChanged;

        public int Seat
        {
            get => seat;
            set
            {
                int s = ((value % BoardSpec.SeatCount) + BoardSpec.SeatCount) % BoardSpec.SeatCount;
                if (s != seat)
                {
                    seat = s;
                    ResetZoom();
                }
            }
        }

        /// <summary>
        /// Parts of the screen covered by UI bars (fractions of the screen height). The board is fitted into
        /// the space between them, and centred there.
        /// </summary>
        public void SetScreenInsets(float top, float bottom)
        {
            insetTop = Mathf.Clamp(top, 0, 0.45f);
            insetBottom = Mathf.Clamp(bottom, 0, 0.45f);
        }

        /// <summary>Switches to a preset view and clears zoom and orbit.</summary>
        public void SetPreset(CameraPreset value)
        {
            preset = value;
            targetTilt = Presets[(int)value].tilt;
            targetYaw = Presets[(int)value].yaw;
            ResetZoom();
            PresetChanged?.Invoke(value);
        }

        /// <summary>Next preset; if the view was adjusted, first goes back to the current preset.</summary>
        public CameraPreset CyclePreset()
        {
            SetPreset(IsAdjusted ? preset : (CameraPreset)(((int)preset + 1) % Presets.Length));
            return preset;
        }

        /// <summary>Back to the whole board (keeps the angle).</summary>
        public void ResetZoom()
        {
            targetZoom = 1;
            targetFocus = Vec2.Zero;
        }

        /// <summary>
        /// Zooms by <paramref name="factor"/> (&gt;1 closer). With a screen point, the board spot under it stays
        /// under it, as in a map.
        /// </summary>
        public void ZoomBy(float factor, Vector2? screenPoint = null)
        {
            float next = Mathf.Clamp(targetZoom * factor, 1, maxZoom);
            if (screenPoint.HasValue && board.TryScreenToBoard(cam, screenPoint.Value, out Vec2 p))
            {
                // Moving the focus this far keeps the point under the cursor (exact for a top view, close otherwise).
                double keep = 1 - targetZoom / next;
                targetFocus = targetFocus + (p - targetFocus) * keep;
            }

            targetZoom = next;
            ClampFocus();
        }

        /// <summary>
        /// Eases in on <paramref name="point"/> (board space), <paramref name="closeIn"/> times closer and
        /// <paramref name="lowerBy"/> degrees lower (up to the tilt limit), until <see cref="EndCloseUp"/>. The point
        /// is kept far enough in that the view does not leave the table.
        /// </summary>
        public void CloseUp(Vec2 point, float closeIn, float lowerBy = 0)
        {
            closeUpTilt = Mathf.Max(0, lowerBy);
            closeUpZoom = Mathf.Clamp(closeIn, 1, maxZoom);
            double outer = board.OuterHalfSizeWorld / Mathf.Max(1e-6f, board.WorldScale);
            double limit = outer * Math.Max(0, 1 - 0.6 / closeUpZoom);
            closeUpFocus = new Vec2(Math.Max(-limit, Math.Min(limit, point.X)), Math.Max(-limit, Math.Min(limit, point.Y)));
            closeUpTarget = 1;
        }

        /// <summary>Eases back from a close-up to the player's view.</summary>
        public void EndCloseUp() => closeUpTarget = 0;

        private float shakeStrength;
        private float shakeAge = float.MaxValue;
        private const float ShakeSeconds = 0.35f;

        /// <summary>
        /// A short, small shake of the view (the break), <paramref name="strength"/> 0 to 1. At full strength the camera
        /// wanders about half a percent of its distance, settling within about a third of a second.
        /// </summary>
        public void Shake(float strength)
        {
            shakeStrength = Mathf.Clamp01(strength);
            shakeAge = 0;
        }

        /// <summary>The shake's offset this frame, across and up the view, in units of the camera's distance.</summary>
        private Vector2 ShakeOffset()
        {
            if (shakeAge >= ShakeSeconds)
            {
                return Vector2.zero;
            }

            shakeAge += Time.unscaledDeltaTime;
            float fade = 1 - Mathf.Clamp01(shakeAge / ShakeSeconds);
            float t = shakeAge * 32f;
            float amount = 0.005f * shakeStrength * fade * fade;
            return new Vector2(Mathf.PerlinNoise(t, 0.3f) - 0.5f, Mathf.PerlinNoise(0.7f, t) - 0.5f) * (2 * amount);
        }

        /// <summary>A close-up is on, or still easing out.</summary>
        public bool InCloseUp => closeUpTarget > 0 || closeUpWeight > 0.001f;

        /// <summary>How far the close-up has eased in, 0 to 1 (smoothed, as the view uses it).</summary>
        public float CloseUpWeight => closeUpWeight * closeUpWeight * (3 - 2 * closeUpWeight);

        /// <summary>The point the close-up looks at, in the world.</summary>
        public Vector3 CloseUpWorldPoint => board.BoardToWorld(closeUpFocus);

        /// <summary>Turns round the board (yaw) and leans the view (tilt), in degrees.</summary>
        public void Orbit(float yawDegrees, float tiltDegrees)
        {
            targetYaw = Mathf.Clamp(targetYaw + yawDegrees, -maxYaw, maxYaw);
            targetTilt = Mathf.Clamp(targetTilt + tiltDegrees, minTilt, maxTilt);
        }

        /// <summary>Moves the zoomed view over the board by a board-space offset (metres).</summary>
        public void Pan(Vec2 boardDelta)
        {
            targetFocus = targetFocus + boardDelta;
            ClampFocus();
        }

        private void ClampFocus()
        {
            double limit = board != null && board.Runner != null ? board.Runner.Board.HalfSize * (1 - 1 / targetZoom) : 0;
            targetFocus = new Vec2(Math.Max(-limit, Math.Min(limit, targetFocus.X)), Math.Max(-limit, Math.Min(limit, targetFocus.Y)));
        }

        private void Awake()
        {
            cam = GetComponent<Camera>();
        }

        private void OnEnable()
        {
            if (board != null && board.Runner != null)
            {
                board.Runner.ShotStarted += OnShotStarted;
            }
        }

        private void OnDisable()
        {
            if (board != null && board.Runner != null)
            {
                board.Runner.ShotStarted -= OnShotStarted;
            }
        }

        private void OnShotStarted(ShotInput shot)
        {
            if (zoomOutOnShot)
            {
                ResetZoom();
            }
        }

        /// <summary>Jumps straight to the target view instead of easing.</summary>
        public void Snap()
        {
            tilt = targetTilt;
            yaw = targetYaw;
            zoom = targetZoom;
            focus = targetFocus;
            rotation = TargetRotation();
            Apply();
            initialised = true;
        }

        private void LateUpdate()
        {
            if (board == null || board.Content == null)
            {
                return;
            }

            if (!initialised)
            {
                Snap();
                return;
            }

            float k = 1 - Mathf.Exp(-Time.unscaledDeltaTime * 5f / Mathf.Max(0.01f, turnTime));
            float fast = 1 - Mathf.Exp(-Time.unscaledDeltaTime * 14f);
            tilt = Mathf.Lerp(tilt, targetTilt, fast);
            yaw = Mathf.Lerp(yaw, targetYaw, fast);
            zoom = Mathf.Lerp(zoom, targetZoom, fast);
            focus = focus + (targetFocus - focus) * fast;
            closeUpWeight = Mathf.Lerp(closeUpWeight, closeUpTarget, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 6f));
            if (closeUpTarget <= 0 && closeUpWeight < 0.001f) closeUpWeight = 0;
            rotation = Quaternion.Slerp(rotation, TargetRotation(), k);
            Apply();
        }

        private Quaternion TargetRotation()
        {
            Vec2 f = BoardSpec.SeatForward(seat);
            Vector3 up = board.Content.up;
            Vector3 forward = board.Content.TransformDirection(new Vector3((float)f.X, 0, (float)f.Y)).normalized;
            forward = Quaternion.AngleAxis(yaw, up) * forward;
            float t = Mathf.Min(maxTilt, tilt + closeUpTilt * CloseUpWeight) * Mathf.Deg2Rad;   // a close-up looks in lower
            Vector3 view = (forward * Mathf.Sin(t) - up * Mathf.Cos(t)).normalized;
            return Quaternion.LookRotation(view, forward);
        }

        private void Apply()
        {
            float tanV = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float centerY = (insetBottom - insetTop);
            // A close-up blends in over the player's own zoom and focus (smoothed, so it starts and ends gently).
            float w = closeUpWeight * closeUpWeight * (3 - 2 * closeUpWeight);
            float z = Mathf.Lerp(zoom, Mathf.Max(zoom, closeUpZoom), w);
            Vec2 f = focus + (closeUpFocus - focus) * w;
            float distance = FitDistance(board.Content.position, board.OuterHalfSizeWorld) / z;

            // Look at the focus point, shifted so it sits in the middle of the space between the HUD bars.
            Vector3 target = board.BoardToWorld(f);
            Vector3 forward = rotation * Vector3.forward;
            Vector3 upAxis = rotation * Vector3.up;
            Vector3 position = target - forward * distance + upAxis * (-centerY * tanV * distance);
            Vector2 shake = ShakeOffset();
            if (shake != Vector2.zero) position += (rotation * Vector3.right * shake.x + upAxis * shake.y) * distance;
            transform.SetPositionAndRotation(position, rotation);
        }

        /// <summary>
        /// Distance (for the current rotation) at which the four outer corners of the board fit in the screen
        /// area between the insets, less the margin, with the board centred in that area.
        /// </summary>
        private float FitDistance(Vector3 center, float half)
        {
            float tanV = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float tanH = tanV * cam.aspect;

            // The free area in normalised device coordinates (-1..1), shrunk by the margin.
            float yMin = -1 + 2 * insetBottom;
            float yMax = 1 - 2 * insetTop;
            float centerY = (yMin + yMax) * 0.5f;
            float halfX = 1 - margin;
            float halfY = (yMax - yMin) * 0.5f * (1 - margin);

            Vector3 forward = rotation * Vector3.forward;
            Vector3 up = rotation * Vector3.up;
            Vector3 right = board.Content.right * half;
            Vector3 fwd = board.Content.forward * half;
            Quaternion inverse = Quaternion.Inverse(rotation);
            float distance = half / Mathf.Min(halfY * tanV, halfX * tanH);

            for (int iteration = 0; iteration < 6; iteration++)
            {
                // Shifting the camera sideways (not turning it) moves the board's image into the free area.
                Vector3 position = center - forward * distance + up * (-centerY * tanV * distance);
                float worst = 0;
                for (int c = 0; c < 4; c++)
                {
                    Vector3 corner = center + ((c & 1) == 0 ? right : -right) + ((c & 2) == 0 ? fwd : -fwd);
                    Vector3 q = inverse * (corner - position);
                    if (q.z <= 0.0001f)
                    {
                        worst = 2;
                        continue;
                    }

                    float x = q.x / (q.z * tanH);
                    float y = q.y / (q.z * tanV);
                    worst = Mathf.Max(worst, Mathf.Abs(x) / halfX, Mathf.Abs(y - centerY) / halfY);
                }

                if (Mathf.Abs(worst - 1) < 0.002f)
                {
                    break;
                }

                distance *= worst;
            }

            return distance;
        }
    }
}
