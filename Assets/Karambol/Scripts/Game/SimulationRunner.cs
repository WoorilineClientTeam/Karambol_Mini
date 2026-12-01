using System;
using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Owns the <see cref="CarromSimulation"/> and steps it at its fixed rate from the frame loop,
    /// keeping the previous step's positions so views can interpolate between steps.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class SimulationRunner : MonoBehaviour
    {
        [SerializeField] private BoardSpec board = new BoardSpec();
        [SerializeField] private PhysicsConfig physics = new PhysicsConfig();

        [Tooltip("Slow motion below 1. Only affects playback, not the result of a shot.")]
        [SerializeField, Range(0.05f, 2f)] private float timeScale = 1f;

        [Tooltip("Most simulation steps run in one frame; after a long hitch the rest is dropped instead of catching up.")]
        [SerializeField] private int maxStepsPerFrame = 60;

        private Vec2[] previous = Array.Empty<Vec2>();
        private double accumulator;
        private int eventsRaised;

        public BoardSpec Board => board;
        public PhysicsConfig Physics => physics;
        public CarromSimulation Simulation { get; private set; }

        /// <summary>True from <see cref="Shoot"/> until every disc has stopped.</summary>
        public bool IsShotRunning { get; private set; }

        /// <summary>Goes up each time the board is laid out again, so views know to rebuild.</summary>
        public int LayoutVersion { get; private set; }

        public float TimeScale
        {
            get => timeScale;
            set => timeScale = Mathf.Clamp(value, 0.05f, 2f);
        }

        /// <summary>Raised for each collision or pocketing as playback reaches it.</summary>
        public event Action<ShotEvent> EventRaised;

        /// <summary>Raised once when every disc has stopped after a shot.</summary>
        public event Action ShotSettled;

        /// <summary>Raised when a shot is fired, before the first step.</summary>
        public event Action<ShotInput> ShotStarted;

        private void Awake()
        {
            ResetBoard();
        }

        /// <summary>Lays the board out fresh, the pack facing the player who breaks from <paramref name="breakerSeat"/>.</summary>
        public void ResetBoard(int breakerSeat = 0)
        {
            Simulation = new CarromSimulation(board, physics, StandardLayout.ForBreaker(board, breakerSeat));
            IsShotRunning = false;
            accumulator = 0;
            eventsRaised = 0;
            CapturePrevious();
            LayoutVersion++;
        }

        /// <summary>
        /// Shows and steps an existing simulation (e.g. a network replica's) instead of the runner's own.
        /// </summary>
        public void AdoptSimulation(CarromSimulation simulation)
        {
            Simulation = simulation;
            IsShotRunning = false;
            accumulator = 0;
            eventsRaised = 0;
            CapturePrevious();
            LayoutVersion++;
        }

        /// <summary>The discs were replaced from outside (snapshot, new board): views rebuild.</summary>
        public void MarkLayoutChanged()
        {
            CapturePrevious();
            LayoutVersion++;
        }

        /// <summary>Moves the resting striker to a spot on a seat's base line (ignored while a shot is running).</summary>
        public void PlaceStriker(int seat, double offset)
        {
            if (IsShotRunning)
            {
                return;
            }

            Simulation.PlaceStriker(seat, offset);
            CapturePrevious();
        }

        public void Shoot(ShotInput shot)
        {
            Simulation.BeginShot(shot);
            accumulator = 0;
            eventsRaised = 0;
            IsShotRunning = true;
            CapturePrevious();
            ShotStarted?.Invoke(shot);
        }

        /// <summary>Where disc <paramref name="index"/> should be drawn this frame.</summary>
        public Vec2 GetDisplayPosition(int index)
        {
            Vec2 current = Simulation[index].Position;
            if (!IsShotRunning || index >= previous.Length)
            {
                return current;
            }

            double alpha = accumulator / physics.TimeStep;
            Vec2 from = previous[index];
            return from + (current - from) * alpha;
        }

        private void Update()
        {
            if (!IsShotRunning)
            {
                return;
            }

            accumulator += Time.deltaTime * timeScale;
            double h = physics.TimeStep;
            int steps = 0;

            while (accumulator >= h)
            {
                if (steps >= maxStepsPerFrame)
                {
                    accumulator = 0;
                    break;
                }

                CapturePrevious();
                Simulation.Step();
                accumulator -= h;
                steps++;
                RaiseNewEvents();

                if (Simulation.IsSettled || Simulation.Time >= physics.MaxShotDuration)
                {
                    FinishShot();
                    return;
                }
            }
        }

        private void FinishShot()
        {
            if (!Simulation.IsSettled)
            {
                Debug.LogWarning($"Shot still moving after {physics.MaxShotDuration}s; stopping every disc.");
                Simulation.StopAllDiscs();
            }

            IsShotRunning = false;
            accumulator = 0;
            CapturePrevious();
            ShotSettled?.Invoke();
        }

        private void RaiseNewEvents()
        {
            var events = Simulation.Events;
            while (eventsRaised < events.Count)
            {
                EventRaised?.Invoke(events[eventsRaised++]);
            }
        }

        private void CapturePrevious()
        {
            int count = Simulation.DiscCount;
            if (previous.Length != count)
            {
                previous = new Vec2[count];
            }

            for (int i = 0; i < count; i++)
            {
                previous[i] = Simulation[i].Position;
            }
        }
    }
}
