using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Draws one disc. <see cref="BoardView"/> moves it each frame; when the disc is pocketed it slides into
    /// the hole and sinks below the surface, then hides.
    /// </summary>
    public sealed class DiscView : MonoBehaviour
    {
        private const float PocketDuration = 0.18f;

        private Vector3 pocketFrom;
        private Vector3 pocketTo;
        private float pocketTime = -1;
        private float sinkDepth;

        public int Index { get; private set; }
        public DiscKind Kind { get; private set; }
        public bool IsPocketing => pocketTime >= 0;

        public void Init(int index, DiscKind kind)
        {
            Index = index;
            Kind = kind;
            name = $"{kind} {index}";
        }

        public void Show(Vector3 position)
        {
            pocketTime = -1;
            transform.localPosition = position;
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
        }

        private void Update()
        {
            if (pocketTime < 0)
            {
                return;
            }

            pocketTime += Time.deltaTime;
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
