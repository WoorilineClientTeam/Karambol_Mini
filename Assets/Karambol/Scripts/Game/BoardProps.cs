using UnityEngine;
using UnityEngine.Rendering;

namespace Karambol.Game
{
    /// <summary>
    /// Brass caps on the frame's four corners and a cup of chai on the table, laid out from the board's frame in
    /// <see cref="BoardView.Content"/> (metres). They are only for looks: no colliders, nothing in the simulation.
    /// The cup stands where the screen shows table: beyond the far side in a portrait view, beside the board in a
    /// landscape one.
    /// </summary>
    public sealed class BoardProps : MonoBehaviour
    {
        [SerializeField] private BoardView board;

        [Header("Corner caps")]
        [Tooltip("An L-shaped cap: its outer corner toward +x +z, its base at y 0, centred on its square footprint.")]
        [SerializeField] private GameObject cornerCap;

        [Tooltip("Side of a cap's square footprint, in metres.")]
        [SerializeField] private float cornerSize = 0.13f;

        [Tooltip("How much of a cap's height sits below the frame's top, wrapping the frame's corner.")]
        [SerializeField, Range(0, 1)] private float cornerSink = 0.4f;

        [Tooltip("How far a cap reaches past the frame's outer sides, in metres.")]
        [SerializeField] private float cornerOverhang = 0.002f;

        [Header("Cup")]
        [Tooltip("A cup on its coaster, its base at y 0, centred.")]
        [SerializeField] private GameObject cup;

        [Tooltip("Width of the cup's coaster, in metres.")]
        [SerializeField] private float cupSize = 0.10f;

        [Tooltip("Where the cup stands on a portrait screen (x, z from the board's centre, in metres): beyond the far side.")]
        [SerializeField] private Vector2 cupPortrait = new Vector2(0.27f, 0.55f);

        [Tooltip("Where the cup stands on a landscape screen: right of the board.")]
        [SerializeField] private Vector2 cupLandscape = new Vector2(0.56f, 0.23f);

        [SerializeField] private float cupTurn = 35f;

        private Transform cupInstance;
        private bool? portrait;

        private void Start()
        {
            if (board == null || board.Content == null)
            {
                return;
            }

            var root = new GameObject("Props").transform;
            root.SetParent(board.Content, false);

            if (cornerCap != null)
            {
                float half = board.OuterHalfSize;
                Mesh mesh = cornerCap.GetComponentInChildren<MeshFilter>().sharedMesh;
                float scale = cornerSize / mesh.bounds.size.x;
                float y = board.FrameTop - mesh.bounds.size.y * scale * cornerSink;
                float at = half - cornerSize * 0.5f + cornerOverhang;
                // The model's outer corner points to +x +z; turn it to each corner of the frame.
                PlaceCap(root, scale, new Vector3(at, y, at), 0);
                PlaceCap(root, scale, new Vector3(at, y, -at), 90);
                PlaceCap(root, scale, new Vector3(-at, y, -at), 180);
                PlaceCap(root, scale, new Vector3(-at, y, at), 270);
            }

            if (cup != null)
            {
                Mesh mesh = cup.GetComponentInChildren<MeshFilter>().sharedMesh;
                cupInstance = Instantiate(cup, root).transform;
                cupInstance.name = "Chai Cup";
                cupInstance.localScale = Vector3.one * (cupSize / mesh.bounds.size.x);
                cupInstance.localRotation = Quaternion.Euler(0, cupTurn, 0);
                PlaceCup();
            }
        }

        private void PlaceCap(Transform root, float scale, Vector3 position, float turn)
        {
            Transform cap = Instantiate(cornerCap, root).transform;
            cap.name = "Corner Cap";
            cap.localScale = Vector3.one * scale;
            cap.localRotation = Quaternion.Euler(0, turn, 0);
            cap.localPosition = position;
            // Like the frame: a shadow this close to the surface shows jagged edges at mobile shadow resolutions.
            foreach (Renderer r in cap.GetComponentsInChildren<Renderer>())
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        private void LateUpdate()
        {
            PlaceCup();
        }

        /// <summary>Moves the cup to the table the screen shows when the screen turns (or a window is resized).</summary>
        private void PlaceCup()
        {
            if (cupInstance == null)
            {
                return;
            }

            bool tall = Screen.height > Screen.width;
            if (portrait == tall)
            {
                return;
            }

            portrait = tall;
            Vector2 at = tall ? cupPortrait : cupLandscape;
            cupInstance.localPosition = new Vector3(at.x, board.TableTop, at.y);
        }
    }
}
