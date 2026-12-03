using System.Collections.Generic;
using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Builds the board (playing surface with real pocket holes, a net-lined cup under each, and a one-piece
    /// mitred frame) from the runner's <see cref="BoardSpec"/> and keeps one <see cref="DiscView"/> per simulated
    /// disc in step with the simulation. Only the look: the game's own physics uses the spec.
    /// <para>
    /// Board metres map to the "Content" child as (x, 0, y), scaled by <see cref="worldScale"/>, so the
    /// surface lies on the local XZ plane with seat 0 at -Z.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class BoardView : MonoBehaviour
    {
        [SerializeField] private SimulationRunner runner;

        [Tooltip("World units per board metre. Above 1 keeps the board at a size that suits the default camera and shadow settings.")]
        [SerializeField] private float worldScale = 10f;

        [Header("Board")]
        [Tooltip("Board markings baked in the editor (Karambol > Bake Board Texture). Without it the texture is drawn at start-up, which takes seconds.")]
        [SerializeField] private Texture2D bakedSurface;
        [SerializeField] private int surfaceResolution = 1024;
        [SerializeField] private Material surfaceMaterial;
        [SerializeField] private Material frameMaterial;

        [Tooltip("Wood for the frame bars, grain along the width (about 4:1). Without it the wood is drawn from noise.")]
        [SerializeField] private Texture2D frameWood;
        [SerializeField] private float frameWidth = 0.06f;
        [SerializeField] private float frameHeight = 0.02f;

        [Tooltip("How far the frame's outer side reaches below the surface (to the table).")]
        [SerializeField] private float frameBelow = 0.03f;

        [Tooltip("Depth of the cup under each pocket hole (metres); the table is just below it.")]
        [SerializeField] private float pocketCupDepth = 0.026f;

        [Header("Table under the board")]
        [Tooltip("Left empty, there is no table: the board floats over the camera's background.")]
        [SerializeField] private Material tableMaterial;

        [Tooltip("Width of the (square) table in board metres.")]
        [SerializeField] private float tableSize = 6f;

        [Tooltip("Board metres one repeat of the table texture covers.")]
        [SerializeField] private float tableTile = 0.6f;

        [Header("Discs (authored in metres, origin at the bottom centre)")]
        [SerializeField] private GameObject whitePrefab;
        [SerializeField] private GameObject blackPrefab;
        [SerializeField] private GameObject queenPrefab;
        [SerializeField] private GameObject strikerPrefab;

        [Tooltip("How far a pocketed disc sinks below the surface before it hides (metres).")]
        [SerializeField] private float pocketDepth = 0.02f;

        [Tooltip("Width of the soft shadow round each disc's foot, as a multiple of the disc's diameter.")]
        [SerializeField] private float contactShadowSpread = 1.3f;

        private readonly List<DiscView> views = new List<DiscView>();
        private readonly List<bool> wasOnBoard = new List<bool>();
        private Transform content;
        private Transform discRoot;
        private Texture2D surfaceTexture;
        private Material surfaceMaterialInstance;
        private Texture2D frameTexture;
        private Material frameMaterialInstance;
        private Texture2D netTexture;
        private Material pocketMaterialInstance;
        private Texture2D contactShadowTexture;
        private Material contactShadowMaterial;
        private Mesh contactShadowQuad;
        private float contactShadowStrength = 0.45f;
        private int builtLayoutVersion = -1;

        public SimulationRunner Runner => runner;
        public float WorldScale => worldScale;
        public Transform Content => content;

        /// <summary>Half the width of the board including the frame, in world units.</summary>
        public float OuterHalfSizeWorld => ((float)runner.Board.HalfSize + frameWidth) * worldScale;

        public bool TryGetView(int index, out DiscView view)
        {
            view = index >= 0 && index < views.Count ? views[index] : null;
            return view != null;
        }

        public Vector3 BoardToWorld(Vec2 p, float height = 0) => content.TransformPoint(new Vector3((float)p.X, height, (float)p.Y));

        public Vec2 WorldToBoard(Vector3 world)
        {
            Vector3 local = content.InverseTransformPoint(world);
            return new Vec2(local.x, local.z);
        }

        /// <summary>Board point under a screen position, on the playing surface plane.</summary>
        public bool TryScreenToBoard(Camera cam, Vector2 screenPosition, out Vec2 point)
        {
            var plane = new Plane(content.up, content.position);
            Ray ray = cam.ScreenPointToRay(screenPosition);
            if (plane.Raycast(ray, out float distance))
            {
                point = WorldToBoard(ray.GetPoint(distance));
                return true;
            }

            point = Vec2.Zero;
            return false;
        }

        private void Awake()
        {
            content = new GameObject("Content").transform;
            content.SetParent(transform, false);
            content.localScale = Vector3.one * worldScale;

            BuildSurface();
            BuildPockets();
            BuildFrame();
            BuildTable();

            discRoot = new GameObject("Discs").transform;
            discRoot.SetParent(content, false);
        }

        private void OnDestroy()
        {
            if (surfaceTexture != null) Destroy(surfaceTexture);
            if (surfaceMaterialInstance != null) Destroy(surfaceMaterialInstance);
            if (frameTexture != null) Destroy(frameTexture);
            if (frameMaterialInstance != null) Destroy(frameMaterialInstance);
            if (netTexture != null) Destroy(netTexture);
            if (pocketMaterialInstance != null) Destroy(pocketMaterialInstance);
            if (contactShadowTexture != null) Destroy(contactShadowTexture);
            if (contactShadowMaterial != null) Destroy(contactShadowMaterial);
            if (contactShadowQuad != null) Destroy(contactShadowQuad);
        }

        /// <summary>
        /// How dark the soft shadow at each disc's foot is (0 to 1). Set per quality level: darker where the real
        /// shadows are coarse and there is no ambient occlusion.
        /// </summary>
        public void SetContactShadowStrength(float strength)
        {
            contactShadowStrength = Mathf.Clamp01(strength);
            if (contactShadowMaterial != null) contactShadowMaterial.color = new Color(0, 0, 0, contactShadowStrength);
        }

        private void LateUpdate()
        {
            CarromSimulation sim = runner.Simulation;
            if (sim == null)
            {
                return;
            }

            if (builtLayoutVersion != runner.LayoutVersion)
            {
                ClearDiscViews();
                builtLayoutVersion = runner.LayoutVersion;
            }

            while (views.Count < sim.DiscCount)
            {
                AddDiscView(views.Count, sim[views.Count].Kind);
            }

            BoardSpec board = runner.Board;
            for (int i = 0; i < sim.DiscCount; i++)
            {
                Disc disc = sim[i];
                DiscView view = views[i];
                view.PlaybackScale = runner.TimeScale;   // a coin drops in slow motion with the shot

                if (disc.IsOnBoard)
                {
                    Vec2 p = runner.GetDisplayPosition(i);
                    view.Show(new Vector3((float)p.X, 0, (float)p.Y));
                    wasOnBoard[i] = true;
                }
                else if (wasOnBoard[i])
                {
                    wasOnBoard[i] = false;
                    Vec2 hole = board.PocketCenter(disc.PocketIndex);
                    view.BeginPocket(
                        new Vector3((float)disc.Position.X, 0, (float)disc.Position.Y),
                        new Vector3((float)hole.X, 0, (float)hole.Y),
                        pocketDepth);
                }
                else if (!view.IsPocketing && view.gameObject.activeSelf)
                {
                    view.Hide();
                }
            }
        }

        private void ClearDiscViews()
        {
            foreach (DiscView view in views)
            {
                if (view != null) Destroy(view.gameObject);
            }

            views.Clear();
            wasOnBoard.Clear();
        }

        private void AddDiscView(int index, DiscKind kind)
        {
            GameObject prefab = kind switch
            {
                DiscKind.White => whitePrefab,
                DiscKind.Black => blackPrefab,
                DiscKind.Queen => queenPrefab,
                _ => strikerPrefab,
            };

            GameObject go = prefab != null ? Instantiate(prefab, discRoot, false) : CreateFallbackDisc(kind);
            go.transform.SetParent(discRoot, false);
            if (!go.TryGetComponent(out DiscView view))
            {
                view = go.AddComponent<DiscView>();
            }

            view.Init(index, kind);
            if (kind == DiscKind.Striker) view.BaseTint = StrikerTint == Color.white ? (Color?)null : StrikerTint;
            AttachContactShadow(view, kind);
            views.Add(view);
            wasOnBoard.Add(false);
        }

        /// <summary>A soft round shadow under the disc, shared texture and material for all of them.</summary>
        private void AttachContactShadow(DiscView view, DiscKind kind)
        {
            if (contactShadowMaterial == null)
            {
                Shader shader = Shader.Find("Sprites/Default");
                if (shader == null) return;
                contactShadowTexture = ProceduralArt.ContactShadowTexture(64);
                contactShadowQuad = ProceduralArt.FlatQuad("Contact Shadow");
                contactShadowMaterial = new Material(shader) { name = "Contact Shadow", mainTexture = contactShadowTexture };
                SetContactShadowStrength(contactShadowStrength);
            }

            BoardSpec board = runner.Board;
            float diameter = (float)(kind == DiscKind.Striker ? board.StrikerRadius : board.CoinRadius) * 2;
            view.AttachContactShadow(contactShadowQuad, contactShadowMaterial, diameter * contactShadowSpread);
        }

        /// <summary>Plain cylinder sized from the spec, for when no prefab is assigned.</summary>
        private GameObject CreateFallbackDisc(DiscKind kind)
        {
            BoardSpec board = runner.Board;
            bool striker = kind == DiscKind.Striker;
            float diameter = (float)(striker ? board.StrikerRadius : board.CoinRadius) * 2;
            float thickness = striker ? 0.0065f : 0.008f;

            // A mesh-only object, not GameObject.CreatePrimitive: the game has its own physics and the project's
            // physics SDK is set to None (no PhysX in the build), so a collider would only be dead weight.
            var root = new GameObject(kind.ToString());
            var mesh = new GameObject("Mesh", typeof(MeshFilter), typeof(MeshRenderer));
            mesh.transform.SetParent(root.transform, false);
            mesh.GetComponent<MeshFilter>().sharedMesh = ProceduralArt.DiscMesh(diameter * 0.5f, thickness, thickness * 0.2f, 40, "Fallback Disc");
            mesh.GetComponent<MeshRenderer>().sharedMaterial = surfaceMaterial;
            return root;
        }

        private void BuildSurface()
        {
            BoardSpec board = runner.Board;
            float h = (float)board.HalfSize;

            // The surface has a real hole at each pocket (the painted dark ring round it becomes the hole's rim).
            Mesh mesh = ProceduralArt.BoardSurfaceMesh(h, (float)board.PocketRadius, 48, "Board Surface");

            var go = new GameObject("Surface", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(content, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;

            Texture surface = bakedSurface;
            if (surface == null)
            {
                Debug.LogWarning("BoardView: no baked board texture, drawing one now (slow). Use Karambol > Bake Board Texture.");
                surfaceTexture = BoardSurfaceTexture.Create(board, surfaceResolution);
                surface = surfaceTexture;
            }

            if (surfaceMaterial != null)
            {
                surfaceMaterialInstance = new Material(surfaceMaterial) { name = surfaceMaterial.name + " (board)" };
                surfaceMaterialInstance.mainTexture = surface;
                go.GetComponent<MeshRenderer>().sharedMaterial = surfaceMaterialInstance;
                ApplySurfaceTint();
            }
        }

        /// <summary>The striker's look (white for its own colours), applied to it now and whenever it is made again.</summary>
        public Color StrikerTint { get; private set; } = Color.white;

        private Color surfaceTint = Color.white;

        /// <summary>Applies the chosen looks: a tint for the striker and one for the playing surface's wood.</summary>
        public void SetLooks(Color strikerTint, Color boardTint)
        {
            StrikerTint = strikerTint;
            foreach (DiscView view in views)
            {
                if (view != null && view.Kind == DiscKind.Striker) view.BaseTint = strikerTint == Color.white ? (Color?)null : strikerTint;
            }

            surfaceTint = boardTint;
            ApplySurfaceTint();
        }

        private void ApplySurfaceTint()
        {
            if (surfaceMaterialInstance == null) return;
            if (surfaceMaterialInstance.HasProperty("_BaseColor")) surfaceMaterialInstance.SetColor("_BaseColor", surfaceTint);
            else surfaceMaterialInstance.color = surfaceTint;
        }

        /// <summary>A cup under each pocket hole, lined with a dark net, so a coin drops into something.</summary>
        private void BuildPockets()
        {
            BoardSpec board = runner.Board;
            if (surfaceMaterial == null)
            {
                return;
            }

            netTexture = ProceduralArt.NetTexture(256, 6);
            pocketMaterialInstance = new Material(surfaceMaterial) { name = "Pocket" };
            pocketMaterialInstance.mainTexture = netTexture;
            pocketMaterialInstance.color = Color.white;
            if (pocketMaterialInstance.HasProperty("_Smoothness")) pocketMaterialInstance.SetFloat("_Smoothness", 0.1f);

            Mesh cup = ProceduralArt.PocketCupMesh((float)board.PocketRadius, pocketCupDepth, 40, 6, "Pocket Cup");
            var pockets = new GameObject("Pockets").transform;
            pockets.SetParent(content, false);
            for (int k = 0; k < BoardSpec.PocketCount; k++)
            {
                Vec2 c = board.PocketCenter(k);
                var go = new GameObject("Pocket " + k, typeof(MeshFilter), typeof(MeshRenderer));
                go.transform.SetParent(pockets, false);
                go.transform.localPosition = new Vector3((float)c.X, 0, (float)c.Y);
                go.GetComponent<MeshFilter>().sharedMesh = cup;
                MeshRenderer renderer = go.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = pocketMaterialInstance;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        private void BuildFrame()
        {
            float h = (float)runner.Board.HalfSize;

            var frame = new GameObject("Frame", typeof(MeshFilter), typeof(MeshRenderer));
            frame.transform.SetParent(content, false);

            if (frameMaterial != null)
            {
                Texture wood = frameWood;
                if (wood == null)
                {
                    frameTexture = ProceduralArt.WoodTexture(512, 128, new Color32(120, 72, 40, 255), new Color32(70, 38, 20, 255), 23);
                    wood = frameTexture;
                }

                frameMaterialInstance = new Material(frameMaterial) { name = frameMaterial.name + " (board)" };
                frameMaterialInstance.mainTexture = wood;
            }

            // One piece, mitred at the corners, its top rounded at the cushion and more fully at the outer edge.
            frame.GetComponent<MeshFilter>().sharedMesh = ProceduralArt.FrameMesh(h, frameWidth, frameHeight, frameBelow, 0.004f, 0.012f, "Board Frame");
            MeshRenderer renderer = frame.GetComponent<MeshRenderer>();
            if (frameMaterialInstance != null)
            {
                renderer.sharedMaterial = frameMaterialInstance;
            }

            // The frame's shadow on the surface showed jagged edges at mobile shadow resolutions and adds little.
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>A large flat table just under the frame, its texture repeating every <see cref="tableTile"/> metres.</summary>
        private void BuildTable()
        {
            if (tableMaterial == null)
            {
                return;
            }

            float h = tableSize * 0.5f;
            float y = -frameBelow - 0.001f;          // just below the frame and the pocket cups
            float repeats = tableSize / Mathf.Max(0.01f, tableTile);
            var mesh = new Mesh { name = "Table" };
            mesh.vertices = new[] { new Vector3(-h, y, -h), new Vector3(-h, y, h), new Vector3(h, y, h), new Vector3(h, y, -h) };
            mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(0, repeats), new Vector2(repeats, repeats), new Vector2(repeats, 0) };
            mesh.tangents = new[] { new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1) };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();

            var go = new GameObject("Table", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(content, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = tableMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

    }
}
