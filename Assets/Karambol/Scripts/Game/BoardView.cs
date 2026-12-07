using System;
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

        [Tooltip("Coin sets on the looks screen besides the classic one, which is the prefabs' own materials (Cosmetics.Coins).")]
        [SerializeField] private CoinSetArt[] coinSets = Array.Empty<CoinSetArt>();

        [Tooltip("Board finishes with a wood of their own (Cosmetics.Boards): boards baked by Karambol > Bake Board Woods.")]
        [SerializeField] private BoardWoodArt[] boardWoods = Array.Empty<BoardWoodArt>();

        [Tooltip("Striker looks that change its face, not only its colour (Cosmetics.Strikers); the others keep the prefab's face.")]
        [SerializeField] private StrikerFaceArt[] strikerFaces = Array.Empty<StrikerFaceArt>();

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
        private string coinSet = Cosmetics.ClassicCoins;
        private string strikerLook = "";

        // Copies of the prefabs' materials with a look's map: per look and disc kind (a striker look and a coin set
        // may share an id), made once.
        private readonly Dictionary<(string, DiscKind), Material> lookMaterials = new Dictionary<(string, DiscKind), Material>();

        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");

        /// <summary>One coin set's colour maps (made by tools/art/make_coin_maps.py); they share the classic normal map.</summary>
        [Serializable]
        public struct CoinSetArt
        {
            [Tooltip("The set's id in Cosmetics.Coins.")]
            public string id;

            [Tooltip("Colour maps. Left empty, that coin keeps its classic material.")]
            public Texture2D white;
            public Texture2D black;
            public Texture2D queen;

            [Tooltip("Smoothness of the coins given a map here (0 keeps the classic material's).")]
            [Range(0, 1)] public float smoothness;
        }

        /// <summary>One board finish's own surface: its wood with the markings, baked like the usual one.</summary>
        [Serializable]
        public struct BoardWoodArt
        {
            [Tooltip("The finish's id in Cosmetics.Boards.")]
            public string id;

            public Texture2D surface;
        }

        /// <summary>One striker look's face map (made by tools/art/make_striker_faces.py).</summary>
        [Serializable]
        public struct StrikerFaceArt
        {
            [Tooltip("The look's id in Cosmetics.Strikers.")]
            public string id;

            public Texture2D face;

            [Tooltip("Smoothness with this face (0 keeps the prefab material's).")]
            [Range(0, 1)] public float smoothness;
        }

        public SimulationRunner Runner => runner;
        public float WorldScale => worldScale;
        public Transform Content => content;

        /// <summary>Half the width of the board including the frame, in world units.</summary>
        public float OuterHalfSizeWorld => OuterHalfSize * worldScale;

        /// <summary>Half the width of the board including the frame, in metres (in <see cref="Content"/>).</summary>
        public float OuterHalfSize => (float)runner.Board.HalfSize + frameWidth;

        /// <summary>Height of the frame's top above the playing surface, in metres.</summary>
        public float FrameTop => frameHeight;

        /// <summary>Height of the table's top, just below the frame and the pocket cups, in metres.</summary>
        public float TableTop => -frameBelow - 0.001f;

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
            foreach (Material material in lookMaterials.Values) Destroy(material);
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

        private GameObject PrefabOf(DiscKind kind) => kind switch
        {
            DiscKind.White => whitePrefab,
            DiscKind.Black => blackPrefab,
            DiscKind.Queen => queenPrefab,
            _ => strikerPrefab,
        };

        private void AddDiscView(int index, DiscKind kind)
        {
            GameObject prefab = PrefabOf(kind);
            GameObject go = prefab != null ? Instantiate(prefab, discRoot, false) : CreateFallbackDisc(kind);
            go.transform.SetParent(discRoot, false);
            if (!go.TryGetComponent(out DiscView view))
            {
                view = go.AddComponent<DiscView>();
            }

            view.Init(index, kind);
            if (kind == DiscKind.Striker)
            {
                view.BaseTint = StrikerTint == Color.white ? (Color?)null : StrikerTint;
                if (strikerLook.Length > 0) view.SetMaterial(StrikerMaterial(strikerLook));
            }
            else
            {
                // Coins never turn in play, so each is set at its own angle (the golden angle apart): their grain or
                // veins do not all run the same way. The grooves are round, so only the pattern turns.
                go.transform.localRotation = Quaternion.AngleAxis(index * 137.508f, Vector3.up) * go.transform.localRotation;
                if (coinSet != Cosmetics.ClassicCoins) view.SetMaterial(CoinMaterial(coinSet, kind));
            }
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
                usualSurface = surface;
                surfaceMaterialInstance.mainTexture = surface;
                go.GetComponent<MeshRenderer>().sharedMaterial = surfaceMaterialInstance;
                ApplySurfaceTint();
            }
        }

        /// <summary>The striker's look (white for its own colours), applied to it now and whenever it is made again.</summary>
        public Color StrikerTint { get; private set; } = Color.white;

        private Color surfaceTint = Color.white;
        private string boardLook = "";
        private Texture usualSurface;

        /// <summary>
        /// Applies the chosen looks: the striker's (an id in <see cref="Cosmetics.Strikers"/>, its face when it has
        /// one here, and its tint), a coin set (an id in <see cref="Cosmetics.Coins"/>) and a tint for the playing
        /// surface's wood.
        /// </summary>
        public void SetLooks(string strikerId, Color strikerTint, string coinSetId, string boardId, Color boardTint)
        {
            StrikerTint = strikerTint;
            bool coinsChanged = coinSetId != coinSet;
            bool faceChanged = strikerId != strikerLook;
            coinSet = coinSetId;
            strikerLook = strikerId ?? "";
            foreach (DiscView view in views)
            {
                if (view == null) continue;
                if (view.Kind == DiscKind.Striker)
                {
                    view.BaseTint = strikerTint == Color.white ? (Color?)null : strikerTint;
                    if (faceChanged) view.SetMaterial(StrikerMaterial(strikerLook));
                }
                else if (coinsChanged)
                {
                    view.SetMaterial(CoinMaterial(coinSet, view.Kind));
                }
            }

            surfaceTint = boardTint;
            boardLook = boardId ?? "";
            ApplySurfaceTint();
        }

        /// <summary>A board finish's own surface, or null when the finish only tints the usual wood (for the looks screen).</summary>
        public Texture BoardSurface(string boardId)
        {
            int index = Array.FindIndex(boardWoods, w => w.id == boardId);
            return index >= 0 ? boardWoods[index].surface : null;
        }

        /// <summary>A striker look's own face, or null when the look only tints the usual one (for the looks screen).</summary>
        public Texture StrikerFace(string strikerId)
        {
            int index = Array.FindIndex(strikerFaces, f => f.id == strikerId);
            return index >= 0 ? strikerFaces[index].face : null;
        }

        /// <summary>The striker's material for a look: the prefab's own, or a copy of it with the look's face.</summary>
        private Material StrikerMaterial(string strikerId)
        {
            Renderer renderer = strikerPrefab != null ? strikerPrefab.GetComponentInChildren<Renderer>(true) : null;
            Material usual = renderer != null ? renderer.sharedMaterial : null;
            int index = Array.FindIndex(strikerFaces, f => f.id == strikerId);
            if (usual == null || index < 0 || strikerFaces[index].face == null) return usual;

            if (!lookMaterials.TryGetValue((strikerId, DiscKind.Striker), out Material material))
            {
                StrikerFaceArt art = strikerFaces[index];
                material = new Material(usual) { name = $"Striker_{strikerId}" };
                material.SetTexture(BaseMapId, art.face);
                if (art.smoothness > 0) material.SetFloat(SmoothnessId, art.smoothness);
                lookMaterials[(strikerId, DiscKind.Striker)] = material;
            }

            return material;
        }

        /// <summary>The colour map a coin of <paramref name="kind"/> wears in a coin set, for the looks screen.</summary>
        public Texture CoinTexture(string coinSetId, DiscKind kind)
        {
            Material material = CoinMaterial(coinSetId, kind);
            return material != null && material.HasProperty(BaseMapId) ? material.GetTexture(BaseMapId) : null;
        }

        /// <summary>
        /// The material for a coin in a set: the prefab's own for the classic set or a coin the set leaves alone,
        /// otherwise a copy of it with the set's map (made once and shared by every coin of that kind).
        /// </summary>
        private Material CoinMaterial(string coinSetId, DiscKind kind)
        {
            GameObject prefab = PrefabOf(kind);
            Renderer renderer = prefab != null ? prefab.GetComponentInChildren<Renderer>(true) : null;
            Material classic = renderer != null ? renderer.sharedMaterial : null;
            int index = Array.FindIndex(coinSets, s => s.id == coinSetId);
            if (classic == null || index < 0) return classic;

            CoinSetArt art = coinSets[index];
            Texture2D map = kind switch
            {
                DiscKind.White => art.white,
                DiscKind.Black => art.black,
                DiscKind.Queen => art.queen,
                _ => null,
            };
            if (map == null) return classic;

            if (!lookMaterials.TryGetValue((coinSetId, kind), out Material material))
            {
                material = new Material(classic) { name = $"Coin_{coinSetId}_{kind}" };
                material.SetTexture(BaseMapId, map);
                if (art.smoothness > 0) material.SetFloat(SmoothnessId, art.smoothness);
                lookMaterials[(coinSetId, kind)] = material;
            }

            return material;
        }

        private void ApplySurfaceTint()
        {
            if (surfaceMaterialInstance == null) return;
            Texture wood = BoardSurface(boardLook);
            surfaceMaterialInstance.mainTexture = wood != null ? wood : usualSurface;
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
            float y = TableTop;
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
