using System;
using Karambol.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Karambol.Game
{
    /// <summary>
    /// Local player's striker handling, for mouse and touch alike:
    /// <list type="bullet">
    /// <item>Drag the striker sideways, or press anywhere near the base line and drag, to move it along the line.</item>
    /// <item>Press on the striker and pull back like a slingshot; release to shoot. Releasing with almost no pull cancels.</item>
    /// <item>Left/right arrow keys nudge the striker; holding Shift nudges finer.</item>
    /// </list>
    /// A press on the striker waits for the first real movement: mostly along the base line means move,
    /// anything else means aim. An aim that started by mistake turns back into a move when the finger is brought
    /// between the two base lines and slid along them, unless it was already pulled hard (see aimCommitPower):
    /// steep angled shots still work by pulling back first and then swinging.
    /// A striker spot that is not legal or sits on a disc turns the striker red and blocks the shot.
    /// </summary>
    public sealed class StrikerController : MonoBehaviour
    {
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private BoardView boardView;
        [SerializeField] private BoardCameraRig cameraRig;
        [SerializeField] private AimGuideView guide;

        [Tooltip("Pull length for full power, in board metres.")]
        [SerializeField] private float maxPull = 0.16f;

        [Tooltip("Releasing below this power cancels instead of shooting.")]
        [SerializeField, Range(0f, 0.3f)] private float minPower = 0.05f;

        [Tooltip("How far out from the striker edge a press still grabs it, as a multiple of its radius.")]
        [SerializeField] private float grabRadiusScale = 1.8f;

        [Tooltip("How far from the base line (board metres, either side) a press moves the striker.")]
        [SerializeField] private float placementBand = 0.06f;

        [Tooltip("Movement (board metres) after pressing on the striker before deciding between moving and aiming.")]
        [SerializeField] private float decideDistance = 0.012f;

        [Tooltip("An aim turns back into a move when the finger is between the two base lines, widened by this " +
                 "much (board metres) either side for a fingertip...")]
        [SerializeField] private float moveBandMargin = 0.005f;

        [Tooltip("...and at least this far (board metres) to the side of the striker, so a short pull straight " +
                 "back stays an aim.")]
        [SerializeField] private float moveSideways = 0.03f;

        [Tooltip("Once a pull reaches this power it stays an aim, so pulling back and then swinging round close to " +
                 "the line (a steep shot) is not taken for a move.")]
        [SerializeField, Range(0f, 1f)] private float aimCommitPower = 0.35f;

        [SerializeField, Range(10f, 89f)] private float maxAimDegrees = 85f;

        [Tooltip("Keyboard nudge per second, in board metres.")]
        [SerializeField] private float nudgeSpeed = 0.08f;

        [SerializeField] private Color blockedTint = new Color(1f, 0.3f, 0.3f);

        private enum Mode
        {
            Waiting,
            Ready,

            /// <summary>Pressed on the striker; the first movement decides between placing and aiming.</summary>
            Grabbed,
            Placing,
            Aiming,
        }

        private readonly double[] lastOffsetBySeat = new double[BoardSpec.SeatCount];
        private Mode mode = Mode.Waiting;
        private int seat = -1;
        private int layoutVersion = -1;
        private double offset;
        private bool spotClear;
        private Vec2 pullPoint;
        private Vec2 pressPoint;
        private double offsetAtPress;
        private bool placingFromGrab;
        private bool aimCommitted;

        /// <summary>Raised when the player releases a valid shot (already passed to the runner).</summary>
        public event Action<ShotInput> ShotFired;

        /// <summary>
        /// Set by the UI: true for a screen position (pixels, origin bottom left) over a button or panel, so
        /// presses there never move or shoot the striker.
        /// </summary>
        public static Func<Vector2, bool> PointerBlocked;

        /// <summary>
        /// When set (online play), a released shot goes here instead of straight to the runner: the handler
        /// sends it to the host, which then announces it to everyone (including this device).
        /// </summary>
        public Action<ShotInput> ShotOverride { get; set; }

        /// <summary>
        /// Raised while the local player places and aims (offset, angle, power, aiming), so online play can show
        /// it to the others. Throttled to a few times a second.
        /// </summary>
        public event Action<double, double, double, bool> AimChanged;

        private float aimSendTimer;

        /// <summary>Pull length for full power, in board metres (tuning).</summary>
        public float MaxPull
        {
            get => maxPull;
            set => maxPull = Mathf.Clamp(value, 0.03f, 0.5f);
        }

        public bool IsAiming => mode == Mode.Aiming;
        public string State => mode.ToString();
        public bool IsSpotClear => spotClear;
        public double Offset => offset;

        /// <summary>
        /// A spot on the base line the striker must be shot from (a trick shot's), or null to move it freely. While
        /// it is set the striker stays there: a press on it can only aim.
        /// </summary>
        public double? FixedOffset { get; set; }

        private void OnDisable()
        {
            mode = Mode.Waiting;
            if (guide != null)
            {
                guide.Hide();
            }

            if (runner != null && runner.Simulation != null && boardView != null)
            {
                SetStrikerTint(null);
            }
        }

        private void Update()
        {
            if (runner.Simulation == null)
            {
                return;
            }

            if (runner.IsShotRunning)
            {
                if (mode != Mode.Waiting)
                {
                    mode = Mode.Waiting;
                    guide.Hide();
                    SetStrikerTint(null);
                }

                return;
            }

            if (mode == Mode.Waiting || layoutVersion != runner.LayoutVersion || seat != cameraRig.Seat)
            {
                BeginTurn(cameraRig.Seat);
            }

            HandlePointer();
            HandleKeys();
            UpdateVisuals();
        }

        /// <summary>Puts the striker on the seat's base line, at its last spot if still clear, else the nearest clear one.</summary>
        private void BeginTurn(int newSeat)
        {
            seat = newSeat;
            layoutVersion = runner.LayoutVersion;
            double clear = FixedOffset ?? 0;
            if (!FixedOffset.HasValue) StrikerPlacement.TryFindClearOffset(runner.Simulation, seat, lastOffsetBySeat[seat], out clear);
            MoveStriker(clear);
            mode = Mode.Ready;
        }

        private void HandlePointer()
        {
            Pointer pointer = Pointer.current;
            if (pointer == null)
            {
                return;
            }

            // A camera gesture (second finger, right/middle drag) takes over: drop any striker drag in progress.
            if (CameraGestureController.GestureActive)
            {
                if (mode == Mode.Grabbed || mode == Mode.Aiming || mode == Mode.Placing)
                {
                    mode = Mode.Ready;
                    guide.Hide();
                }

                return;
            }

            Camera cam = cameraRig.Camera;
            Vector2 screen = pointer.position.ReadValue();
            if (!boardView.TryScreenToBoard(cam, screen, out Vec2 p))
            {
                return;
            }

            if (pointer.press.wasPressedThisFrame)
            {
                if (PointerBlocked != null && PointerBlocked(screen))
                {
                    return;
                }

                OnPress(p);
            }
            else if (pointer.press.isPressed)
            {
                if (mode == Mode.Grabbed)
                {
                    DecideGrab(p);
                }
                else if (mode == Mode.Aiming)
                {
                    CheckAimBackToMove(p);
                }

                if (mode == Mode.Placing)
                {
                    MoveStriker(placingFromGrab
                        ? offsetAtPress + Vec2.Dot(p - pressPoint, BoardSpec.SeatRight(seat))
                        : OffsetAlongBaseLine(p));
                }
                else if (mode == Mode.Aiming)
                {
                    pullPoint = p;
                }
            }

            if (pointer.press.wasReleasedThisFrame)
            {
                OnRelease();
            }
        }

        private void OnPress(Vec2 p)
        {
            Disc striker = runner.Simulation[runner.Simulation.StrikerIndex];
            if (Vec2.Distance(p, striker.Position) <= striker.Radius * grabRadiusScale)
            {
                mode = Mode.Grabbed;
                pressPoint = p;
                pullPoint = p;
                offsetAtPress = offset;
                aimCommitted = false;
                return;
            }

            if (FixedOffset.HasValue) return;   // nowhere else to put it
            BoardSpec board = runner.Board;
            double fromBaseLine = Vec2.Dot(p, BoardSpec.SeatForward(seat)) + board.StrikerLineDistance;
            double along = Math.Abs(Vec2.Dot(p, BoardSpec.SeatRight(seat)));
            if (Math.Abs(fromBaseLine) <= placementBand && along <= board.StrikerMaxOffset + placementBand)
            {
                mode = Mode.Placing;
                placingFromGrab = false;
                MoveStriker(OffsetAlongBaseLine(p));
            }
        }

        private void DecideGrab(Vec2 p)
        {
            Vec2 delta = p - pressPoint;
            if (delta.Length < decideDistance)
            {
                return;
            }

            double along = Math.Abs(Vec2.Dot(delta, BoardSpec.SeatRight(seat)));
            double across = Math.Abs(Vec2.Dot(delta, BoardSpec.SeatForward(seat)));
            if (along > 2 * across && !FixedOffset.HasValue)
            {
                mode = Mode.Placing;
                placingFromGrab = true;
            }
            else
            {
                mode = Mode.Aiming;
            }
        }

        /// <summary>
        /// Aiming whose finger comes back between the base lines and slides along them becomes a move, the striker
        /// following the finger from where it was pressed. A pull that has reached <see cref="aimCommitPower"/>
        /// stays an aim for the rest of the drag.
        /// </summary>
        private void CheckAimBackToMove(Vec2 p)
        {
            Vec2 striker = runner.Simulation[runner.Simulation.StrikerIndex].Position;
            if ((striker - p).Length >= aimCommitPower * maxPull)
            {
                aimCommitted = true;
            }

            if (aimCommitted || FixedOffset.HasValue)
            {
                return;
            }

            BoardSpec board = runner.Board;
            double fromLine = Vec2.Dot(p, BoardSpec.SeatForward(seat)) + board.StrikerLineDistance;
            double sideways = Math.Abs(Vec2.Dot(p - striker, BoardSpec.SeatRight(seat)));
            if (Math.Abs(fromLine) <= board.BaselineWidth * 0.5 + moveBandMargin && sideways >= moveSideways)
            {
                mode = Mode.Placing;
                placingFromGrab = true;
            }
        }

        private void OnRelease()
        {
            if (mode == Mode.Aiming)
            {
                ShotInput shot = CurrentShot();
                mode = Mode.Ready;
                if (spotClear && shot.Power >= minPower)
                {
                    Fire(shot);
                    return;
                }
            }

            if (mode == Mode.Placing || mode == Mode.Grabbed)
            {
                mode = Mode.Ready;
            }
        }

        private void HandleKeys()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null || mode != Mode.Ready)
            {
                return;
            }

            float dir = (kb.rightArrowKey.isPressed ? 1 : 0) - (kb.leftArrowKey.isPressed ? 1 : 0);
            if (dir != 0)
            {
                float speed = kb.shiftKey.isPressed ? nudgeSpeed * 0.2f : nudgeSpeed;
                MoveStriker(offset + dir * speed * Time.unscaledDeltaTime);
            }
        }

        /// <summary>
        /// Puts the striker on a spot of a seat's base line (a hint). Any other seat's spot is used when the
        /// player turns to that seat; a drag in progress is left alone. The player can move it as usual.
        /// </summary>
        public void PlaceAt(int placeSeat, double placeOffset)
        {
            lastOffsetBySeat[placeSeat] = placeOffset;
            if (placeSeat == seat && mode == Mode.Ready)
            {
                MoveStriker(placeOffset);
            }
        }

        private double OffsetAlongBaseLine(Vec2 p) => Vec2.Dot(p, BoardSpec.SeatRight(seat));

        private void MoveStriker(double desired)
        {
            if (FixedOffset.HasValue) desired = FixedOffset.Value;
            offset = StrikerPlacement.LegalizeOffset(runner.Board, desired);
            runner.PlaceStriker(seat, offset);
            spotClear = StrikerPlacement.IsClear(runner.Simulation, seat, offset);
            lastOffsetBySeat[seat] = offset;
        }

        private ShotInput CurrentShot()
        {
            Disc striker = runner.Simulation[runner.Simulation.StrikerIndex];
            return AimMath.FromPull(seat, offset, striker.Position, pullPoint, maxPull, maxAimDegrees * Mathf.Deg2Rad);
        }

        private void Fire(ShotInput shot)
        {
            guide.Hide();
            SetStrikerTint(null);
            AimChanged?.Invoke(shot.Offset, shot.Angle, shot.Power, false);
            if (ShotOverride != null)
            {
                ShotOverride(shot);
                enabled = false;
            }
            else
            {
                runner.Shoot(shot);
            }

            ShotFired?.Invoke(shot);
        }

        private void UpdateVisuals()
        {
            SetStrikerTint(spotClear ? (Color?)null : blockedTint);

            if (mode != Mode.Aiming)
            {
                guide.Hide();
                ShareAim(offset, 0, 0, false);
                return;
            }

            CarromSimulation sim = runner.Simulation;
            Disc striker = sim[sim.StrikerIndex];
            ShotInput shot = CurrentShot();
            ShareAim(offset, shot.Angle, shot.Power, true);
            Vec2 aim = AimMath.DirectionFromAngle(seat, shot.Angle);
            AimPrediction prediction = AimGuide.PredictStriker(sim, aim);
            Vec2 target = prediction.Kind == AimHitKind.Disc ? sim[prediction.Target].Position : Vec2.Zero;

            // Draw the pull along the clamped aim so the line and the shot always agree.
            Vec2 drawnPull = striker.Position - aim * (shot.Power * maxPull);
            guide.Show(striker.Position, striker.Radius, drawnPull, shot.Power, prediction, target, spotClear && shot.Power >= minPower);
        }

        private (double offset, double angle, double power, bool aiming) lastShared;

        /// <summary>Reports placement and aim to listeners, at most ten times a second and only when it changed.</summary>
        private void ShareAim(double placeOffset, double angle, double power, bool aiming)
        {
            if (AimChanged == null)
            {
                return;
            }

            aimSendTimer -= Time.unscaledDeltaTime;
            var now = (placeOffset, angle, power, aiming);
            if (aimSendTimer > 0 || now == lastShared)
            {
                return;
            }

            aimSendTimer = 0.1f;
            lastShared = now;
            AimChanged(placeOffset, angle, power, aiming);
        }

        private void SetStrikerTint(Color? tint)
        {
            int index = runner.Simulation.StrikerIndex;
            if (index >= 0 && boardView.TryGetView(index, out DiscView view))
            {
                view.SetTint(tint);
            }
        }
    }
}
