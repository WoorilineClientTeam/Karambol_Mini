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

        // The last shot of this board and the discs just before it, for Replay; the discs to go back to after it.
        // Not serialized: a script reload in the editor would bring null back as an empty array (Replay to no discs).
        [NonSerialized] private Disc[] lastShotStart;
        private int lastShotStartShots;
        private ShotInput lastShot;
        private Disc[] resumeState;
        private int resumeShots;

        public BoardSpec Board => board;
        public PhysicsConfig Physics => physics;
        public CarromSimulation Simulation { get; private set; }

        /// <summary>True from <see cref="Shoot"/> until every disc has stopped.</summary>
        public bool IsShotRunning { get; private set; }

        /// <summary>Goes up each time the board is laid out again, so views know to rebuild.</summary>
        public int LayoutVersion { get; private set; }

        /// <summary>
        /// How and from where the board was last laid out, swapped or restored (with a stack trace), for the
        /// empty-board diagnostic in <see cref="TurnManager"/>.
        /// </summary>
        public string LastBoardChange { get; private set; } = "";

        private void NoteBoardChange(string what) =>
            LastBoardChange = $"{what} (frame {Time.frameCount}, {Time.realtimeSinceStartup:0.00}s)\n{Environment.StackTrace}";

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

        /// <summary>
        /// True while <see cref="Replay"/> plays the last shot again. Its collisions and pockets are raised as usual
        /// (sound, effects, highlights), but not <see cref="ShotSettled"/>: the rules never see it.
        /// </summary>
        public bool IsReplaying { get; private set; }

        /// <summary>Raised when a replay has finished (or was stopped) and the board is back as it was.</summary>
        public event Action ReplayFinished;

        /// <summary>A shot has been played on this board and nothing is moving, so it can be replayed.</summary>
        public bool CanReplay => lastShotStart != null && !IsShotRunning;

        private void Awake()
        {
            ResetBoard();
        }

        /// <summary>Lays the board out fresh, the pack facing the player who breaks from <paramref name="breakerSeat"/>.</summary>
        public void ResetBoard(int breakerSeat = 0)
        {
            NoteBoardChange($"standard layout for seat {breakerSeat}");
            Simulation = new CarromSimulation(board, physics, StandardLayout.ForBreaker(board, breakerSeat));
            IsShotRunning = false;
            IsReplaying = false;
            lastShotStart = null;
            accumulator = 0;
            eventsRaised = 0;
            CapturePrevious();
            LayoutVersion++;
        }

        /// <summary>Lays out a board of its own (a challenge): <paramref name="layout"/> must include the striker.</summary>
        public void ResetBoard(Disc[] layout)
        {
            NoteBoardChange($"own layout of {layout?.Length ?? 0} discs");
            Simulation = new CarromSimulation(board, physics, layout);
            IsShotRunning = false;
            IsReplaying = false;
            lastShotStart = null;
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
            NoteBoardChange($"adopted a simulation of {simulation?.DiscCount ?? 0} discs");
            Simulation = simulation;
            IsShotRunning = false;
            IsReplaying = false;
            lastShotStart = null;
            accumulator = 0;
            eventsRaised = 0;
            CapturePrevious();
            LayoutVersion++;
        }

        /// <summary>
        /// Plays the board's last shot again from the discs as they were just before it, then puts the board back as
        /// it is now. The simulation is deterministic, so the replay is the same shot down to the last bounce
        /// (the powder's wear included). Returns false when there is nothing to replay.
        /// </summary>
        public bool Replay()
        {
            if (!CanReplay)
            {
                return false;
            }

            resumeState = Simulation.CopyDiscs();
            resumeShots = Simulation.ShotsOnBoard;
            Simulation.Restore(lastShotStart);
            Simulation.ShotsOnBoard = lastShotStartShots;
            MarkLayoutChanged();
            IsReplaying = true;
            Shoot(lastShot);
            return true;
        }

        /// <summary>Ends a replay early (a tap), going straight back to the board as it is.</summary>
        public void StopReplay()
        {
            if (IsReplaying)
            {
                EndReplay();
            }
        }

        private void EndReplay()
        {
            NoteBoardChange("replay ended, board restored");
            IsShotRunning = false;
            accumulator = 0;
            Simulation.Restore(resumeState);
            Simulation.ShotsOnBoard = resumeShots;
            IsReplaying = false;
            MarkLayoutChanged();
            ReplayFinished?.Invoke();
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
            if (!IsReplaying)
            {
                lastShotStart = Simulation.CopyDiscs();
                lastShotStartShots = Simulation.ShotsOnBoard;
                lastShot = shot;
            }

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
            if (IsReplaying)
            {
                EndReplay();
                return;
            }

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
