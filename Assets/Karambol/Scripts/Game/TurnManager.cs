using System;
using Karambol.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Karambol.Game
{
    public enum PlayerControl
    {
        Human,
        AiEasy,
        AiNormal,
        AiHard,
    }

    /// <summary>
    /// Runs a match on this device, for any mode and 1-4 players: applies the rules after each stroke, hands
    /// the turn to a person (striker input) or the AI, runs the turn timer for people, scores boards and lays
    /// out the next one. The camera follows the shooter in pass-and-play, and stays with the person when
    /// playing the computer.
    /// </summary>
    public sealed class TurnManager : MonoBehaviour, IMatchView
    {
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private BoardCameraRig cameraRig;
        [SerializeField] private StrikerController striker;
        [SerializeField] private AiPlayer ai;
        [SerializeField] private ShotHintView hint;
        [SerializeField] private RulesConfig rules = new RulesConfig();
        [SerializeField] private string[] playerNames = { "Player 1", "Player 2" };

        [Tooltip("Who plays each seat. With debug keys on, U / I cycle player 1 / player 2.")]
        [SerializeField] private PlayerControl[] controls = { PlayerControl.Human, PlayerControl.AiNormal };

        [Tooltip("0: every match draws a new seed for the AI's choices and hand error. Any other value: every match uses " +
                 "it, so the same moves replay the same match (for testing).")]
        [SerializeField] private int fixedAiSeed;

        [Tooltip("Seconds per turn; the turn passes when it runs out. 0 turns the timer off. The break is never timed.")]
        [SerializeField] private float turnTimeLimit = 30f;

        [Tooltip("Start a match as soon as the scene plays (for testing without the menu).")]
        [SerializeField] private bool startMatchOnPlay = true;

        [Tooltip("Lay out the next board by itself after this pause, instead of waiting for ContinueToNextBoard.")]
        [SerializeField] private bool autoContinueBoards = true;
        [SerializeField] private float boardEndPause = 3f;

        [Tooltip("Seconds a missed trick shot stays on the board before the layout comes back for the next attempt.")]
        [SerializeField] private float trickRetryPause = 1.6f;

        [Tooltip("N: new match, U / I: who plays each seat.")]
        [SerializeField] private bool debugKeys = true;

        private IMatch game;
        private GameMode mode = GameMode.Singles;
        private MatchLength length = MatchLength.Quick;
        private float turnTimeLeft;
        private float boardEndTimer;
        private readonly Loc.LiveText message = new Loc.LiveText();
        private int turnCounter;
        private int matchSeed;
        private int viewSeat;
        private readonly HintAllowance hints = new HintAllowance();

        public event Action TurnStarted;
        public event Action<StrokeOutcome> StrokeResolved;
        public event Action<StrokeOutcome> BoardEnded;

        /// <summary>A hint was planned and is now on the board.</summary>
        public event Action<ShotHint> HintShown;

        public IMatch Match => game;
        public CarromSimulation Simulation => runner.Simulation;
        public bool IsMatchActive => game != null;
        public float TurnTimeLeft => turnTimeLeft;

        /// <summary>The turn timer setting: seconds per turn, 0 for off.</summary>
        public float TurnTimerSeconds
        {
            get => turnTimeLimit;
            set => turnTimeLimit = Mathf.Max(0, value);
        }

        /// <summary>Seconds the current turn allows; 0 when it is not timed (timer off, the break, solo).</summary>
        public float TurnTimeLimit => game != null && !game.IsBreak && game.Mode != GameMode.Solo ? turnTimeLimit : 0;

        public string LastMessage => message.Value;
        public bool AiThinking => ai != null && ai.IsThinking;

        /// <summary>True while a hint is being planned (the turn timer waits).</summary>
        public bool HintThinking => hint != null && hint.IsThinking;

        /// <summary>True while a hint is on the board (until the shot).</summary>
        public bool HintShowing => hint != null && hint.IsShowing;

        /// <summary>Hints a player has left in this match.</summary>
        public int HintsLeft(int player) => hints.Left(player);

        /// <summary>Hints left for the HUD: the player at the board, or the first person while the computer plays.</summary>
        public int HintsLeftNow
        {
            get
            {
                if (game == null) return 0;
                if (IsHuman(game.CurrentPlayer)) return hints.Left(game.CurrentPlayer);
                for (int p = 0; p < game.PlayerCount; p++)
                {
                    if (IsHuman(p)) return hints.Left(p);
                }

                return 0;
            }
        }

        /// <summary>True when somebody at this device plays (hints are for people).</summary>
        public bool HasHuman => game != null && HumanCount() > 0;

        /// <summary>The person at the board may ask for a hint now: one per turn, while they have any left.</summary>
        public bool CanAskHint => hint != null && game != null && !game.BoardOver && !runner.IsShotRunning
            && IsHuman(game.CurrentPlayer) && hints.Left(game.CurrentPlayer) > 0
            && !hint.IsThinking && !hint.IsShowing && !striker.IsAiming;

        /// <summary>Starts planning a hint for the person at the board; it is counted once it is shown.</summary>
        public void AskHint()
        {
            if (!CanAskHint)
            {
                return;
            }

            hint.Begin(game, matchSeed + turnCounter * 104729);
        }

        public bool AutoContinueBoards
        {
            get => autoContinueBoards;
            set => autoContinueBoards = value;
        }

        public bool DebugKeys
        {
            get => debugKeys;
            set => debugKeys = value;
        }

        public string MatchLabel
        {
            get
            {
                if (game == null) return "";
                switch (game.Mode)
                {
                    case GameMode.Solo: return game is TrickShotGame trick ? MatchText.TrickTitle(trick.Puzzle) : Loc.T("mode.solo");
                    case GameMode.FreeForAll:
                        return MatchText.PointsProgress((FreestyleGame)game);
                    default:
                        return length == MatchLength.Quick ? Loc.T(game.Mode == GameMode.Doubles ? "label.doublesquick" : "label.quick")
                            : MatchText.Progress((CarromGame)game);
                }
            }
        }

        public PlayerControl ControlOf(int player) => player < controls.Length ? controls[player] : PlayerControl.Human;

        public bool IsHuman(int player) => ControlOf(player) == PlayerControl.Human;
        public bool IsLocalHuman(int player) => IsHuman(player);
        public bool IsComputer(int player) => !IsHuman(player);

        public string NameOf(int player) => player < playerNames.Length ? playerNames[player] : Loc.T("name.player.n", player + 1);

        /// <summary>The one person at this device; with several people at the board nobody is "You".</summary>
        public bool IsYou(int player) => game != null && IsHuman(player) && HumanCount() == 1;

        /// <summary>New names for the same players (the language changed).</summary>
        public void SetNames(string[] names)
        {
            if (names != null && names.Length == playerNames.Length) playerNames = (string[])names.Clone();
        }

        public string SideName(int side)
        {
            if (game == null || game.Mode != GameMode.Doubles) return NameOf(side);
            return Loc.T("name.pair", NameOf(side), NameOf(side + 2));
        }

        /// <summary>Changes who plays a seat; takes over at once if it is that player's turn.</summary>
        public void SetControl(int player, PlayerControl control)
        {
            if (player >= controls.Length) return;
            controls[player] = control;
            if (game != null && !game.BoardOver && game.CurrentPlayer == player && !runner.IsShotRunning)
            {
                BeginTurn();
            }
        }

        private void OnEnable()
        {
            runner.ShotSettled += OnShotSettled;
            if (hint != null) hint.Ready += OnHintReady;
        }

        private void OnDisable()
        {
            runner.ShotSettled -= OnShotSettled;
            if (hint != null) hint.Ready -= OnHintReady;
        }

        private void Start()
        {
            if (startMatchOnPlay)
            {
                StartMatch(GameMode.Singles, controls, playerNames, MatchLength.Quick);
            }
            else
            {
                striker.enabled = false;
            }
        }

        /// <summary>
        /// Starts a match: <paramref name="playerControls"/> and <paramref name="names"/> have one entry per player;
        /// <paramref name="matchLength"/> sets how long a classic match runs (singles and doubles); for points, Quick
        /// is a single board and anything longer a round (one board per player, the break moving on).
        /// </summary>
        public void StartMatch(GameMode matchMode, PlayerControl[] playerControls, string[] names, MatchLength matchLength)
        {
            mode = matchMode;
            controls = (PlayerControl[])playerControls.Clone();
            playerNames = (string[])names.Clone();
            length = matchLength;
            enabled = true;
            NewMatch();
        }

        /// <summary>Starts again with the same players and rules.</summary>
        public void Restart() => NewMatch();

        public void NewMatch()
        {
            if (runner.IsShotRunning)
            {
                runner.Simulation.StopAllDiscs();
            }

            if (ai != null) ai.Cancel();
            if (hint != null) hint.Cancel();
            game = CreateMatch();
            striker.FixedOffset = game is TrickShotGame trick ? trick.Puzzle.FixedOffset : null;
            hints.Reset(game.PlayerCount);
            boardEndTimer = 0;
            turnCounter = 0;
            // The layout and the physics are the same every time, so with a fixed seed computers playing each
            // other would replay one match over and over.
            matchSeed = fixedAiSeed != 0 ? fixedAiSeed : UnityEngine.Random.Range(1, int.MaxValue);
            LayBoard();
            viewSeat = FirstHumanSeat();
            int breaker = game.CurrentPlayer;
            message.Set(() => game is TrickShotGame trick ? MatchText.TrickHelp(trick.Puzzle)
                : game.Mode == GameMode.Solo
                ? IsHuman(0) ? Loc.T("msg.solo.you") : Loc.T("msg.solo.cpu", NameOf(0))
                : game.Mode == GameMode.FreeForAll
                    ? Loc.Sentences(new[] { MatchText.BreakText(this, breaker), Loc.T("msg.drawn") })
                    : MatchText.BreakText(this, breaker));
            BeginTurn();
        }

        /// <summary>The player at the board may move to another side now (solo, between strokes).</summary>
        public bool CanChangeSide => game != null && game.AnySeat && !game.BoardOver && !runner.IsShotRunning
            && IsHuman(game.CurrentPlayer) && !striker.IsAiming;

        /// <summary>Solo: shoot from the next side round the board; the view turns with it.</summary>
        public void NextSide()
        {
            if (!CanChangeSide)
            {
                return;
            }

            viewSeat = (viewSeat + 1) % BoardSpec.SeatCount;
            cameraRig.Seat = viewSeat;
        }

        /// <summary>Leaves the match (back to the menu): nobody plays, the board is laid out fresh.</summary>
        public void Stop()
        {
            if (ai != null) ai.Cancel();
            if (hint != null) hint.Cancel();
            striker.enabled = false;
            striker.FixedOffset = null;
            game = null;
            if (runner.IsShotRunning)
            {
                runner.Simulation.StopAllDiscs();
            }

            runner.ResetBoard();
            cameraRig.Seat = 0;
        }

        /// <summary>After a board is over (and the match is not): lays out the next board.</summary>
        public void ContinueToNextBoard()
        {
            if (game == null || !game.BoardOver || game.MatchOver)
            {
                return;
            }

            game.StartNextBoard();
            LayBoard();
            int board = game.BoardNumber, breaker = game.CurrentPlayer;
            if (game is TrickShotGame) message.Set(() => Loc.T("trick.attempt", board));
            else message.Set(() => Loc.T("msg.board", board, MatchText.BreakText(this, breaker)));
            BeginTurn();
        }

        /// <summary>
        /// A board of its own instead of the standard pack (the day's challenge, a trick shot), for every board of
        /// the matches started from now on; null for the standard pack.
        /// </summary>
        /// <remarks>
        /// Not serialized: a script reload in the editor keeps private fields of serializable types and brings a null
        /// array back as an empty one, and with domain and scene reload off for Play Mode every board was then laid out
        /// with no coins.
        /// </remarks>
        [field: NonSerialized]
        public Core.Disc[] CustomLayout { get; set; }

        /// <summary>
        /// The trick shot solo matches started from now on play (lay its layout out with <see cref="CustomLayout"/>);
        /// null for the usual solo board.
        /// </summary>
        public TrickShot Puzzle { get; set; }

        private void LayBoard()
        {
            if (CustomLayout is { Length: > 0 }) runner.ResetBoard((Core.Disc[])CustomLayout.Clone());
            else runner.ResetBoard(game.CurrentSeat);
            NoteLayout();
        }

        // ---------- empty-board diagnostic ----------
        // A match was seen in the editor starting with no coins on the board. This log found the cause, CustomLayout
        // coming back from a script reload as an empty array (now not serialized), and stays to catch any other:
        // a board laid out without coins, swapped under a match or emptied between strokes is logged once (with where
        // the runner last changed the board).

        private CarromSimulation laidSimulation;
        private int laidCoins;
        private bool emptyBoardReported;

        private void NoteLayout()
        {
            laidSimulation = runner.Simulation;
            laidCoins = CoinsOnBoard(laidSimulation);
            emptyBoardReported = false;
            if (laidCoins == 0) ReportEmptyBoard("a board was laid out with no coins");
        }

        private static int CoinsOnBoard(CarromSimulation sim)
        {
            if (sim == null) return 0;
            return MatchUtil.CountOnBoard(sim, DiscKind.White) + MatchUtil.CountOnBoard(sim, DiscKind.Black) + MatchUtil.CountOnBoard(sim, DiscKind.Queen);
        }

        /// <summary>While a board is being played and no shot is running, its coins can only go with a stroke.</summary>
        private void WatchBoard()
        {
            if (emptyBoardReported || game == null || game.BoardOver || runner.IsShotRunning || runner.IsReplaying) return;
            if (runner.Simulation != laidSimulation) ReportEmptyBoard("the board was swapped during a match");
            else if (laidCoins > 0 && CoinsOnBoard(runner.Simulation) == 0) ReportEmptyBoard("the board lost all its coins between strokes");
        }

        private void ReportEmptyBoard(string what)
        {
            emptyBoardReported = true;
            CarromSimulation sim = runner.Simulation;
            Debug.LogError($"[EmptyBoard] {what}: {game?.GetType().Name ?? "no match"}, board {game?.BoardNumber}, "
                + $"discs {sim?.DiscCount ?? 0}, coins on board {CoinsOnBoard(sim)} (laid out with {laidCoins}), "
                + $"own layout {(CustomLayout == null ? "none" : CustomLayout.Length + " discs")}, trick shot {Puzzle?.Id ?? "none"}, "
                + $"layout version {runner.LayoutVersion}, frame {Time.frameCount}.\nLast board change: {runner.LastBoardChange}");
        }

        private IMatch CreateMatch()
        {
            switch (mode)
            {
                case GameMode.Doubles:
                case GameMode.Singles:
                {
                    return new CarromGame(rules.WithLength(length), mode == GameMode.Doubles ? 4 : 2);
                }

                case GameMode.Solo:
                    return Puzzle != null ? new TrickShotGame(Puzzle, runner.Board) : new FreestyleGame(1);
                default:
                {
                    // A single board favours the early places in the turn order, so the first break is drawn.
                    int players = Mathf.Clamp(controls.Length, 2, 4);
                    return new FreestyleGame(players, null, UnityEngine.Random.Range(0, players), length != MatchLength.Quick);
                }
            }
        }

        private int FirstHumanSeat()
        {
            for (int p = 0; p < game.PlayerCount; p++)
            {
                if (IsHuman(p)) return game.SeatOf(p);
            }

            return game.SeatOf(0);
        }

        private int HumanCount()
        {
            int n = 0;
            for (int p = 0; p < game.PlayerCount; p++)
            {
                if (IsHuman(p)) n++;
            }

            return n;
        }

        private void BeginTurn()
        {
            int current = game.CurrentPlayer;

            // Pass-and-play turns the board to whoever shoots; against the computer the view stays with the
            // person; with nobody at the board (watching) it follows the shooter. When any side is allowed (solo)
            // the side the player last chose is kept.
            if (!game.AnySeat && (IsHuman(current) || HumanCount() == 0))
            {
                viewSeat = game.SeatOf(current);
            }

            cameraRig.Seat = viewSeat;
            turnTimeLeft = turnTimeLimit;
            turnCounter++;
            if (hint != null) hint.Cancel();

            PlayerControl control = ControlOf(current);
            if (control == PlayerControl.Human || ai == null)
            {
                if (ai != null) ai.Cancel();
                striker.enabled = true;
            }
            else
            {
                striker.enabled = false;
                AiDifficulty difficulty = control == PlayerControl.AiEasy ? AiDifficulty.Easy
                    : control == PlayerControl.AiHard ? AiDifficulty.Hard
                    : AiDifficulty.Normal;
                ai.BeginTurn(game, difficulty, matchSeed + turnCounter * 7919);
            }

            TurnStarted?.Invoke();
        }

        /// <summary>The hint is ready: count it, turn to its side (solo) and put the striker on its spot.</summary>
        private void OnHintReady(ShotHint h)
        {
            int player = game != null ? game.CurrentPlayer : -1;
            if (player < 0 || !IsHuman(player) || !hints.TryUse(player))
            {
                hint.Cancel();
                return;
            }

            if (game.AnySeat && h.Shot.Seat != viewSeat)
            {
                viewSeat = h.Shot.Seat;
                cameraRig.Seat = viewSeat;
            }

            striker.PlaceAt(h.Shot.Seat, h.Shot.Offset);
            int left = hints.Left(player);
            bool pots = h.Pots;
            message.Set(() => Loc.T(pots ? "msg.hint" : "msg.hint.nopot", left));
            HintShown?.Invoke(h);
        }

        private void OnShotSettled()
        {
            if (game == null || game.BoardOver)
            {
                return;
            }

            StrokeOutcome outcome = game.ResolveStroke(runner.Simulation, runner.Simulation.Events);
            message.Set(() => MatchText.Describe(this, outcome));
            StrokeResolved?.Invoke(outcome);

            if (outcome.BoardOver)
            {
                striker.enabled = false;
                boardEndTimer = game is TrickShotGame && !outcome.MatchOver ? trickRetryPause : boardEndPause;
                BoardEnded?.Invoke(outcome);
                return;
            }

            BeginTurn();
        }

        private void Update()
        {
            if (debugKeys)
            {
                HandleDebugKeys();
            }

            if (game == null)
            {
                return;
            }

            WatchBoard();

            if (game.BoardOver)
            {
                // A missed trick shot comes back by itself for the next attempt.
                if (!game.MatchOver && (autoContinueBoards || game is TrickShotGame))
                {
                    boardEndTimer -= Time.deltaTime;
                    if (boardEndTimer <= 0)
                    {
                        ContinueToNextBoard();
                    }
                }

                return;
            }

            if (TurnTimeLimit > 0 && !runner.IsShotRunning && IsHuman(game.CurrentPlayer) && !HintThinking)
            {
                turnTimeLeft -= Time.deltaTime;
                if (turnTimeLeft <= 0)
                {
                    int player = game.CurrentPlayer;
                    game.PassTurn(runner.Simulation);
                    message.Set(() => IsYou(player) ? Loc.T("msg.timeout.you") : Loc.T("msg.timeout", NameOf(player)));
                    BeginTurn();
                }
            }
        }

        private void HandleDebugKeys()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null || game == null)
            {
                return;
            }

            if (kb.nKey.wasPressedThisFrame)
            {
                NewMatch();
                return;
            }

            if (kb.uKey.wasPressedThisFrame) SetControl(0, Next(ControlOf(0)));
            if (kb.iKey.wasPressedThisFrame) SetControl(1, Next(ControlOf(1)));
        }

        private static PlayerControl Next(PlayerControl c) => (PlayerControl)(((int)c + 1) % 4);
    }
}
