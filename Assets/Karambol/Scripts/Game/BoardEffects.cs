using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Effects on the board, all driven by the shot's events:
    /// <list type="bullet">
    /// <item>A burst of sparks at a pocket when a disc drops in: gold for coins, red for the queen, grey for the
    /// striker (a foul).</item>
    /// <item>A small puff of board powder where a disc hits a cushion, bigger and thicker the harder the hit, with
    /// a few flecks kicked up by the hardest ones.</item>
    /// <item>The break: when the striker first meets the still-packed centre, powder bursts off the pack.</item>
    /// <item>The shot: a ring of air spreads from under the striker as it is flicked, and a hard shot leaves a
    /// short streak behind the striker while it is fast.</item>
    /// <item>A hard disc-on-disc hit flashes a small star at the contact, with a wisp of powder.</item>
    /// </list>
    /// Powder and flashes play at the shot's playback speed, so they linger through a highlight's slow motion.
    /// </summary>
    public sealed class BoardEffects : MonoBehaviour
    {
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private BoardView boardView;
        [SerializeField] private Material particleMaterial;
        [SerializeField] private Color coinColor = new Color(1f, 0.78f, 0.3f);
        [SerializeField] private Color queenColor = new Color(1f, 0.25f, 0.3f);
        [SerializeField] private Color strikerColor = new Color(0.7f, 0.7f, 0.75f);

        [Header("Cushion dust")]
        [Tooltip("Material for the powder puffs at the cushions: a soft white puff on transparent. The spark " +
                 "material is used when empty.")]
        [SerializeField] private Material dustMaterial;

        [Tooltip("Board powder colour; alpha is the thickest puff's opacity.")]
        [SerializeField] private Color dustColor = new Color(0.97f, 0.93f, 0.84f, 0.8f);

        [Tooltip("Impact speed (m/s, along the wall's normal) for the biggest puff.")]
        [SerializeField] private float dustFullSpeed = 1.8f;

        [Tooltip("Hits slower than this (m/s) raise no dust.")]
        [SerializeField] private float dustMinSpeed = 0.25f;

        [Tooltip("Hits at least this strong (0-1 of the biggest) also kick up a few flecks.")]
        [SerializeField, Range(0f, 1f)] private float flecksFrom = 0.45f;

        [SerializeField] private bool dustFromStriker = true;

        [Header("Break")]
        [Tooltip("Coins (and the queen) that must still lie packed in the centre for the striker's first contact to " +
                 "count as the break.")]
        [SerializeField] private int breakPackCount = 15;

        [Header("Shot")]
        [Tooltip("Ring of air spreading from under the striker as it is flicked (a soft white ring on transparent).")]
        [SerializeField] private Material ringMaterial;

        [Tooltip("Streak behind a hard shot's striker (soft across its width).")]
        [SerializeField] private Material trailMaterial;

        [Tooltip("Shots at least this strong (0-1) leave a streak.")]
        [SerializeField, Range(0f, 1f)] private float trailFromPower = 0.55f;

        [Tooltip("Length of the streak behind the striker, board metres.")]
        [SerializeField] private float trailLength = 0.12f;

        [Tooltip("The streak fades out once the striker is slower than this (m/s).")]
        [SerializeField] private float trailMinSpeed = 0.6f;

        [Header("Hard hits")]
        [Tooltip("Star flash at a hard disc-on-disc contact (white on transparent).")]
        [SerializeField] private Material flashMaterial;

        [Tooltip("Contacts slower than this (closing speed, m/s) do not flash.")]
        [SerializeField] private float flashMinSpeed = 0.9f;

        [Tooltip("Closing speed (m/s) for the biggest flash.")]
        [SerializeField] private float flashFullSpeed = 2.5f;

        [Tooltip("At most this many flashes per shot, at least 50 ms of shot time apart, so a scattering pack stays readable.")]
        [SerializeField] private int flashesPerShot = 6;

        private ParticleSystem sparks;
        private ParticleSystem dust;
        private ParticleSystem rings;
        private ParticleSystem flashes;
        private TrailRenderer trail;

        private bool trailing;
        private Transform trailTarget;
        private bool strikerTouched;
        private int flashesThisShot;
        private double lastFlashTime;

        /// <summary>Spark bursts shown since the scene loaded (diagnostics and tests).</summary>
        public int Bursts { get; private set; }

        /// <summary>Cushion dust puffs shown since the scene loaded (diagnostics and tests).</summary>
        public int Puffs { get; private set; }

        /// <summary>Break bursts shown since the scene loaded (diagnostics and tests).</summary>
        public int Breaks { get; private set; }

        /// <summary>Hard-hit flashes shown since the scene loaded (diagnostics and tests).</summary>
        public int Flashes { get; private set; }

        /// <summary>Shot rings shown since the scene loaded (diagnostics and tests).</summary>
        public int Rings { get; private set; }

        /// <summary>True while a streak follows the striker.</summary>
        public bool Trailing => trailing;

        private void Start()
        {
            sparks = CreateSparks();
            dust = CreateDust();
            rings = CreateRings();
            flashes = CreateFlashes();
            trail = CreateTrail();
        }

        private void Update()
        {
            // Powder and flashes play at the shot's playback speed, so they hang in the air through slow motion.
            foreach (ParticleSystem ps in new[] { dust, flashes })
            {
                if (ps != null)
                {
                    ParticleSystem.MainModule main = ps.main;
                    main.simulationSpeed = runner.TimeScale;
                }
            }
        }

        private void LateUpdate()
        {
            if (!trailing)
            {
                return;
            }

            // After the disc views have moved this frame. The streak keeps about the same length as the striker
            // slows, and goes when it is slow, stopped or gone.
            Disc striker = runner.Simulation[runner.Simulation.StrikerIndex];
            float speed = (float)striker.Velocity.Length;
            if (!runner.IsShotRunning || !striker.IsOnBoard || speed < trailMinSpeed || trailTarget == null)
            {
                trail.emitting = false;
                trailing = false;
                return;
            }

            trail.time = Mathf.Clamp(trailLength / speed, 0.015f, 0.12f);
            trail.transform.position = trailTarget.position + Up() * 0.004f;
        }

        private void OnEnable()
        {
            runner.EventRaised += OnShotEvent;
            runner.ShotStarted += OnShotStarted;
        }

        private void OnDisable()
        {
            runner.EventRaised -= OnShotEvent;
            runner.ShotStarted -= OnShotStarted;
        }

        private void OnShotStarted(ShotInput shot)
        {
            strikerTouched = false;
            flashesThisShot = 0;
            lastFlashTime = double.NegativeInfinity;
            Ring((float)shot.Power);
            StartTrail((float)shot.Power);
        }

        private void OnShotEvent(ShotEvent e)
        {
            if (e.Type == ShotEventType.CushionHit)
            {
                Puff(e);
                return;
            }

            if (e.Type == ShotEventType.DiscHit)
            {
                Hit(e);
                return;
            }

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

        /// <summary>
        /// Powder puffed off the wall where a disc hit it: a few soft clouds drifting back onto the board and along
        /// the wall, swelling as they fade. Hard hits also throw a few flecks.
        /// </summary>
        private void Puff(ShotEvent e)
        {
            if (dust == null || e.ImpactSpeed < dustMinSpeed)
            {
                return;
            }

            if (!dustFromStriker && runner.Simulation[e.Disc].Kind == DiscKind.Striker)
            {
                return;
            }

            float strength = Mathf.Clamp01((float)(e.ImpactSpeed / dustFullSpeed));

            // Board directions at the contact as world vectors per board metre: into the board, along the wall, up.
            Vec2 inward = InwardNormal(e.Point);
            Vec2 along = new Vec2(-inward.Y, inward.X);
            Vector3 at = boardView.BoardToWorld(e.Point);
            Vector3 wIn = boardView.BoardToWorld(e.Point + inward) - at;
            Vector3 wAlong = boardView.BoardToWorld(e.Point + along) - at;
            Vector3 wUp = boardView.BoardToWorld(e.Point, 1) - at;
            float scale = boardView.WorldScale;

            // Just off the wall and about half a coin high, so the clouds start in front of the frame.
            Vector3 origin = at + wIn * 0.005f + wUp * 0.004f;
            float spread = 0.6f + strength;
            int clouds = Mathf.RoundToInt(Mathf.Lerp(2, 6, strength));
            for (int i = 0; i < clouds; i++)
            {
                Color color = dustColor;
                color.a *= Mathf.Lerp(0.5f, 1f, strength) * Random.Range(0.7f, 1f);
                var emit = new ParticleSystem.EmitParams
                {
                    position = origin + wAlong * Random.Range(-0.006f, 0.006f),
                    velocity = wIn * (Random.Range(0.03f, 0.1f) * spread)
                             + wAlong * (Random.Range(-0.07f, 0.07f) * spread)
                             + wUp * (Random.Range(0.03f, 0.08f) * spread),
                    startSize = Random.Range(0.016f, 0.028f) * (0.75f + 0.5f * strength) * scale,
                    startLifetime = Random.Range(0.45f, 0.8f),
                    startColor = color,
                    rotation = Random.Range(0f, 360f),
                    angularVelocity = Random.Range(-45f, 45f),
                };
                dust.Emit(emit, 1);
            }

            if (strength >= flecksFrom && sparks != null)
            {
                int flecks = Mathf.RoundToInt(Mathf.Lerp(2, 5, (strength - flecksFrom) / (1 - flecksFrom + 1e-4f)));
                for (int i = 0; i < flecks; i++)
                {
                    var emit = new ParticleSystem.EmitParams
                    {
                        position = origin,
                        velocity = wIn * Random.Range(0.08f, 0.22f) + wAlong * Random.Range(-0.12f, 0.12f)
                                 + wUp * Random.Range(0.08f, 0.2f),
                        startSize = Random.Range(0.0025f, 0.004f) * scale,
                        startLifetime = Random.Range(0.25f, 0.4f),
                        startColor = new Color(dustColor.r, dustColor.g, dustColor.b, 0.9f),
                    };
                    sparks.Emit(emit, 1);
                }
            }

            Puffs++;
        }

        /// <summary>A disc-on-disc contact: the break's burst if it is the striker meeting the pack, else a flash if hard.</summary>
        private void Hit(ShotEvent e)
        {
            int striker = runner.Simulation.StrikerIndex;
            bool strikerHit = e.Disc == striker || e.Other == striker;
            if (strikerHit && !strikerTouched)
            {
                strikerTouched = true;
                if (PackIntact())
                {
                    BreakBurst(e);
                    return;
                }
            }

            if (e.ImpactSpeed < flashMinSpeed || flashesThisShot >= flashesPerShot || e.Time - lastFlashTime < 0.05)
            {
                return;
            }

            float strength = Mathf.Clamp01((float)((e.ImpactSpeed - flashMinSpeed) / (flashFullSpeed - flashMinSpeed)));
            Flash(e.Point, Mathf.Lerp(0.022f, 0.045f, strength), Mathf.Lerp(0.6f, 1f, strength));
            lastFlashTime = e.Time;
            flashesThisShot++;

            // A wisp of powder knocked off the two discs.
            (Vector3 at, Vector3 x, Vector3 y, Vector3 up) = Basis(e.Point);
            float scale = boardView.WorldScale;
            for (int i = 0; i < 1 + Mathf.RoundToInt(strength); i++)
            {
                Vector2 d = Random.insideUnitCircle;
                EmitDust(at + up * 0.006f, x * (d.x * 0.06f) + y * (d.y * 0.06f) + up * Random.Range(0.02f, 0.05f),
                    Random.Range(0.01f, 0.016f) * scale, Random.Range(0.35f, 0.55f), Mathf.Lerp(0.4f, 0.7f, strength));
            }
        }

        /// <summary>Most of the opening pack still sits in the centre circle (so the striker's first contact is the break).</summary>
        private bool PackIntact()
        {
            CarromSimulation sim = runner.Simulation;
            double reach = runner.Board.OuterCircleRadius + 0.03;
            int packed = 0;
            for (int i = 0; i < sim.DiscCount; i++)
            {
                Disc d = sim[i];
                if (d.Kind != DiscKind.Striker && d.IsOnBoard && d.Position.Length <= reach)
                {
                    packed++;
                }
            }

            return packed >= breakPackCount;
        }

        /// <summary>Powder bursting off the pack as the break goes in, with a big flash at the contact and flecks.</summary>
        private void BreakBurst(ShotEvent e)
        {
            float strength = Mathf.Clamp01((float)(e.ImpactSpeed / runner.Physics.MaxStrikerSpeed));
            float scale = boardView.WorldScale;
            (Vector3 centre, Vector3 x, Vector3 y, Vector3 up) = Basis(new Vec2(0, 0));
            int clouds = Mathf.RoundToInt(Mathf.Lerp(10, 16, strength));
            for (int i = 0; i < clouds; i++)
            {
                // Over the pack (above the coins' tops, or they would hide it), drifting outwards from its middle.
                Vector2 d = Random.insideUnitCircle.normalized;
                float r = Random.Range(0.02f, 0.06f);
                Vector3 outwards = x * d.x + y * d.y;
                EmitDust(centre + outwards * r + up * 0.012f,
                    outwards * (Random.Range(0.08f, 0.22f) * (0.6f + strength)) + up * Random.Range(0.04f, 0.1f),
                    Random.Range(0.032f, 0.05f) * scale, Random.Range(0.6f, 1f), Random.Range(0.75f, 1f));
            }

            Flash(e.Point, Mathf.Lerp(0.04f, 0.07f, strength), 1f);
            if (sparks != null)
            {
                (Vector3 at, _, _, _) = Basis(e.Point);
                for (int i = 0; i < 8; i++)
                {
                    Vector2 d = Random.insideUnitCircle;
                    var emit = new ParticleSystem.EmitParams
                    {
                        position = at + up * 0.006f,
                        velocity = x * (d.x * 0.25f) + y * (d.y * 0.25f) + up * Random.Range(0.1f, 0.25f),
                        startSize = Random.Range(0.0025f, 0.004f) * scale,
                        startLifetime = Random.Range(0.25f, 0.45f),
                        startColor = new Color(dustColor.r, dustColor.g, dustColor.b, 0.9f),
                    };
                    sparks.Emit(emit, 1);
                }
            }

            lastFlashTime = e.Time + 0.15;   // the break's own flash covers the first scatter
            Breaks++;
        }

        /// <summary>A star flash just above the discs at a board point; size in board metres.</summary>
        private void Flash(Vec2 point, float size, float alpha)
        {
            if (flashes == null)
            {
                return;
            }

            (Vector3 at, _, _, Vector3 up) = Basis(point);
            var emit = new ParticleSystem.EmitParams
            {
                position = at + up * 0.009f,
                startSize = size * boardView.WorldScale,
                startLifetime = 0.13f,
                startColor = new Color(1f, 0.96f, 0.88f, alpha),
                rotation = Random.Range(-20f, 20f),
            };
            flashes.Emit(emit, 1);
            Flashes++;
        }

        /// <summary>A ring of air spreading flat on the board from under the striker, wider and brighter for a harder shot.</summary>
        private void Ring(float power)
        {
            if (rings == null || runner.Simulation == null)
            {
                return;
            }

            Disc striker = runner.Simulation[runner.Simulation.StrikerIndex];
            (Vector3 at, _, _, Vector3 up) = Basis(striker.Position);

            // The texture's ring is about three quarters of its width across; it grows to this size from the striker's.
            float across = (float)(2 * striker.Radius) * Mathf.Lerp(2f, 3f, power) / 0.75f;
            var emit = new ParticleSystem.EmitParams
            {
                position = at + up * 0.0012f,
                startSize = across * boardView.WorldScale,
                startLifetime = 0.3f,
                startColor = new Color(1f, 0.97f, 0.9f, Mathf.Lerp(0.35f, 0.8f, power)),
                rotation = Random.Range(0f, 360f),
            };
            rings.Emit(emit, 1);
            Rings++;
        }

        private void StartTrail(float power)
        {
            if (trail == null || power < trailFromPower ||
                !boardView.TryGetView(runner.Simulation.StrikerIndex, out DiscView view))
            {
                return;
            }

            float k = (power - trailFromPower) / Mathf.Max(1e-4f, 1 - trailFromPower);
            var fade = new Gradient();
            fade.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.97f, 0.9f), 0), new GradientColorKey(new Color(1f, 0.97f, 0.9f), 1) },
                new[] { new GradientAlphaKey(Mathf.Lerp(0.25f, 0.55f, k), 0), new GradientAlphaKey(0, 1) });
            trail.colorGradient = fade;
            trailTarget = view.transform;
            trail.emitting = false;
            trail.transform.position = trailTarget.position + Up() * 0.004f;
            trail.Clear();
            trail.emitting = true;
            trailing = true;
        }

        private void EmitDust(Vector3 position, Vector3 velocity, float size, float lifetime, float alpha)
        {
            if (dust == null)
            {
                return;
            }

            Color color = dustColor;
            color.a *= alpha;
            var emit = new ParticleSystem.EmitParams
            {
                position = position,
                velocity = velocity,
                startSize = size,
                startLifetime = lifetime,
                startColor = color,
                rotation = Random.Range(0f, 360f),
                angularVelocity = Random.Range(-45f, 45f),
            };
            dust.Emit(emit, 1);
        }

        /// <summary>A board point in the world, with the world vectors of one board metre along x, along y and up.</summary>
        private (Vector3 at, Vector3 x, Vector3 y, Vector3 up) Basis(Vec2 p)
        {
            Vector3 at = boardView.BoardToWorld(p);
            return (at, boardView.BoardToWorld(p + new Vec2(1, 0)) - at, boardView.BoardToWorld(p + new Vec2(0, 1)) - at,
                boardView.BoardToWorld(p, 1) - at);
        }

        private Vector3 Up() => boardView.BoardToWorld(new Vec2(0, 0), 1) - boardView.BoardToWorld(new Vec2(0, 0));

        /// <summary>Unit vector from the cushion a contact point lies on back into the board (the board is centred on 0).</summary>
        private static Vec2 InwardNormal(Vec2 p) =>
            System.Math.Abs(p.X) > System.Math.Abs(p.Y) ? new Vec2(-System.Math.Sign(p.X), 0) : new Vec2(0, -System.Math.Sign(p.Y));

        private ParticleSystem CreateDust()
        {
            var go = new GameObject("Cushion Dust");
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 1;
            main.gravityModifier = 0;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 200;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = false;

            // Comes up quickly, then thins out to nothing.
            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(
                new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.12f), new GradientAlphaKey(0.45f, 0.55f), new GradientAlphaKey(0, 1) });
            col.color = fade;

            // Swells as it spreads.
            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1, new AnimationCurve(new Keyframe(0, 0.6f), new Keyframe(0.35f, 1.2f), new Keyframe(1, 2f)));

            // Air slows it down soon after the hit, a couple of centimetres up and out from the wall.
            ParticleSystem.LimitVelocityOverLifetimeModule drag = ps.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.drag = 4;
            drag.multiplyDragByParticleSize = false;
            drag.multiplyDragByParticleVelocity = false;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = dustMaterial != null ? dustMaterial : particleMaterial;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sortMode = ParticleSystemSortMode.OldestInFront;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }

        /// <summary>A particle system for one-off emits only: no emission, no shape, world space, no shadows.</summary>
        private ParticleSystem CreateBurstSystem(string name, Material material, ParticleSystemRenderMode mode, int maxParticles)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 1;
            main.gravityModifier = 0;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxParticles;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = false;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material != null ? material : particleMaterial;
            renderer.renderMode = mode;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }

        private static Gradient Fade(params (float time, float alpha)[] keys)
        {
            var alphas = new GradientAlphaKey[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                alphas[i] = new GradientAlphaKey(keys[i].alpha, keys[i].time);
            }

            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) }, alphas);
            return g;
        }

        /// <summary>Flat rings lying on the board (horizontal billboards) that spread quickly and fade.</summary>
        private ParticleSystem CreateRings()
        {
            ParticleSystem ps = CreateBurstSystem("Shot Rings", ringMaterial, ParticleSystemRenderMode.HorizontalBillboard, 8);

            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = Fade((0, 1), (0.4f, 0.6f), (1, 0));

            // From the striker's size out to the full ring, fast at first.
            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1, new AnimationCurve(new Keyframe(0, 0.4f, 3f, 3f), new Keyframe(1, 1f, 0, 0)));
            return ps;
        }

        /// <summary>Star flashes that pop up and go in about a tenth of a second.</summary>
        private ParticleSystem CreateFlashes()
        {
            ParticleSystem ps = CreateBurstSystem("Hit Flashes", flashMaterial, ParticleSystemRenderMode.Billboard, 32);

            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = Fade((0, 1), (0.35f, 0.8f), (1, 0));

            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1, new AnimationCurve(new Keyframe(0, 0.6f), new Keyframe(0.25f, 1.15f), new Keyframe(1, 0.9f)));
            return ps;
        }

        /// <summary>The streak behind a hard shot's striker: as wide as most of the striker, thinning to its tail.</summary>
        private TrailRenderer CreateTrail()
        {
            var go = new GameObject("Striker Trail");
            go.transform.SetParent(transform, false);
            var t = go.AddComponent<TrailRenderer>();
            float scale = boardView.WorldScale;
            t.emitting = false;
            t.time = 0.05f;
            t.minVertexDistance = 0.003f * scale;
            t.widthMultiplier = (float)(2 * runner.Board.StrikerRadius) * 0.8f * scale;
            t.widthCurve = new AnimationCurve(new Keyframe(0, 1), new Keyframe(1, 0.15f));
            t.numCapVertices = 2;
            t.textureMode = LineTextureMode.Stretch;
            t.alignment = LineAlignment.View;
            t.sharedMaterial = trailMaterial != null ? trailMaterial : particleMaterial;
            t.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            t.receiveShadows = false;
            return t;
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
