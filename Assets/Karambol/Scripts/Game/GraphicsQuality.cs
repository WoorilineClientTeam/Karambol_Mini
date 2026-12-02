using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Karambol.Game
{
    /// <summary>
    /// Picks the quality level for the platform (Mobile or PC, High or Low; the levels themselves are URP assets
    /// in Assets/Karambol/Settings) and dresses the scene to match: the post-processing profile, whether the
    /// camera runs post-processing at all, and the resolution of the reflection probe the shiny pieces and board
    /// reflect (rendered once the board is built; off when it is 0).
    /// <para>
    /// The scene is lit by its sky, a room photographed all round (an HDRI, never seen: the camera looks down at
    /// the table): its ambient light is worked out from the sky at start (the scene keeps no baked lighting
    /// data), and the probe sees the room above the board.
    /// </para>
    /// </summary>
    public sealed class GraphicsQuality : MonoBehaviour
    {
        [System.Serializable]
        public sealed class Tier
        {
            public UniversalRenderPipelineAsset pipeline;

            [Tooltip("Empty: no post-processing at this level.")]
            public VolumeProfile post;

            [Tooltip("Cube map size for the reflection probe; 0 turns it off.")]
            public int reflectionResolution;

            [Tooltip("Darkness of the soft shadow at each disc's foot (0 to 1): lighter where ambient occlusion already shades the contact.")]
            [Range(0, 1)] public float contactShadow = 0.45f;

            [Tooltip("Largest blur of the focus pull in a highlight's close-up (Gaussian, 0.5 to 1.5); 0: none.")]
            [Range(0, 1.5f)] public float shotFocusBlur;
        }

        [SerializeField] private Tier[] tiers;
        [SerializeField] private Volume volume;
        [SerializeField] private ReflectionProbe reflectionProbe;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private BoardView boardView;
        [SerializeField] private ShotDirector shotDirector;

        private Coroutine probeRender;

        /// <summary>The quality level now in use, by name ("PC High", "Mobile Low"…).</summary>
        public string CurrentLevel => QualitySettings.names[QualitySettings.GetQualityLevel()];

        /// <summary>Chooses the High or Low level for this platform and applies it.</summary>
        public void SetHigh(bool high)
        {
#if UNITY_ANDROID || UNITY_IOS
            string level = high ? "Mobile High" : "Mobile Low";
#else
            string level = high ? "PC High" : "PC Low";
#endif
            int index = System.Array.IndexOf(QualitySettings.names, level);
            if (index >= 0 && index != QualitySettings.GetQualityLevel())
            {
                QualitySettings.SetQualityLevel(index, true);
            }

            Apply();
        }

        /// <summary>Matches post-processing and reflections to the render pipeline asset now in use.</summary>
        public void Apply()
        {
            Tier tier = null;
            RenderPipelineAsset current = QualitySettings.renderPipeline != null ? QualitySettings.renderPipeline : GraphicsSettings.defaultRenderPipeline;
            if (tiers != null)
            {
                foreach (Tier t in tiers)
                {
                    if (t != null && t.pipeline == current) tier = t;
                }
            }

            bool post = tier != null && tier.post != null;
            if (volume != null)
            {
                volume.sharedProfile = post ? tier.post : null;
                volume.enabled = post;
            }

            if (targetCamera != null && targetCamera.TryGetComponent(out UniversalAdditionalCameraData data))
            {
                data.renderPostProcessing = post;
            }

            if (boardView == null) boardView = FindFirstObjectByType<BoardView>();
            if (boardView != null) boardView.SetContactShadowStrength(tier != null ? tier.contactShadow : 0.45f);
            if (shotDirector == null) shotDirector = FindFirstObjectByType<ShotDirector>();
            if (shotDirector != null) shotDirector.SetFocusBlur(post && tier != null ? tier.shotFocusBlur : 0);

            if (reflectionProbe != null)
            {
                int size = tier != null ? tier.reflectionResolution : 0;
                reflectionProbe.enabled = size > 0;
                if (size > 0)
                {
                    reflectionProbe.resolution = size;
                    if (probeRender != null) StopCoroutine(probeRender);
                    probeRender = StartCoroutine(RenderProbeSoon());
                }
            }
        }

        private void Awake()
        {
            if (RenderSettings.ambientMode == AmbientMode.Skybox && RenderSettings.skybox != null)
            {
                DynamicGI.UpdateEnvironment();
            }
        }

        /// <summary>Waits for the board to be built and laid out, then renders the probe once (it never moves).</summary>
        private IEnumerator RenderProbeSoon()
        {
            yield return null;
            yield return null;
            reflectionProbe.RenderProbe();
            probeRender = null;
        }
    }
}
