using UnityEngine;
using UnityEngine.InputSystem;

namespace Karambol.Game
{
    /// <summary>
    /// Camera controls on top of <see cref="BoardCameraRig"/>:
    /// <list type="bullet">
    /// <item>Touch: pinch to zoom (around the fingers), drag with two fingers to move a zoomed view, twist two
    /// fingers to turn round the board.</item>
    /// <item>Mouse: wheel to zoom (around the cursor), right-drag to orbit (sideways turns, up/down tilts),
    /// middle-drag to move a zoomed view.</item>
    /// <item>Keys: Q / E turn, Z / X tilt, + / - zoom, V next view preset.</item>
    /// </list>
    /// One finger (or the left button) stays the striker's, and any camera gesture cancels a striker drag.
    /// </summary>
    public sealed class CameraGestureController : MonoBehaviour
    {
        [SerializeField] private BoardCameraRig rig;
        [SerializeField] private BoardView board;

        [Tooltip("Zoom change per mouse-wheel notch.")]
        [SerializeField] private float wheelZoomStep = 1.15f;

        [Tooltip("Degrees of orbit per pixel of right-drag.")]
        [SerializeField] private float orbitDegreesPerPixel = 0.25f;

        [Tooltip("Degrees per second for the Q/E and Z/X keys.")]
        [SerializeField] private float keyOrbitSpeed = 70f;

        private bool orbiting;
        private bool panning;
        private Vector2 lastMouse;
        private bool twoFingers;
        private Vector2 lastA;
        private Vector2 lastB;

        /// <summary>True while a camera gesture is in progress (the striker ignores the pointer then).</summary>
        public static bool GestureActive { get; private set; }

        private void OnDisable()
        {
            GestureActive = false;
            orbiting = panning = twoFingers = false;
        }

        private void Update()
        {
            bool active = false;
            active |= HandleTouch();
            active |= HandleMouse();
            HandleKeys();
            GestureActive = active;
        }

        private bool HandleTouch()
        {
            Touchscreen screen = Touchscreen.current;
            if (screen == null)
            {
                twoFingers = false;
                return false;
            }

            Vector2 a = default, b = default;
            int count = 0;
            foreach (var touch in screen.touches)
            {
                if (!touch.press.isPressed) continue;
                if (count == 0) a = touch.position.ReadValue();
                else if (count == 1) b = touch.position.ReadValue();
                count++;
            }

            if (count < 2)
            {
                twoFingers = false;
                return false;
            }

            if (!twoFingers)
            {
                twoFingers = true;
                lastA = a;
                lastB = b;
                return true;
            }

            Vector2 midBefore = (lastA + lastB) * 0.5f;
            Vector2 midNow = (a + b) * 0.5f;
            float before = (lastB - lastA).magnitude;
            float now = (b - a).magnitude;
            if (before > 10f && now > 10f)
            {
                rig.ZoomBy(now / before, midNow);
                float twist = Vector2.SignedAngle(lastB - lastA, b - a);
                rig.Orbit(twist, 0);
            }

            PanBetween(midBefore, midNow);
            lastA = a;
            lastB = b;
            return true;
        }

        private bool HandleMouse()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                return false;
            }

            Vector2 pos = mouse.position.ReadValue();
            bool overUi = StrikerController.PointerBlocked != null && StrikerController.PointerBlocked(pos);

            float scroll = mouse.scroll.ReadValue().y;
            if (scroll != 0 && !overUi)
            {
                rig.ZoomBy(scroll > 0 ? wheelZoomStep : 1f / wheelZoomStep, pos);
            }

            if (mouse.rightButton.wasPressedThisFrame && !overUi)
            {
                orbiting = true;
                lastMouse = pos;
            }

            if (mouse.middleButton.wasPressedThisFrame && !overUi)
            {
                panning = true;
                lastMouse = pos;
            }

            bool active = false;
            if (orbiting)
            {
                if (mouse.rightButton.isPressed)
                {
                    Vector2 d = pos - lastMouse;
                    rig.Orbit(-d.x * orbitDegreesPerPixel, -d.y * orbitDegreesPerPixel);
                    active = true;
                }
                else
                {
                    orbiting = false;
                }
            }

            if (panning)
            {
                if (mouse.middleButton.isPressed)
                {
                    PanBetween(lastMouse, pos);
                    active = true;
                }
                else
                {
                    panning = false;
                }
            }

            lastMouse = pos;
            return active;
        }

        private void HandleKeys()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            float turn = (kb.eKey.isPressed ? 1 : 0) - (kb.qKey.isPressed ? 1 : 0);
            float lean = (kb.xKey.isPressed ? 1 : 0) - (kb.zKey.isPressed ? 1 : 0);
            if (turn != 0 || lean != 0)
            {
                rig.Orbit(turn * keyOrbitSpeed * dt, lean * keyOrbitSpeed * 0.5f * dt);
            }

            if (kb.equalsKey.wasPressedThisFrame || kb.numpadPlusKey.wasPressedThisFrame) rig.ZoomBy(1.25f);
            if (kb.minusKey.wasPressedThisFrame || kb.numpadMinusKey.wasPressedThisFrame) rig.ZoomBy(0.8f);
            if (kb.vKey.wasPressedThisFrame) rig.CyclePreset();
        }

        /// <summary>Moves the view so the board point under <paramref name="from"/> ends up under <paramref name="to"/>.</summary>
        private void PanBetween(Vector2 from, Vector2 to)
        {
            if (from == to || rig.Zoom <= 1.001f)
            {
                return;
            }

            if (board.TryScreenToBoard(rig.Camera, from, out var p0) && board.TryScreenToBoard(rig.Camera, to, out var p1))
            {
                rig.Pan(p0 - p1);
            }
        }
    }
}
