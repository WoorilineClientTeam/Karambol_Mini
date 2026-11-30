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
    /// lays out the next one. Draws a temporary on-screen scoreboard until the real UI (M6).
    /// </summary>
    public sealed class TurnManager : MonoBehaviour
    {
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private BoardCameraRig cameraRig;
        [SerializeField] private StrikerController striker;
        [SerializeField] private AiPlayer ai;
        [SerializeField] private RulesConfig rules = new RulesConfig();
        [SerializeField] private string[] playerNames = { "Player 1", "Player 2" };

        [Tooltip("Who plays each seat. U / I cycle player 1 / player 2 while playing.")]
        [SerializeField] private PlayerControl[] controls = { PlayerControl.Human, PlayerControl.AiNormal };

        [Tooltip("Changes every AI decision in a reproducible way; the same seed and moves replay the same match.")]
        [SerializeField] private int aiSeed = 12345;

        [Tooltip("Seconds per turn; the turn passes when it runs out. 0 turns the timer off.")]
        [SerializeField] private float turnTimeLimit = 30f;

        [Tooltip("How long the board result stays up before the next board is laid out.")]
        [SerializeField] private float boardEndPause = 3f;

        [SerializeField] private bool showScoreboard = true;

        private readonly StringBuilder text = new StringBuilder();
        private CarromGame game;
        private float turnTimeLeft;
        private float boardEndTimer;
        private string lastMessage = "";
        private int turnCounter;

        public CarromGame Game => game;
        public float TurnTimeLeft => turnTimeLeft;
        public string LastMessage => lastMessage;
        public bool AiThinking => ai != null && ai.IsThinking;

        public PlayerControl ControlOf(int player) => player < controls.Length ? controls[player] : PlayerControl.Human;

        public bool IsHuman(int player) => ControlOf(player) == PlayerControl.Human;

        /// <summary>Changes who plays a seat; takes over at once if it is that player's turn.</summary>
        public void SetControl(int player, PlayerControl control)
        {
            if (controls.Length < CarromGame.PlayerCount)
            {
                System.Array.Resize(ref controls, CarromGame.PlayerCount);
            }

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
            NewMatch();
        }

        public void NewMatch()
        {
            if (runner.IsShotRunning)
            {
                return;
            }

            if (ai != null) ai.Cancel();
            game = new CarromGame(rules);
            boardEndTimer = 0;
            turnCounter = 0;
            runner.ResetBoard();
            lastMessage = $"{Name(game.CurrentPlayer)} breaks with white.";
            BeginTurn();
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
                return;
            }

            striker.enabled = false;
            AiDifficulty difficulty = control == PlayerControl.AiEasy ? AiDifficulty.Easy
                : control == PlayerControl.AiHard ? AiDifficulty.Hard
                : AiDifficulty.Normal;
            ai.BeginTurn(game, difficulty, aiSeed + turnCounter * 7919);
        }

        private void OnShotSettled()
        {
            if (game == null || game.BoardOver)
            {
                return;
            }

            StrokeOutcome outcome = game.ResolveStroke(runner.Simulation, runner.Simulation.Events);
            lastMessage = Describe(outcome);

            if (outcome.BoardOver)
            {
                striker.enabled = false;
                boardEndTimer = game.MatchOver ? 0 : boardEndPause;
                return;
            }

            BeginTurn();
        }

        private void Update()
        {
            if (game == null)
            {
                return;
            }

            Keyboard kb = Keyboard.current;
            if (kb != null && kb.nKey.wasPressedThisFrame)
            {
                NewMatch();
                return;
            }

            if (kb != null && kb.uKey.wasPressedThisFrame) SetControl(0, Next(ControlOf(0)));
            if (kb != null && kb.iKey.wasPressedThisFrame) SetControl(1, Next(ControlOf(1)));

            if (game.BoardOver)
            {
                if (!game.MatchOver && boardEndTimer > 0)
                {
                    boardEndTimer -= Time.deltaTime;
                    if (boardEndTimer <= 0)
                    {
                        game.StartNextBoard();
                        runner.ResetBoard();
                        lastMessage = $"Board {game.BoardNumber}: {Name(game.CurrentPlayer)} breaks with white.";
                        BeginTurn();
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
                    lastMessage = $"{Name(player)} ran out of time.";
                    BeginTurn();
                }
            }
        }

        private string Name(int player) => player < playerNames.Length ? playerNames[player] : $"Player {player + 1}";

        private static PlayerControl Next(PlayerControl c) => (PlayerControl)(((int)c + 1) % 4);

        private static string Label(PlayerControl c) => c switch
        {
            PlayerControl.AiEasy => "AI easy",
            PlayerControl.AiNormal => "AI normal",
            PlayerControl.AiHard => "AI hard",
            _ => "human",
        };

        private string Describe(StrokeOutcome o)
        {
            text.Clear();
            text.Append(Name(o.Player));

            if (o.OwnPocketed + o.OpponentPocketed == 0 && !o.QueenPocketed && !o.StrikerPocketed)
            {
                text.Append(" pocketed nothing.");
            }
            else
            {
                text.Append(" pocketed");
                if (o.OwnPocketed > 0) text.Append(' ').Append(o.OwnPocketed).Append(' ').Append(o.Color);
                if (o.OpponentPocketed > 0) text.Append(' ').Append(o.OpponentPocketed).Append(' ').Append(o.Color == DiscKind.White ? DiscKind.Black : DiscKind.White);
                if (o.QueenPocketed) text.Append(" the queen");
                if (o.StrikerPocketed) text.Append(" the striker");
                text.Append('.');
            }

            if (o.Foul == FoulKind.StrikerPocketed) text.Append(" Foul: striker pocketed.");
            if (o.Foul == FoulKind.LastCoinBeforeQueen) text.Append(" Foul: last coin before the queen.");
            if (o.Returned.Count > 0) text.Append(' ').Append(o.Returned.Count).Append(" back to the centre.");
            if (o.PenaltyOwed) text.Append(" Owes a penalty coin.");
            if (o.DuesPaid > 0) text.Append(" Paid ").Append(o.DuesPaid).Append(" owed coin.");
            if (o.QueenAwaitingCover) text.Append(" Cover the queen next!");
            if (o.QueenCovered) text.Append(" Queen covered.");
            if (o.QueenReturned) text.Append(" Queen back to the centre.");

            if (o.BoardOver)
            {
                text.Append("\n").Append(Name(o.BoardWinner)).Append(" wins the board: +").Append(o.BoardPoints);
                if (o.QueenBonus) text.Append(" (incl. queen)");
                if (o.MatchOver) text.Append("\n").Append(Name(o.MatchWinner)).Append(" wins the match! Press N for a new match.");
            }
            else
            {
                text.Append(o.TurnContinues ? " Plays again." : $" {Name(game.CurrentPlayer)} to play.");
            }

            return text.ToString();
        }

        private void OnGUI()
        {
            if (!showScoreboard || game == null)
            {
                return;
            }

            var sb = new StringBuilder();
            sb.Append("Board ").Append(game.BoardNumber).Append("   first to ").Append(rules.TargetScore).AppendLine();
            for (int p = 0; p < CarromGame.PlayerCount; p++)
            {
                sb.Append(p == game.CurrentPlayer && !game.BoardOver ? "> " : "   ");
                sb.Append(Name(p)).Append(" (").Append(game.ColorOf(p)).Append(", ").Append(Label(ControlOf(p))).Append(")  ").Append(game.Score(p));
                if (game.Owed(p) > 0) sb.Append("   owes ").Append(game.Owed(p));
                sb.AppendLine();
            }

            sb.Append("Queen: ");
            switch (game.Queen)
            {
                case QueenStatus.OnBoard: sb.Append("on the board"); break;
                case QueenStatus.AwaitingCover: sb.Append(Name(game.QueenPlayer)).Append(" must cover"); break;
                default: sb.Append("covered by ").Append(Name(game.QueenPlayer)); break;
            }

            sb.AppendLine();
            if (AiThinking)
            {
                sb.Append(Name(game.CurrentPlayer)).AppendLine(" is thinking...");
            }
            else if (turnTimeLimit > 0 && !game.BoardOver && IsHuman(game.CurrentPlayer))
            {
                sb.Append("Time: ").Append(Mathf.CeilToInt(Mathf.Max(0, turnTimeLeft))).AppendLine("s");
            }

            sb.AppendLine().Append(lastMessage).AppendLine().Append("N: new match   U / I: who plays P1 / P2");

            float scale = Mathf.Max(1f, Screen.height / 1080f);
            var style = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.UpperLeft,
                fontSize = Mathf.RoundToInt(15 * scale),
                wordWrap = true,
                padding = new RectOffset(10, 10, 8, 8),
            };
            float width = 340 * scale;
            var content = new GUIContent(sb.ToString());
            float height = style.CalcHeight(content, width);
            GUI.Box(new Rect(Screen.width - width - 10, 10, width, height), content, style);
        }
    }
}
