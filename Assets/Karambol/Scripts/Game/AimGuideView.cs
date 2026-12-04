using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Draws the aim while the player pulls back: the pull itself (coloured by power), the line to the first
    /// hit, a ghost striker where it touches, and short lines for where the hit disc and the striker go next.
    /// </summary>
    public sealed class AimGuideView : MonoBehaviour
    {
        [SerializeField] private BoardView board;
        [SerializeField] private Material lineMaterial;

        [Tooltip("Line width in board metres.")]
        [SerializeField] private float lineWidth = 0.0022f;

        [Tooltip("Length of the after-hit direction lines, in board metres.")]
        [SerializeField] private float followLength = 0.09f;

        [SerializeField] private Color aimColor = new Color(1f, 1f, 1f, 0.95f);
        [SerializeField] private Color targetColor = new Color(1f, 0.72f, 0f, 1f);
        [SerializeField] private Color strikerAfterColor = new Color(0.15f, 0.55f, 1f, 0.95f);
        [SerializeField] private Color weakColor = new Color(0.15f, 0.75f, 0.25f, 1f);
        [SerializeField] private Color strongColor = new Color(0.95f, 0.15f, 0.1f, 1f);
        [SerializeField] private Color blockedColor = new Color(1f, 0.25f, 0.25f, 0.6f);

        [Tooltip("Glow ring under the striker that brightens, widens and warms with the pull (a soft white ring on " +
                 "transparent, about 70% of its width across). Left out when empty.")]
        [SerializeField] private Material chargeMaterial;

        private Renderer charge;
        private static readonly Color ChargeWarm = new Color(1f, 0.8f, 0.3f);

        /// <summary>Lines float just above the discs (8 mm thick) so coins never hide them.</summary>
        private const float Height = 0.0095f;
        private const int CircleSegments = 40;

        /// <summary>Off: only the pull is drawn, not where the first hit sends things (a harder way to play).</summary>
        public bool ShowPrediction { get; set; } = true;

        /// <summary>Multiplies every line's width (the aim line width setting: thinner or thicker lines).</summary>
        public float WidthScale { get; set; } = 1f;

        private LineRenderer pullLine;
        private LineRenderer aimLine;
        private LineRenderer ghost;
        private LineRenderer targetLine;
        private LineRenderer strikerAfterLine;

        private void Awake()
        {
            pullLine = CreateLine("Pull");
            aimLine = CreateLine("Aim");
            ghost = CreateLine("Ghost Striker");
            ghost.loop = true;
            targetLine = CreateLine("Target Direction");
            strikerAfterLine = CreateLine("Striker After");
            if (chargeMaterial != null) charge = CreateCharge();
            Hide();
        }

        public void Hide()
        {
            if (pullLine == null)
            {
                return;
            }

            if (charge != null) charge.enabled = false;

            pullLine.enabled = false;
            aimLine.enabled = false;
            ghost.enabled = false;
            targetLine.enabled = false;
            strikerAfterLine.enabled = false;
        }

        /// <param name="striker">Striker centre.</param>
        /// <param name="pullPoint">Where the pointer is (behind the striker).</param>
        /// <param name="power">0 to 1.</param>
        /// <param name="canShoot">False draws the pull in the blocked colour and leaves out the guide.</param>
        public void Show(Vec2 striker, double strikerRadius, Vec2 pullPoint, double power, AimPrediction prediction, Vec2 targetPosition, bool canShoot)
        {
            Color pullColor = canShoot ? Color.Lerp(weakColor, strongColor, (float)power) : blockedColor;
            SetSegment(pullLine, striker, pullPoint, pullColor, 1.6f);
            ShowCharge(striker, strikerRadius, (float)power, canShoot);

            if (!canShoot || !ShowPrediction || prediction.Kind == AimHitKind.None)
            {
                aimLine.enabled = false;
                ghost.enabled = false;
                targetLine.enabled = false;
                strikerAfterLine.enabled = false;
                return;
            }

            SetSegment(aimLine, striker, prediction.Contact, aimColor, 1f);
            SetCircle(ghost, prediction.Contact, strikerRadius, aimColor);

            if (prediction.Kind == AimHitKind.Disc)
            {
                SetSegment(targetLine, targetPosition, targetPosition + prediction.TargetDirection * followLength, targetColor, 1.2f);
            }
            else
            {
                targetLine.enabled = false;
            }

            if (prediction.StrikerDirection != Vec2.Zero)
            {
                SetSegment(strikerAfterLine, prediction.Contact, prediction.Contact + prediction.StrikerDirection * (followLength * 0.6), strikerAfterColor, 0.8f);
            }
            else
            {
                strikerAfterLine.enabled = false;
            }
        }

        /// <summary>
        /// The charge ring: from a faint white ring just round the striker to a bright, wider one, warming to gold and
        /// then to the strong colour near full power; at full power it throbs.
        /// </summary>
        private void ShowCharge(Vec2 striker, double strikerRadius, float power, bool canShoot)
        {
            if (charge == null)
            {
                return;
            }

            if (!canShoot)
            {
                charge.enabled = false;
                return;
            }

            float across = (float)(2 * strikerRadius) * (1.3f + 0.4f * power) / 0.7f * board.WorldScale;
            charge.transform.position = board.BoardToWorld(striker, 0.0009f);
            charge.transform.localScale = new Vector3(across, 1, across);
            Color c = power < 0.85f
                ? Color.Lerp(Color.white, ChargeWarm, power / 0.85f)
                : Color.Lerp(ChargeWarm, strongColor, (power - 0.85f) / 0.15f);
            float alpha = 0.18f + 0.6f * power;
            if (power >= 0.99f) alpha *= 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 18f);
            c.a = alpha;
            charge.sharedMaterial.color = c;   // its own copy, made with it
            charge.enabled = true;
        }

        private Renderer CreateCharge()
        {
            // A mesh-only quad, not GameObject.CreatePrimitive: the build has no PhysX (the game has its own
            // physics), so the primitive's collider could not be added and logged an error on every start.
            var go = new GameObject("Charge Ring", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            go.transform.rotation = Quaternion.identity;   // the quad already lies flat, facing up
            go.GetComponent<MeshFilter>().sharedMesh = ProceduralArt.FlatQuad("Charge Ring");
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = new Material(chargeMaterial);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
            return renderer;
        }

        private LineRenderer CreateLine(string lineName)
        {
            var go = new GameObject(lineName);
            go.transform.SetParent(transform, false);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.sharedMaterial = lineMaterial;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.numCapVertices = 4;
            line.alignment = LineAlignment.TransformZ;
            go.transform.rotation = Quaternion.Euler(90, 0, 0);
            return line;
        }

        private void SetSegment(LineRenderer line, Vec2 from, Vec2 to, Color color, float widthScale)
        {
            line.enabled = true;
            line.positionCount = 2;
            line.SetPosition(0, board.BoardToWorld(from, Height));
            line.SetPosition(1, board.BoardToWorld(to, Height));
            line.startColor = line.endColor = color;
            line.widthMultiplier = lineWidth * widthScale * WidthScale * board.WorldScale;
        }

        private void SetCircle(LineRenderer line, Vec2 center, double radius, Color color)
        {
            line.enabled = true;
            line.positionCount = CircleSegments;
            for (int i = 0; i < CircleSegments; i++)
            {
                Vec2 p = center + Vec2.FromAngle(i * 2 * System.Math.PI / CircleSegments) * radius;
                line.SetPosition(i, board.BoardToWorld(p, Height));
            }

            line.startColor = line.endColor = color;
            line.widthMultiplier = lineWidth * 0.8f * WidthScale * board.WorldScale;
        }
    }
}
