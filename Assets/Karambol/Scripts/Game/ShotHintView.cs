using System;
using System.Collections.Generic;
using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// A person's hint (see <see cref="ShotHintPlanner"/>): plans a few milliseconds per frame, then draws the
    /// suggestion until the next shot. It shows a ring on the striker spot, the pull to make (a dot at its end),
    /// the striker's path to the first coin, that coin's path (faint when it does not drop), and the path of each
    /// coin the shot pockets for the player. It pulses gently in its own
    /// colour over a dark edge (so it shows on light wood and dark coins alike), and never reads as the aim
    /// guide, which draws over it while the player aims.
    /// </summary>
    public sealed class ShotHintView : MonoBehaviour
    {
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private BoardView board;
        [SerializeField] private StrikerController striker;
        [SerializeField] private Material lineMaterial;

        [Tooltip("Thinking time per frame, in milliseconds.")]
        [SerializeField] private float frameBudgetMs = 8f;

        [Tooltip("Line width in board metres.")]
        [SerializeField] private float lineWidth = 0.003f;

        [SerializeField] private Color color = new Color(0.3f, 0.95f, 0.85f, 1f);

        [Tooltip("The dark edge under every line.")]
        [SerializeField] private Color edgeColor = new Color(0f, 0.1f, 0.1f, 0.55f);

        [Tooltip("Edge width as a multiple of the line's.")]
        [SerializeField] private float edgeScale = 2f;

        [Tooltip("Pulses per second.")]
        [SerializeField] private float pulseRate = 0.8f;

        /// <summary>Just under the aim guide's lines (they float above the discs).</summary>
        private const float Height = 0.009f;
        private const int CircleSegments = 40;

        /// <summary>A line and the dark edge drawn under it.</summary>
        private sealed class Stroke
        {
            public LineRenderer Line;
            public LineRenderer Edge;

            public bool Enabled
            {
                set => Line.enabled = Edge.enabled = value;
            }
        }

        private ShotHintPlanner planner;

        /// <summary>A hint known without planning (a trick shot's solution), shown on the next frame.</summary>
        private ShotHint solved;
        private ShotHint hint;
        private readonly List<Stroke> strokes = new List<Stroke>();
        private readonly List<Vector3> points = new List<Vector3>();
        private Stroke spotRing;
        private Stroke pullLine;
        private Stroke pullDot;
        private Stroke strikerPath;
        private Stroke ghost;
        private Stroke coinPath;

        /// <summary>Paths of the coins that drop; more than this many in one shot are not drawn.</summary>
        private readonly Stroke[] pottedPaths = new Stroke[4];

        public bool IsThinking => planner != null || solved != null;
        public bool IsShowing => hint != null;
        public ShotHint Current => hint;

        /// <summary>The hint is planned and about to be drawn.</summary>
        public event Action<ShotHint> Ready;

        private void Awake()
        {
            spotRing = CreateStroke("Hint Spot", true);
            pullLine = CreateStroke("Hint Pull", false);
            pullDot = CreateStroke("Hint Pull Dot", true);
            strikerPath = CreateStroke("Hint Striker Path", false);
            ghost = CreateStroke("Hint Ghost Striker", true);
            coinPath = CreateStroke("Hint Coin Path", false);
            for (int i = 0; i < pottedPaths.Length; i++) pottedPaths[i] = CreateStroke($"Hint Potted Path {i + 1}", false);
            HideLines();
        }

        private void OnDisable() => Cancel();

        /// <summary>Starts planning a hint for the current player on a copy of the board and match.</summary>
        public void Begin(IMatch game, int seed)
        {
            hint = null;
            HideLines();

            // A one-stroke trick shot starts every attempt from its layout, so its own solution is the hint
            // (shown next frame, like a planned one).
            if (game is TrickShotGame trick && trick.Puzzle.OneStroke && trick.Puzzle.Solution.Count > 0)
            {
                planner = null;
                solved = ShotHint.Trace(runner.Simulation, game, trick.Puzzle.Solution[0]);
                return;
            }

            planner = new ShotHintPlanner(runner.Simulation, game, seed);
        }

        /// <summary>Stops planning and hides the hint.</summary>
        public void Cancel()
        {
            planner = null;
            solved = null;
            hint = null;
            HideLines();
        }

        private void Update()
        {
            if (runner.Simulation == null || runner.IsShotRunning)
            {
                if (planner != null || solved != null || hint != null) Cancel();
                return;
            }

            if (solved != null)
            {
                hint = solved;
                solved = null;
                Ready?.Invoke(hint);
                return;
            }

            if (planner != null)
            {
                if (planner.Step(frameBudgetMs))
                {
                    hint = planner.Result;
                    planner = null;
                    Ready?.Invoke(hint);
                }

                return;
            }

            if (hint != null)
            {
                Draw();
            }
        }

        private void Draw()
        {
            ShotInput shot = hint.Shot;
            BoardSpec spec = runner.Board;
            Vec2 spot = spec.StrikerPosition(shot.Seat, shot.Offset);
            double r = spec.StrikerRadius;
            Vec2 aim = AimMath.DirectionFromAngle(shot.Seat, shot.Angle);
            Vec2 pull = spot - aim * (shot.Power * striker.MaxPull);
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * pulseRate * 2 * Mathf.PI);

            SetCircle(spotRing, spot, r * 1.15, pulse, 0.8f);
            SetPath(pullLine, new[] { spot, pull }, pulse * 0.8f, 1.1f);
            SetCircle(pullDot, pull, r * 0.5, pulse, 1.6f);
            SetPath(strikerPath, hint.StrikerPath, pulse, 1f);

            if (hint.Target >= 0 && hint.StrikerPath.Count > 1)
            {
                SetCircle(ghost, hint.StrikerPath[hint.StrikerPath.Count - 1], r, pulse * 0.8f, 0.8f);
            }
            else
            {
                ghost.Enabled = false;
            }

            // The first coin is drawn with the coins that drop when it is one of them.
            if (hint.Target >= 0 && !hint.TargetPotted) SetPath(coinPath, hint.TargetPath, pulse * 0.5f, 1f);
            else coinPath.Enabled = false;

            for (int i = 0; i < pottedPaths.Length; i++)
            {
                if (i < hint.PottedPaths.Count) SetPath(pottedPaths[i], hint.PottedPaths[i], pulse, 1.3f);
                else pottedPaths[i].Enabled = false;
            }
        }

        private void HideLines()
        {
            foreach (Stroke s in strokes) s.Enabled = false;
        }

        private Stroke CreateStroke(string strokeName, bool loop)
        {
            // Below the aim guide's lines (order 0), each edge below its line.
            var s = new Stroke { Edge = CreateLine(strokeName + " Edge", loop, -2), Line = CreateLine(strokeName, loop, -1) };
            strokes.Add(s);
            return s;
        }

        private LineRenderer CreateLine(string lineName, bool loop, int order)
        {
            var go = new GameObject(lineName);
            go.transform.SetParent(transform, false);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.sharedMaterial = lineMaterial;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.numCapVertices = 4;
            line.numCornerVertices = 2;
            line.alignment = LineAlignment.TransformZ;
            line.loop = loop;
            line.sortingOrder = order;
            go.transform.rotation = Quaternion.Euler(90, 0, 0);
            return line;
        }

        private void SetPath(Stroke s, IReadOnlyList<Vec2> path, float alpha, float widthScale)
        {
            if (path.Count < 2)
            {
                s.Enabled = false;
                return;
            }

            points.Clear();
            foreach (Vec2 p in path) points.Add(board.BoardToWorld(p, Height));
            Apply(s, alpha, widthScale);
        }

        private void SetCircle(Stroke s, Vec2 center, double radius, float alpha, float widthScale)
        {
            points.Clear();
            for (int i = 0; i < CircleSegments; i++)
            {
                Vec2 p = center + Vec2.FromAngle(i * 2 * Math.PI / CircleSegments) * radius;
                points.Add(board.BoardToWorld(p, Height));
            }

            Apply(s, alpha, widthScale);
        }

        private void Apply(Stroke s, float alpha, float widthScale)
        {
            float width = lineWidth * widthScale * board.WorldScale;
            Color c = color;
            c.a *= alpha;
            Color e = edgeColor;
            e.a *= alpha;
            Set(s.Line, c, width);
            Set(s.Edge, e, width * edgeScale);
        }

        private void Set(LineRenderer line, Color c, float width)
        {
            line.enabled = true;
            line.positionCount = points.Count;
            for (int i = 0; i < points.Count; i++) line.SetPosition(i, points[i]);
            line.startColor = line.endColor = c;
            line.widthMultiplier = width;
        }
    }
}
