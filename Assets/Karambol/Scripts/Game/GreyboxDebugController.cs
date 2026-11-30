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

        [Tooltip("Optional. Lets the tuning panel change the full-power pull length.")]
        [SerializeField] private StrikerController striker;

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
            text.AppendLine("Karambol developer info");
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

            DrawTuning(10 + size.y + 8, scale);
        }

        // ---------- physics tuning (try values on a device, then copy them into the scene) ----------

        private bool showTuning;
        private GUIStyle tuningLabel;

        private void DrawTuning(float top, float scale)
        {
            var buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(14 * scale) };
            if (GUI.Button(new Rect(10, top, 170 * scale, 34 * scale), showTuning ? "Hide tuning" : "Physics tuning", buttonStyle))
            {
                showTuning = !showTuning;
            }

            if (!showTuning)
            {
                return;
            }

            tuningLabel ??= new GUIStyle(GUI.skin.label);
            tuningLabel.fontSize = Mathf.RoundToInt(14 * scale);
            PhysicsConfig p = runner.Physics;

            GUILayout.BeginArea(new Rect(10, top + 40 * scale, 430 * scale, 420 * scale), GUI.skin.box);
            p.TableDeceleration = Slider("Table friction (m/s²)", p.TableDeceleration, 0.3, 2.0);

            // Only written when the slider moves (it works in floats): converting back and forth every frame
            // would nudge the factor.
            double wear = BoardPowder.WearPerShot(p.PowderWearFactor);
            double newWear = Slider("Powder wear per shot (0-1 scale)", wear, 0, 0.05);
            if (newWear != (float)wear) p.PowderWearFactor = BoardPowder.WearFactor(newWear);
            p.CushionRestitution = Slider("Cushion bounce", p.CushionRestitution, 0.4, 0.95);
            p.DiscRestitution = Slider("Disc bounce", p.DiscRestitution, 0.6, 0.99);
            p.MaxStrikerSpeed = Slider("Full-power striker speed (m/s)", p.MaxStrikerSpeed, 2, 8);
            if (striker != null)
            {
                striker.MaxPull = (float)Slider("Pull for full power (m)", striker.MaxPull, 0.06, 0.3);
            }

            GUILayout.Space(6 * scale);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Defaults", buttonStyle))
            {
                var d = new PhysicsConfig();
                p.TableDeceleration = BoardPowder.ToDeceleration(GameSettings.Powder);
                p.PowderWearFactor = GameSettings.PowderWear ? BoardPowder.WearFactor(BoardPowder.DefaultWearPerShot) : 1;
                p.CushionRestitution = d.CushionRestitution;
                p.DiscRestitution = d.DiscRestitution;
                p.MaxStrikerSpeed = d.MaxStrikerSpeed;
            }

            if (GUILayout.Button("Log values", buttonStyle))
            {
                Debug.Log($"[Karambol tuning] TableDeceleration={p.TableDeceleration:0.###} PowderWearPerShot={BoardPowder.WearPerShot(p.PowderWearFactor):0.####} CushionRestitution={p.CushionRestitution:0.###} " +
                          $"DiscRestitution={p.DiscRestitution:0.###} MaxStrikerSpeed={p.MaxStrikerSpeed:0.##}" +
                          (striker != null ? $" MaxPull={striker.MaxPull:0.###}" : ""));
            }

            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private double Slider(string label, double value, double min, double max)
        {
            GUILayout.Label($"{label}: {value:0.###}", tuningLabel);
            return GUILayout.HorizontalSlider((float)value, (float)min, (float)max);
        }
    }
}
