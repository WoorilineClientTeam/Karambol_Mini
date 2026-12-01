using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Plays a turn for an AI player: thinks a few milliseconds per frame (so the game never stalls, on any
    /// platform), then slides the striker to its spot, shows the aim pulling back like a player would, and shoots.
    /// </summary>
    public sealed class AiPlayer : MonoBehaviour
    {
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private AimGuideView guide;

        [Tooltip("Thinking time per frame, in milliseconds.")]
        [SerializeField] private float frameBudgetMs = 6f;

        [Tooltip("Shortest time the AI appears to think, so quick decisions do not feel instant.")]
        [SerializeField] private float minThinkTime = 0.8f;

        [SerializeField] private float slideTime = 0.45f;
        [SerializeField] private float aimTime = 0.7f;

        [Tooltip("Pull length drawn for full power, in board metres (match StrikerController).")]
        [SerializeField] private float maxPull = 0.16f;

        private enum Phase
        {
            Idle,
            Thinking,
            Sliding,
            Aiming,
        }

        private Phase phase = Phase.Idle;
        private AiPlanner planner;
        private ShotInput shot;
        private int seat;
        private double startOffset;
        private float timer;

        public bool IsThinking => phase == Phase.Thinking;
        public bool IsBusy => phase != Phase.Idle;

        /// <summary>Starts planning the current player's stroke on a copy of the board and match.</summary>
        public void BeginTurn(IMatch game, AiDifficulty difficulty, int seed)
        {
            seat = game.CurrentSeat;
            CarromSimulation sim = runner.Simulation;
            StrikerPlacement.TryFindClearOffset(sim, seat, 0, out startOffset);
            runner.PlaceStriker(seat, startOffset);

            planner = new AiPlanner(sim, game, AiSettings.For(difficulty), seed);
            timer = 0;
            phase = Phase.Thinking;
        }

        public void Cancel()
        {
            phase = Phase.Idle;
            planner = null;
            if (guide != null)
            {
                guide.Hide();
            }
        }

        private void OnDisable() => Cancel();

        private void Update()
        {
            if (phase == Phase.Idle || runner.IsShotRunning)
            {
                return;
            }

            timer += Time.deltaTime;
            switch (phase)
            {
                case Phase.Thinking:
                    planner.Step(frameBudgetMs);
                    if (planner.IsDone && timer >= minThinkTime)
                    {
                        shot = planner.Result;
                        if (shot.Seat != seat)
                        {
                            // The rules let it pick a side (solo): move the striker there first.
                            seat = shot.Seat;
                            StrikerPlacement.TryFindClearOffset(runner.Simulation, seat, 0, out startOffset);
                            runner.PlaceStriker(seat, startOffset);
                        }

                        phase = Phase.Sliding;
                        timer = 0;
                    }

                    break;

                case Phase.Sliding:
                {
                    float t = Mathf.Clamp01(timer / slideTime);
                    float eased = t * t * (3 - 2 * t);
                    runner.PlaceStriker(seat, startOffset + (shot.Offset - startOffset) * eased);
                    if (t >= 1)
                    {
                        phase = Phase.Aiming;
                        timer = 0;
                    }

                    break;
                }

                case Phase.Aiming:
                {
                    float t = Mathf.Clamp01(timer / aimTime);
                    ShowAim(shot.Power * Mathf.SmoothStep(0, 1, t));
                    if (t >= 1)
                    {
                        guide.Hide();
                        phase = Phase.Idle;
                        runner.Shoot(shot);
                    }

                    break;
                }
            }
        }

        private void ShowAim(double power)
        {
            CarromSimulation sim = runner.Simulation;
            Disc striker = sim[sim.StrikerIndex];
            Vec2 aim = AimMath.DirectionFromAngle(seat, shot.Angle);
            AimPrediction prediction = AimGuide.PredictStriker(sim, aim);
            Vec2 target = prediction.Kind == AimHitKind.Disc ? sim[prediction.Target].Position : Vec2.Zero;
            Vec2 pull = striker.Position - aim * (power * maxPull);
            guide.Show(striker.Position, striker.Radius, pull, power, prediction, target, true);
        }
    }
}
