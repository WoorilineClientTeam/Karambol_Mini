using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Karambol.Game
{
    /// <summary>
    /// Brass caps on the frame's four corners and things on the table round the board (a cup of chai, a powder
    /// shaker), laid out from the board's frame in <see cref="BoardView.Content"/> (metres). They are only for looks:
    /// no colliders, nothing in the simulation. Things on the table stand where the screen shows table: beyond the
    /// far side in a portrait view, beside the board in a landscape one.
    /// </summary>
    public sealed class BoardProps : MonoBehaviour
    {
        /// <summary>Something standing on the table, moved when the screen turns.</summary>
        [Serializable]
        private struct TableProp
        {
            [Tooltip("Its base at y 0, centred.")]
            public GameObject model;

            [Tooltip("Its width along x, in metres.")]
            public float width;

            [Tooltip("Where it stands on a portrait screen (x, z from the board's centre, in metres).")]
            public Vector2 portrait;

            [Tooltip("Where it stands on a landscape screen.")]
            public Vector2 landscape;

            [Tooltip("Turn about the vertical, in degrees.")]
            public float turn;
        }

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

        [Header("On the table")]
        [SerializeField] private TableProp[] tableProps = Array.Empty<TableProp>();

        private Transform[] tableInstances = Array.Empty<Transform>();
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

            tableInstances = new Transform[tableProps.Length];
            for (int i = 0; i < tableProps.Length; i++)
            {
                TableProp prop = tableProps[i];
                if (prop.model == null)
                {
                    continue;
                }

                Mesh mesh = prop.model.GetComponentInChildren<MeshFilter>().sharedMesh;
                Transform item = Instantiate(prop.model, root).transform;
                item.name = prop.model.name;
                item.localScale = Vector3.one * (prop.width / mesh.bounds.size.x);
                item.localRotation = Quaternion.Euler(0, prop.turn, 0);
                tableInstances[i] = item;
            }

            PlaceTableProps();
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
            PlaceTableProps();
        }

        /// <summary>Moves the things on the table to the table the screen shows when the screen turns (or a window is resized).</summary>
        private void PlaceTableProps()
        {
            bool tall = Screen.height > Screen.width;
            if (portrait == tall)
            {
                return;
            }

            portrait = tall;
            for (int i = 0; i < tableInstances.Length && i < tableProps.Length; i++)
            {
                if (tableInstances[i] == null)
                {
                    continue;
                }

                Vector2 at = tall ? tableProps[i].portrait : tableProps[i].landscape;
                tableInstances[i].localPosition = new Vector3(at.x, board.TableTop, at.y);
            }
        }
    }
}
