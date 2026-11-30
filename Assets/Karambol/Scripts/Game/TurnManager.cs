using System;
using System.Text;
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
    /// Runs a local two-player match: applies the rules after each stroke, hands the turn over (turning the
    /// camera to the next player's seat) to a human or the AI, runs the turn timer for humans, scores boards and
    /// lays out the next one. The UI listens to its events and calls <see cref="ContinueToNextBoard"/>.
    /// </summary>
    public sealed class TurnManager : MonoBehaviour
    {
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private BoardCameraRig cameraRig;
        [SerializeField] private StrikerController striker;
        [SerializeField] private AiPlayer ai;
        [SerializeField] private RulesConfig rules = new RulesConfig();
        [SerializeField] private string[] playerNames = { "Player 1", "Player 2" };

        [Tooltip("Who plays each seat. With debug keys on, U / I cycle player 1 / player 2.")]
        [SerializeField] private PlayerControl[] controls = { PlayerControl.Human, PlayerControl.AiNormal };

        [Tooltip("Changes every AI decision in a reproducible way; the same seed and moves replay the same match.")]
        [SerializeField] private int aiSeed = 12345;

        [Tooltip("Seconds per turn; the turn passes when it runs out. 0 turns the timer off.")]
        [SerializeField] private float turnTimeLimit = 30f;

        [Tooltip("Start a match as soon as the scene plays (for testing without the menu).")]
        [SerializeField] private bool startMatchOnPlay = true;

        [Tooltip("Lay out the next board by itself after this pause, instead of waiting for ContinueToNextBoard.")]
        [SerializeField] private bool autoContinueBoards = true;
        [SerializeField] private float boardEndPause = 3f;

        [Tooltip("N: new match, U / I: who plays each seat.")]
        [SerializeField] private bool debugKeys = true;

        [Tooltip("Old text scoreboard, kept for testing without the UI.")]
        [SerializeField] private bool showScoreboard;

        private readonly StringBuilder text = new StringBuilder();
        private CarromGame game;
        private RulesConfig matchRules;
        private float turnTimeLeft;
        private float boardEndTimer;
        private string lastMessage = "";
        private int turnCounter;

        /// <summary>A new turn began (after a stroke, a timeout or a new board).</summary>
        public event Action TurnStarted;

        /// <summary>The rules were applied to a stroke.</summary>
        public event Action<StrokeOutcome> StrokeResolved;

        /// <summary>A board ended (the outcome says who won, and whether the match is over).</summary>
        public event Action<StrokeOutcome> BoardEnded;

        public CarromGame Game => game;
        public bool IsMatchActive => game != null;
        public RulesConfig MatchRules => matchRules ?? rules;
        public float TurnTimeLeft => turnTimeLeft;
        public string LastMessage => lastMessage;
        public bool AiThinking => ai != null && ai.IsThinking;
        public bool WaitingForNextBoard => game != null && game.BoardOver && !game.MatchOver && !autoContinueBoards;

        public float TurnTimeLimit
        {
            get => turnTimeLimit;
            set => turnTimeLimit = Mathf.Max(0, value);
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

        public PlayerControl ControlOf(int player) => player < controls.Length ? controls[player] : PlayerControl.Human;

        public bool IsHuman(int player) => ControlOf(player) == PlayerControl.Human;

        public string NameOf(int player) => player < playerNames.Length ? playerNames[player] : $"Player {player + 1}";

        /// <summary>Changes who plays a seat; takes over at once if it is that player's turn.</summary>
        public void SetControl(int player, PlayerControl control)
        {
            EnsureSeats();
            controls[player] = control;
            if (game != null && !game.BoardOver && game.CurrentPlayer == player && !runner.IsShotRunning)
            {
                BeginTurn();
            }
        }

        private void OnEnable()
        {
            runner.ShotSettled += OnShotSettled;
        }

        private void OnDisable()
        {
            runner.ShotSettled -= OnShotSettled;
        }

        private void Start()
        {
            if (startMatchOnPlay)
            {
                NewMatch();
            }
            else
            {
                striker.enabled = false;
            }
        }

        /// <summary>Starts a match with these players. A quick match is a single board.</summary>
        public void StartMatch(PlayerControl player1, PlayerControl player2, string name1, string name2, bool quickMatch)
        {
            EnsureSeats();
            controls[0] = player1;
            controls[1] = player2;
            playerNames = new[] { name1, name2 };
            matchRules = rules.Clone();
            if (quickMatch)
            {
                matchRules.MaxBoards = 1;
            }

            NewMatch();
        }

        /// <summary>Starts again with the same players and rules.</summary>
        public void NewMatch()
        {
            if (runner.IsShotRunning)
            {
                runner.Simulation.StopAllDiscs();
            }

            if (ai != null) ai.Cancel();
            game = new CarromGame(matchRules ?? rules);
            boardEndTimer = 0;
            turnCounter = 0;
            runner.ResetBoard();
            lastMessage = $"{NameOf(game.CurrentPlayer)} {Verb(game.CurrentPlayer, "breaks", "break")} with white.";
            BeginTurn();
        }

        /// <summary>Leaves the match (back to the menu): nobody plays, the board is laid out fresh.</summary>
        public void StopMatch()
        {
            if (ai != null) ai.Cancel();
            striker.enabled = false;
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
            runner.ResetBoard();
            lastMessage = $"Board {game.BoardNumber}: {NameOf(game.CurrentPlayer)} {Verb(game.CurrentPlayer, "breaks", "break")} with white.";
            BeginTurn();
        }

        private void EnsureSeats()
        {
            if (controls.Length < CarromGame.PlayerCount)
            {
                Array.Resize(ref controls, CarromGame.PlayerCount);
            }
        }

        private void BeginTurn()
        {
            cameraRig.Seat = game.CurrentSeat;
            turnTimeLeft = turnTimeLimit;
            turnCounter++;

            PlayerControl control = ControlOf(game.CurrentPlayer);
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
                ai.BeginTurn(game, difficulty, aiSeed + turnCounter * 7919);
            }

            TurnStarted?.Invoke();
        }

        private void OnShotSettled()
        {
            if (game == null || game.BoardOver)
            {
                return;
            }

            StrokeOutcome outcome = game.ResolveStroke(runner.Simulation, runner.Simulation.Events);
            lastMessage = Describe(outcome);
            StrokeResolved?.Invoke(outcome);

            if (outcome.BoardOver)
            {
                striker.enabled = false;
                boardEndTimer = boardEndPause;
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

            if (game.BoardOver)
            {
                if (!game.MatchOver && autoContinueBoards)
                {
                    boardEndTimer -= Time.deltaTime;
                    if (boardEndTimer <= 0)
                    {
                        ContinueToNextBoard();
                    }
                }

                return;
            }

            if (turnTimeLimit > 0 && !runner.IsShotRunning && IsHuman(game.CurrentPlayer))
            {
                turnTimeLeft -= Time.deltaTime;
                if (turnTimeLeft <= 0)
                {
                    int player = game.CurrentPlayer;
                    game.PassTurn(runner.Simulation);
                    lastMessage = $"{NameOf(player)} ran out of time.";
                    BeginTurn();
                }
            }
        }

        private void HandleDebugKeys()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null)
            {
                return;
            }

            if (kb.nKey.wasPressedThisFrame)
            {
                NewMatch();
                return;
            }

            if (game == null)
            {
                return;
            }

            if (kb.uKey.wasPressedThisFrame) SetControl(0, Next(ControlOf(0)));
            if (kb.iKey.wasPressedThisFrame) SetControl(1, Next(ControlOf(1)));
        }

        private static PlayerControl Next(PlayerControl c) => (PlayerControl)(((int)c + 1) % 4);

        private static string Label(PlayerControl c) => c switch
        {
            PlayerControl.AiEasy => "AI easy",
            PlayerControl.AiNormal => "AI normal",
            PlayerControl.AiHard => "AI hard",
            _ => "human",
        };

        /// <summary>One or two plain sentences about a stroke, for the message line.</summary>
        public string Describe(StrokeOutcome o)
        {
            text.Clear();
            string who = NameOf(o.Player);
            DiscKind theirs = o.Color == DiscKind.White ? DiscKind.Black : DiscKind.White;

            if (o.Foul == FoulKind.StrikerPocketed)
            {
                text.Append("Foul! ").Append(who).Append(" pocketed the striker");
                if (o.Returned.Count > 0) text.Append(", ").Append(Plural(o.Returned.Count, "coin")).Append(" back to the centre");
                if (o.PenaltyOwed) text.Append(", owes a coin");
                text.Append('.');
            }
            else if (o.Foul == FoulKind.LastCoinBeforeQueen)
            {
                text.Append("Foul! ").Append(who).Append(" pocketed the last coin before covering the queen.");
            }
            else if (o.OwnPocketed + o.OpponentPocketed == 0 && !o.QueenPocketed)
            {
                text.Append(who).Append(" missed.");
            }
            else
            {
                text.Append(who).Append(" pocketed");
                bool any = false;
                if (o.OwnPocketed > 0) { text.Append(' ').Append(Plural(o.OwnPocketed, o.Color.ToString().ToLowerInvariant())); any = true; }
                if (o.OpponentPocketed > 0) { text.Append(any ? " and " : " ").Append(Plural(o.OpponentPocketed, theirs.ToString().ToLowerInvariant())); any = true; }
                if (o.QueenPocketed) text.Append(any ? " and the queen" : " the queen");
                text.Append('.');
            }

            if (o.DuesPaid > 0) text.Append(" Paid back ").Append(Plural(o.DuesPaid, "owed coin")).Append('.');
            if (o.QueenAwaitingCover) text.Append(" Cover the queen now!");
            if (o.QueenCovered) text.Append(" Queen covered!");
            if (o.QueenReturned) text.Append(" The queen goes back.");

            if (!o.BoardOver)
            {
                text.Append(o.TurnContinues ? $" {who} {Verb(o.Player, "plays", "play")} again." : $" {NameOf(game.CurrentPlayer)} to play.");
            }

            return text.ToString();
        }

        private static string Plural(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";

        /// <summary>"You break" but "Player 2 breaks".</summary>
        private string Verb(int player, string third, string second) => NameOf(player) == "You" ? second : third;

        private void OnGUI()
        {
            if (!showScoreboard || game == null)
            {
                return;
            }

            var sb = new StringBuilder();
            sb.Append("Board ").Append(game.BoardNumber).Append("   first to ").Append(MatchRules.TargetScore).AppendLine();
            for (int p = 0; p < CarromGame.PlayerCount; p++)
            {
                sb.Append(p == game.CurrentPlayer && !game.BoardOver ? "> " : "   ");
                sb.Append(NameOf(p)).Append(" (").Append(game.ColorOf(p)).Append(", ").Append(Label(ControlOf(p))).Append(")  ").Append(game.Score(p));
                if (game.Owed(p) > 0) sb.Append("   owes ").Append(game.Owed(p));
                sb.AppendLine();
            }

            sb.Append("Queen: ").AppendLine(game.Queen.ToString());
            sb.AppendLine().Append(lastMessage);

            var style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, wordWrap = true, padding = new RectOffset(10, 10, 8, 8) };
            var content = new GUIContent(sb.ToString());
            float height = style.CalcHeight(content, 340);
            GUI.Box(new Rect(Screen.width - 350, 10, 340, height), content, style);
        }
    }
}
