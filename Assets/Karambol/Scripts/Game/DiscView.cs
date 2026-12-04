using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Draws one disc. <see cref="BoardView"/> moves it each frame; when the disc is pocketed it slides into
    /// the hole and sinks below the surface, then hides. A soft round shadow at its foot (when attached) makes it
    /// sit on the board where the real shadow is too fine for the shadow map (phones).
    /// </summary>
    public sealed class DiscView : MonoBehaviour
    {
        private const float PocketDuration = 0.18f;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private Vector3 pocketFrom;
        private Vector3 pocketTo;
        private float pocketTime = -1;
        private float sinkDepth;
        private Renderer[] renderers;
        private MaterialPropertyBlock tintBlock;
        private bool tinted;
        private Renderer contactShadow;

        public int Index { get; private set; }
        public DiscKind Kind { get; private set; }
        public bool IsPocketing => pocketTime >= 0;

        /// <summary>Playback speed of the shot (slow motion below 1): the drop into the pocket keeps pace.</summary>
        public float PlaybackScale { get; set; } = 1;

        public void Init(int index, DiscKind kind)
        {
            Index = index;
            Kind = kind;
            name = $"{kind} {index}";
            renderers = GetComponentsInChildren<Renderer>(true);
        }

        /// <summary>
        /// Puts a soft round shadow <paramref name="size"/> wide (board metres) just above the surface under the
        /// disc. Added after <see cref="Init"/>, so tinting leaves it alone.
        /// </summary>
        public void AttachContactShadow(Mesh quad, Material material, float size)
        {
            var go = new GameObject("Contact Shadow", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0, 0.0003f, 0);
            go.transform.localScale = new Vector3(size, 1, size);
            go.GetComponent<MeshFilter>().sharedMesh = quad;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            contactShadow = r;
        }

        /// <summary>Puts <paramref name="material"/> on the disc's own renderers (a coin set); tints stay as they are.</summary>
        public void SetMaterial(Material material)
        {
            if (renderers == null || material == null) return;
            foreach (Renderer r in renderers)
            {
                if (r != null) r.sharedMaterial = material;
            }
        }

        /// <summary>A colour the disc wears when no other tint is asked for (a striker look); null for none.</summary>
        public Color? BaseTint
        {
            get => baseTint;
            set { baseTint = value; SetTint(null); }
        }

        private Color? baseTint;

        /// <summary>Tints the disc (e.g. red for a blocked spot); null goes back to its <see cref="BaseTint"/>, if any.</summary>
        public void SetTint(Color? color)
        {
            color ??= baseTint;
            if (renderers == null || (!tinted && !color.HasValue))
            {
                return;
            }

            tintBlock ??= new MaterialPropertyBlock();
            foreach (Renderer r in renderers)
            {
                if (color.HasValue)
                {
                    r.GetPropertyBlock(tintBlock);
                    tintBlock.SetColor(BaseColorId, color.Value);
                    r.SetPropertyBlock(tintBlock);
                }
                else
                {
                    r.SetPropertyBlock(null);
                }
            }

            tinted = color.HasValue;
        }

        public void Show(Vector3 position)
        {
            pocketTime = -1;
            transform.localPosition = position;
            if (contactShadow != null && !contactShadow.enabled) contactShadow.enabled = true;
            if (!gameObject.activeSelf)
            {
                gameObject.SetActive(true);
            }
        }

        public void Hide()
        {
            pocketTime = -1;
            gameObject.SetActive(false);
        }

        /// <param name="from">Where the disc crossed into the pocket.</param>
        /// <param name="pocketCenter">Centre of the hole, at surface height.</param>
        /// <param name="depth">How far below the surface it ends up.</param>
        public void BeginPocket(Vector3 from, Vector3 pocketCenter, float depth)
        {
            gameObject.SetActive(true);
            pocketFrom = from;
            pocketTo = pocketCenter;
            sinkDepth = depth;
            pocketTime = 0;
            transform.localPosition = from;
            if (contactShadow != null) contactShadow.enabled = false;   // off the surface now
        }

        private void Update()
        {
            if (pocketTime < 0)
            {
                return;
            }

            pocketTime += Time.deltaTime * PlaybackScale;
            float t = Mathf.Clamp01(pocketTime / PocketDuration);
            float slide = 1 - (1 - t) * (1 - t);
            Vector3 p = Vector3.Lerp(pocketFrom, pocketTo, slide);
            p.y = pocketFrom.y - sinkDepth * t * t;
            transform.localPosition = p;

            if (t >= 1)
            {
                Hide();
            }
        }
    }
}
