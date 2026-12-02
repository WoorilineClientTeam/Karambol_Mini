using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// A burst of sparks at a pocket when a disc drops in: gold for coins, red for the queen, grey for the
    /// striker (a foul).
    /// </summary>
    public sealed class BoardEffects : MonoBehaviour
    {
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private BoardView boardView;
        [SerializeField] private Material particleMaterial;
        [SerializeField] private Color coinColor = new Color(1f, 0.78f, 0.3f);
        [SerializeField] private Color queenColor = new Color(1f, 0.25f, 0.3f);
        [SerializeField] private Color strikerColor = new Color(0.7f, 0.7f, 0.75f);

        private ParticleSystem sparks;

        /// <summary>Spark bursts shown since the scene loaded (diagnostics and tests).</summary>
        public int Bursts { get; private set; }

        private void Start()
        {
            sparks = CreateSparks();
        }

        private void OnEnable()
        {
            runner.EventRaised += OnShotEvent;
        }

        private void OnDisable()
        {
            runner.EventRaised -= OnShotEvent;
        }

        private void OnShotEvent(ShotEvent e)
        {
            if (e.Type != ShotEventType.Pocketed || sparks == null)
            {
                return;
            }

            DiscKind kind = runner.Simulation[e.Disc].Kind;
            Color color = kind == DiscKind.Queen ? queenColor : kind == DiscKind.Striker ? strikerColor : coinColor;
            Vec2 hole = runner.Board.PocketCenter(e.Other);

            var emit = new ParticleSystem.EmitParams
            {
                position = boardView.BoardToWorld(hole, 0.004f),
                startColor = color,
                applyShapeToPosition = true,
            };
            sparks.Emit(emit, kind == DiscKind.Queen ? 40 : 24);
            Bursts++;
        }

        /// <summary>A bigger burst for a highlight shot's drop: gold (red for the queen) with white flecks.</summary>
        public void Celebrate(int pocket, DiscKind kind)
        {
            if (sparks == null)
            {
                return;
            }

            var emit = new ParticleSystem.EmitParams
            {
                position = boardView.BoardToWorld(runner.Board.PocketCenter(pocket), 0.004f),
                startColor = kind == DiscKind.Queen ? queenColor : coinColor,
                applyShapeToPosition = true,
            };
            sparks.Emit(emit, 70);
            emit.startColor = Color.white;
            sparks.Emit(emit, 30);
            Bursts++;
        }

        private ParticleSystem CreateSparks()
        {
            var go = new GameObject("Pocket Sparks");
            go.transform.SetParent(transform, false);
            go.transform.rotation = Quaternion.Euler(-90, 0, 0);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            float scale = boardView.WorldScale;
            ParticleSystem.MainModule main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 1;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.55f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f * scale, 0.45f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(0.004f * scale, 0.009f * scale);
            main.gravityModifier = 0.6f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 400;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = false;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 55;
            shape.radius = (float)runner.Board.PocketRadius * scale * 0.6f;

            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(
                new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0, 1) });
            col.color = fade;

            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Linear(0, 1, 1, 0.2f));

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = particleMaterial;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }
    }
}
