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

        /// <summary>Lines float just above the discs (8 mm thick) so coins never hide them.</summary>
        private const float Height = 0.0095f;
        private const int CircleSegments = 40;

        /// <summary>Off: only the pull is drawn, not where the first hit sends things (a harder way to play).</summary>
        public bool ShowPrediction { get; set; } = true;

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
            Hide();
        }

        public void Hide()
        {
            if (pullLine == null)
            {
                return;
            }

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
            line.widthMultiplier = lineWidth * widthScale * board.WorldScale;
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
            line.widthMultiplier = lineWidth * 0.8f * board.WorldScale;
        }
    }
}
