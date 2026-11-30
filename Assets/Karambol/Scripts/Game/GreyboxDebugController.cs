using System.Text;
using Karambol.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Karambol.Game
{
    /// <summary>
    /// Keyboard shortcuts and an on-screen readout for trying shots on the greybox board before real aiming
    /// (M3) exists. Every shot fired is shown in full so an interesting one can be replayed exactly.
    /// </summary>
    public sealed class GreyboxDebugController : MonoBehaviour
    {
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private BoardCameraRig cameraRig;

        [Tooltip("Optional. With a match running, R starts a new match and the keys that would break the rules (replay, seat change) are off.")]
        [SerializeField] private TurnManager turnManager;

        [SerializeField] private int randomSeed = 1;
        [SerializeField] private bool showOverlay = true;

        private static readonly ShotInput[] Presets =
        {
            new ShotInput(0, 0, 0, 1),
            new ShotInput(0, 0.1, 0.32, 0.8),
            new ShotInput(0, -0.15, -0.45, 0.65),
        };

        private readonly StringBuilder pocketed = new StringBuilder();
        private System.Random random;
        private ShotInput lastShot;
        private bool hasShot;
        private int hits;
        private int cushions;
        private double settleTime;

        private void Awake()
        {
            random = new System.Random(randomSeed);
        }

        private void OnEnable()
        {
            runner.EventRaised += OnShotEvent;
            runner.ShotSettled += OnShotSettled;
        }

        private void OnDisable()
        {
            runner.EventRaised -= OnShotEvent;
            runner.ShotSettled -= OnShotSettled;
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null)
            {
                return;
            }

            if (kb.spaceKey.wasPressedThisFrame) FireBreak();
            if (kb.digit1Key.wasPressedThisFrame) FirePreset(0);
            if (kb.digit2Key.wasPressedThisFrame) FirePreset(1);
            if (kb.digit3Key.wasPressedThisFrame) FirePreset(2);
            if (kb.fKey.wasPressedThisFrame) FireRandom();
            bool match = turnManager != null;
            if (kb.pKey.wasPressedThisFrame && hasShot && !match) ReplayLast();
            if (kb.rKey.wasPressedThisFrame)
            {
                if (match) turnManager.NewMatch();
                else ResetBoard();
            }

            if (kb.tKey.wasPressedThisFrame) ToggleSlowMotion();
            if (kb.tabKey.wasPressedThisFrame && !match) cameraRig.Seat += 1;
            if (kb.hKey.wasPressedThisFrame) showOverlay = !showOverlay;
        }

        public void FireBreak() => Fire(new ShotInput(cameraRig.Seat, 0, 0, 1));

        public void FirePreset(int index)
        {
            ShotInput p = Presets[index];
            Fire(new ShotInput(cameraRig.Seat, p.Offset, p.Angle, p.Power));
        }

        public void FireRandom()
        {
            double max = runner.Board.StrikerMaxOffset;
            double offset = (random.NextDouble() * 2 - 1) * max;
            double angle = (random.NextDouble() * 2 - 1) * 0.7;
            double power = 0.35 + random.NextDouble() * 0.65;
            Fire(new ShotInput(cameraRig.Seat, offset, angle, power));
        }

        /// <summary>Lays the board out again and fires the last shot, which gives the same result.</summary>
        public void ReplayLast()
        {
            runner.ResetBoard();
            Fire(lastShot);
        }

        public void ResetBoard()
        {
            if (!runner.IsShotRunning)
            {
                runner.ResetBoard();
                hasShot = false;
            }
        }

        public void ToggleSlowMotion() => runner.TimeScale = runner.TimeScale < 1f ? 1f : 0.25f;

        public void Fire(ShotInput shot)
        {
            if (runner.IsShotRunning)
            {
                return;
            }

            lastShot = shot;
            hasShot = true;
            hits = 0;
            cushions = 0;
            settleTime = 0;
            pocketed.Clear();
            runner.Shoot(shot);
        }

        private void OnShotEvent(ShotEvent e)
        {
            switch (e.Type)
            {
                case ShotEventType.DiscHit:
                    hits++;
                    break;
                case ShotEventType.CushionHit:
                    cushions++;
                    break;
                case ShotEventType.Pocketed:
                    if (pocketed.Length > 0) pocketed.Append(", ");
                    pocketed.Append(runner.Simulation[e.Disc].Kind).Append(" -> pocket ").Append(e.Other);
                    break;
            }
        }

        private void OnShotSettled()
        {
            settleTime = runner.Simulation.Time;
        }

        private void OnGUI()
        {
            if (!showOverlay)
            {
                return;
            }

            var text = new StringBuilder();
            bool match = turnManager != null;
            text.AppendLine("Karambol greybox (M5)");
            text.AppendLine("Drag along the base line: move striker   Arrows: nudge (Shift: fine)");
            text.AppendLine("Press on the striker, pull back, release: shoot (tiny pull cancels)");
            text.AppendLine(match
                ? "Debug shots for the current player: Space break, 1-3 presets, F random"
                : "Space: break   1-3: preset shots   F: random shot   P: replay last");
            text.AppendLine(match
                ? "R: new match   T: slow motion   H: hide this"
                : "R: reset board   T: slow motion   Tab: next seat   H: hide this");
            text.AppendLine();
            text.Append("Seat ").Append(cameraRig.Seat).Append("   speed x").Append(runner.TimeScale.ToString("0.##")).AppendLine();
            if (hasShot)
            {
                text.Append("Last shot: ").AppendLine(lastShot.ToString());
                text.Append(runner.IsShotRunning ? "Running " : "Settled ");
                text.Append((runner.IsShotRunning ? runner.Simulation.Time : settleTime).ToString("0.00")).Append(" s, ");
                text.Append(hits).Append(" disc hits, ").Append(cushions).AppendLine(" cushion hits");
                text.Append("Pocketed: ").Append(pocketed.Length > 0 ? pocketed.ToString() : "none");
            }

            float scale = Mathf.Max(1f, Screen.height / 1080f);
            GUIStyle style = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.UpperLeft,
                fontSize = Mathf.RoundToInt(14 * scale),
                padding = new RectOffset(10, 10, 8, 8),
            };
            GUIContent content = new GUIContent(text.ToString());
            Vector2 size = style.CalcSize(content);
            GUI.Box(new Rect(10, 10, size.x, size.y), content, style);
        }
    }
}
