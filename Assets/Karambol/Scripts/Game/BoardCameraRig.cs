using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Looks down at the board from behind a seat (seat's forward pointing up the screen), slightly tilted,
    /// at the distance that fits the whole board and frame on screen for the current aspect ratio.
    /// Turning to another seat swings the camera round smoothly.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    [DefaultExecutionOrder(200)]
    public sealed class BoardCameraRig : MonoBehaviour
    {
        [SerializeField] private BoardView board;
        [SerializeField] private int seat;

        [Tooltip("0 = straight down. Leaning back from the seat gives the board some depth.")]
        [SerializeField, Range(0f, 40f)] private float tiltDegrees = 10f;

        [Tooltip("Space kept around the frame, as a fraction of the screen.")]
        [SerializeField, Range(0f, 0.3f)] private float margin = 0.04f;

        [Tooltip("Roughly how long a turn to another seat takes (seconds).")]
        [SerializeField] private float turnTime = 0.5f;

        private Camera cam;
        private Quaternion rotation;
        private bool initialised;

        public Camera Camera => cam;

        public int Seat
        {
            get => seat;
            set => seat = ((value % BoardSpec.SeatCount) + BoardSpec.SeatCount) % BoardSpec.SeatCount;
        }

        private void Awake()
        {
            cam = GetComponent<Camera>();
        }

        /// <summary>Jumps straight to the target view instead of turning.</summary>
        public void Snap()
        {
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
            rotation = Quaternion.Slerp(rotation, TargetRotation(), k);
            Apply();
        }

        private Quaternion TargetRotation()
        {
            Vec2 f = BoardSpec.SeatForward(seat);
            Vector3 forward = board.Content.TransformDirection(new Vector3((float)f.X, 0, (float)f.Y)).normalized;
            Vector3 down = -board.Content.up;
            float tilt = tiltDegrees * Mathf.Deg2Rad;
            Vector3 view = (forward * Mathf.Sin(tilt) + down * Mathf.Cos(tilt)).normalized;
            return Quaternion.LookRotation(view, forward);
        }

        private void Apply()
        {
            Vector3 center = board.Content.position;
            float half = board.OuterHalfSizeWorld;
            float distance = FitDistance(center, half);
            transform.SetPositionAndRotation(center - rotation * Vector3.forward * distance, rotation);
        }

        /// <summary>Distance at which all four outer corners of the board fit inside the view, less the margin.</summary>
        private float FitDistance(Vector3 center, float half)
        {
            float tanV = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * (1 - margin);
            float tanH = tanV * cam.aspect;
            float distance = half / Mathf.Min(tanV, tanH);

            Vector3 right = board.Content.right * half;
            Vector3 fwd = board.Content.forward * half;
            Quaternion inverse = Quaternion.Inverse(rotation);

            for (int iteration = 0; iteration < 4; iteration++)
            {
                Vector3 position = center - rotation * Vector3.forward * distance;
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

                    worst = Mathf.Max(worst, Mathf.Abs(q.x / (q.z * tanH)), Mathf.Abs(q.y / (q.z * tanV)));
                }

                if (worst <= 1.0001f)
                {
                    break;
                }

                distance *= worst;
            }

            return distance;
        }
    }
}
