using System.Collections.Generic;
using Karambol.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Karambol.Game
{
    /// <summary>
    /// The game's screens (menu, HUD, pause, settings, results) on one UI Toolkit document, and the flow
    /// between them: the menu starts a match on <see cref="TurnManager"/>, pause stops time, results wait
    /// for the player before the next board.
    /// <para>
    /// Also keeps the camera fitting the board between the HUD bars, keeps the UI inside the screen's safe
    /// area, and stops presses on the UI from reaching the striker.
    /// </para>
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class GameUi : MonoBehaviour
    {
        [SerializeField] private TurnManager turns;
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private BoardCameraRig cameraRig;
        [SerializeField] private AimGuideView aimGuide;
        [SerializeField] private GameAudio gameAudio;
        [SerializeField] private GreyboxDebugController debugController;

        [Tooltip("Seconds a banner (\"Queen covered!\", \"Your turn\") stays up.")]
        [SerializeField] private float bannerTime = 1.3f;

        private enum Screen
        {
            Menu,
            Playing,
            Paused,
            Settings,
            Result,
        }

        private const int OpponentComputer = 0;
        private const int OpponentFriend = 1;
        private const int OpponentWatch = 2;
        private static readonly string[] Levels = { "Easy", "Normal", "Hard" };

        private UIDocument document;
        private VisualElement root;
        private VisualElement safe;
        private VisualElement hud;
        private VisualElement topBar;
        private VisualElement bottomBar;
        private VisualElement menu;
        private VisualElement pause;
        private VisualElement settings;
        private VisualElement result;
        private Label banner;

        private readonly VisualElement[] playerPanels = new VisualElement[2];
        private readonly VisualElement[] chips = new VisualElement[2];
        private readonly Label[] names = new Label[2];
        private readonly Label[] details = new Label[2];
        private readonly Label[] scores = new Label[2];
        private Label boardLabel;
        private Label queenLabel;
        private VisualElement queenPill;
        private Label status;
        private Label message;
        private VisualElement timerTrack;
        private VisualElement timerFill;

        private readonly List<Button> opponentButtons = new List<Button>();
        private readonly List<Button> difficultyButtons = new List<Button>();
        private readonly List<Button> lengthButtons = new List<Button>();
        private VisualElement difficultyGroup;
        private Label difficultyLabel;

        private Button soundToggle;
        private Button vibrationToggle;
        private Button guideToggle;
        private Button timerToggle;
        private Button debugToggle;
        private Slider volumeSlider;

        private Label resultTitle;
        private Label resultDetail;
        private readonly Label[] resultNames = new Label[2];
        private readonly Label[] resultScores = new Label[2];
        private Button resultNext;

        /// <summary>Shown before the coin count, e.g. the computer's level.</summary>
        private readonly string[] playerTags = { "", "" };

        private Screen screen = Screen.Menu;
        private Screen settingsReturn = Screen.Menu;
        private int opponent;
        private int difficulty;
        private int matchLength;
        private float bannerTimer;
        private int lastTurnPlayer = -1;
        private Rect lastSafeArea;
        private Vector2 lastScreenSize;

        private void OnEnable()
        {
            document = GetComponent<UIDocument>();
            root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            Bind();

            turns.TurnStarted += OnTurnStarted;
            turns.StrokeResolved += OnStrokeResolved;
            turns.BoardEnded += OnBoardEnded;
            GameSettings.Changed += ApplySettings;
            StrikerController.PointerBlocked = IsPointerOverUi;

            opponent = Mathf.Clamp(GameSettings.LastOpponent, 0, 2);
            difficulty = Mathf.Clamp(GameSettings.LastDifficulty, 0, 2);
            matchLength = Mathf.Clamp(GameSettings.LastMatchLength, 0, 1);
        }

        private void Start()
        {
            // After every Awake, so the board, the AI and the aim guide are ready.
            ApplySettings();
            ShowMenu();
        }

        private void OnDisable()
        {
            turns.TurnStarted -= OnTurnStarted;
            turns.StrokeResolved -= OnStrokeResolved;
            turns.BoardEnded -= OnBoardEnded;
            GameSettings.Changed -= ApplySettings;
            if (StrikerController.PointerBlocked == IsPointerOverUi)
            {
                StrikerController.PointerBlocked = null;
            }

            Time.timeScale = 1;
        }

        // ---------- binding ----------

        private void Bind()
        {
            safe = root.Q("safe");
            hud = root.Q("hud");
            topBar = root.Q("top-bar");
            bottomBar = root.Q("bottom-bar");
            menu = root.Q("menu");
            pause = root.Q("pause");
            settings = root.Q("settings");
            result = root.Q("result");
            banner = root.Q<Label>("banner");

            for (int p = 0; p < 2; p++)
            {
                playerPanels[p] = root.Q($"p{p}");
                chips[p] = root.Q($"p{p}-chip");
                names[p] = root.Q<Label>($"p{p}-name");
                details[p] = root.Q<Label>($"p{p}-detail");
                scores[p] = root.Q<Label>($"p{p}-score");
                resultNames[p] = root.Q<Label>($"result-p{p}-name");
                resultScores[p] = root.Q<Label>($"result-p{p}-score");
            }

            boardLabel = root.Q<Label>("board-label");
            queenLabel = root.Q<Label>("queen-label");
            queenPill = root.Q(className: "queen-pill");
            status = root.Q<Label>("status");
            message = root.Q<Label>("message");
            timerTrack = root.Q("timer-track");
            timerFill = root.Q("timer-fill");

            BindSegments("opponent", opponentButtons, i => { opponent = i; GameSettings.LastOpponent = i; RefreshMenu(); });
            BindSegments("difficulty", difficultyButtons, i => { difficulty = i; GameSettings.LastDifficulty = i; RefreshMenu(); });
            BindSegments("match-length", lengthButtons, i => { matchLength = i; GameSettings.LastMatchLength = i; RefreshMenu(); });
            difficultyGroup = root.Q("difficulty");
            difficultyLabel = root.Q<Label>("difficulty-label");

            Click("play-button", StartGame);
            Click("menu-settings-button", () => OpenSettings(Screen.Menu));
            Click("quit-button", Quit);
            Click("pause-button", Pause);
            Click("resume-button", Resume);
            Click("restart-button", Restart);
            Click("pause-settings-button", () => OpenSettings(Screen.Paused));
            Click("leave-button", ShowMenu);
            Click("settings-back-button", CloseSettings);
            Click("result-menu-button", ShowMenu);
            resultNext = Click("result-next-button", NextFromResult);

            soundToggle = Click("sound-toggle", () => GameSettings.Sound = !GameSettings.Sound);
            vibrationToggle = Click("vibration-toggle", () => GameSettings.Vibration = !GameSettings.Vibration);
            guideToggle = Click("guide-toggle", () => GameSettings.AimGuide = !GameSettings.AimGuide);
            timerToggle = Click("timer-toggle", () => GameSettings.TurnTimer = !GameSettings.TurnTimer);
            debugToggle = Click("debug-toggle", () => GameSettings.DebugInfo = !GameSettings.DebugInfo);
            volumeSlider = root.Q<Slider>("volume-slider");
            volumeSlider.RegisterValueChangedCallback(e => GameSettings.Volume = e.newValue);

            resultTitle = root.Q<Label>("result-title");
            resultDetail = root.Q<Label>("result-detail");

#if UNITY_WEBGL || UNITY_IOS
            root.Q<Button>("quit-button").AddToClassList("hidden");
#endif
        }

        private Button Click(string name, System.Action action)
        {
            Button b = root.Q<Button>(name);
            b.clicked += () =>
            {
                if (gameAudio != null) gameAudio.PlayUi();
                action();
            };
            return b;
        }

        private void BindSegments(string groupName, List<Button> list, System.Action<int> select)
        {
            root.Q(groupName).Query<Button>().ForEach(list.Add);
            for (int i = 0; i < list.Count; i++)
            {
                int index = i;
                list[i].clicked += () =>
                {
                    if (gameAudio != null) gameAudio.PlayUi();
                    select(index);
                };
            }
        }

        // ---------- screens ----------

        private void Show(Screen s)
        {
            screen = s;
            SetVisible(menu, s == Screen.Menu);
            SetVisible(hud, s != Screen.Menu && !(s == Screen.Settings && settingsReturn == Screen.Menu));
            SetVisible(pause, s == Screen.Paused);
            SetVisible(settings, s == Screen.Settings);
            SetVisible(result, s == Screen.Result);
            Time.timeScale = s == Screen.Paused || (s == Screen.Settings && settingsReturn == Screen.Paused) ? 0 : 1;
        }

        private static void SetVisible(VisualElement e, bool visible) => e.EnableInClassList("hidden", !visible);

        private void ShowMenu()
        {
            turns.StopMatch();
            Show(Screen.Menu);
            RefreshMenu();
            HideBanner();
        }

        private void RefreshMenu()
        {
            Select(opponentButtons, opponent);
            Select(difficultyButtons, difficulty);
            Select(lengthButtons, matchLength);
            bool friend = opponent == OpponentFriend;
            difficultyGroup.EnableInClassList("disabled", friend);
            difficultyGroup.SetEnabled(!friend);
            difficultyLabel.text = opponent == OpponentWatch ? "Computer level (both sides)" : "Computer level";
        }

        private static void Select(List<Button> buttons, int index)
        {
            for (int i = 0; i < buttons.Count; i++)
            {
                buttons[i].EnableInClassList("selected", i == index);
            }
        }

        private void StartGame()
        {
            PlayerControl ai = difficulty == 0 ? PlayerControl.AiEasy : difficulty == 2 ? PlayerControl.AiHard : PlayerControl.AiNormal;
            bool quick = matchLength == 0;
            turns.AutoContinueBoards = opponent == OpponentWatch;
            lastTurnPlayer = -1;

            // Names stay short for narrow portrait screens; the computer's level goes in the detail line.
            switch (opponent)
            {
                case OpponentFriend:
                    playerTags[0] = playerTags[1] = "";
                    turns.StartMatch(PlayerControl.Human, PlayerControl.Human, "Player 1", "Player 2", quick);
                    break;
                case OpponentWatch:
                    playerTags[0] = playerTags[1] = Levels[difficulty];
                    turns.StartMatch(ai, ai, "Computer 1", "Computer 2", quick);
                    break;
                default:
                    playerTags[0] = "";
                    playerTags[1] = Levels[difficulty];
                    turns.StartMatch(PlayerControl.Human, ai, "You", "Computer", quick);
                    break;
            }

            Show(Screen.Playing);
        }

        private void Pause()
        {
            if (screen == Screen.Playing)
            {
                Show(Screen.Paused);
            }
        }

        private void Resume() => Show(Screen.Playing);

        private void Restart()
        {
            Show(Screen.Playing);
            lastTurnPlayer = -1;
            turns.NewMatch();
        }

        private void OpenSettings(Screen from)
        {
            settingsReturn = from;
            Show(Screen.Settings);
        }

        private void CloseSettings() => Show(settingsReturn);

        private void NextFromResult()
        {
            if (turns.Game != null && turns.Game.MatchOver)
            {
                Restart();
                return;
            }

            Show(Screen.Playing);
            turns.ContinueToNextBoard();
        }

        private static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // ---------- settings ----------

        private void ApplySettings()
        {
            SetSwitch(soundToggle, GameSettings.Sound);
            SetSwitch(vibrationToggle, GameSettings.Vibration);
            SetSwitch(guideToggle, GameSettings.AimGuide);
            SetSwitch(timerToggle, GameSettings.TurnTimer);
            SetSwitch(debugToggle, GameSettings.DebugInfo);
            volumeSlider.SetValueWithoutNotify(GameSettings.Volume);
            volumeSlider.SetEnabled(GameSettings.Sound);

            Haptics.Enabled = GameSettings.Vibration;
            turns.TurnTimeLimit = GameSettings.TurnTimer ? 30 : 0;
            turns.DebugKeys = GameSettings.DebugInfo;
            if (aimGuide != null) aimGuide.ShowPrediction = GameSettings.AimGuide;
            if (gameAudio != null) gameAudio.Volume = GameSettings.Sound ? GameSettings.Volume : 0;
            if (debugController != null) debugController.enabled = GameSettings.DebugInfo;
        }

        private static void SetSwitch(Button b, bool on)
        {
            b.text = on ? "On" : "Off";
            b.EnableInClassList("on", on);
        }

        // ---------- match events ----------

        private void OnTurnStarted()
        {
            CarromGame game = turns.Game;
            if (game == null || game.CurrentPlayer == lastTurnPlayer)
            {
                return;
            }

            lastTurnPlayer = game.CurrentPlayer;
            if (turns.IsHuman(game.CurrentPlayer))
            {
                ShowBanner(turns.NameOf(game.CurrentPlayer) == "You" ? "Your turn" : $"{turns.NameOf(game.CurrentPlayer)}'s turn");
            }
        }

        private void OnStrokeResolved(StrokeOutcome o)
        {
            if (o.Foul != FoulKind.None) ShowBanner("Foul!");
            else if (o.QueenCovered) ShowBanner("Queen covered!");
            else if (o.QueenAwaitingCover) ShowBanner("Cover the queen!");
            else if (o.QueenReturned) ShowBanner("Queen returned");
        }

        private void OnBoardEnded(StrokeOutcome o)
        {
            CarromGame game = turns.Game;
            string winner = turns.NameOf(o.BoardWinner);
            bool you = winner == "You";
            if (gameAudio != null) gameAudio.PlayBoardEnd(you || turns.IsHuman(o.BoardWinner));

            if (!o.MatchOver && turns.AutoContinueBoards)
            {
                ShowBanner($"{winner} wins the board");
                return;
            }

            resultTitle.text = o.MatchOver
                ? (you ? "You win!" : $"{winner} wins!")
                : (you ? "You win the board!" : $"{winner} wins the board");
            resultDetail.text = $"+{o.BoardPoints} point{(o.BoardPoints == 1 ? "" : "s")}{(o.QueenBonus ? " (queen included)" : "")}"
                + (o.MatchOver ? "" : $"   ·   board {game.BoardNumber} of up to {turns.MatchRules.MaxBoards}");
            for (int p = 0; p < 2; p++)
            {
                resultNames[p].text = turns.NameOf(p);
                resultScores[p].text = game.Score(p).ToString();
            }

            resultNext.text = o.MatchOver ? "Play again" : "Next board";
            Show(Screen.Result);
        }

        // ---------- per frame ----------

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                if (screen == Screen.Playing) Pause();
                else if (screen == Screen.Paused) Resume();
                else if (screen == Screen.Settings) CloseSettings();
            }

            UpdateLayout();
            if (screen != Screen.Menu)
            {
                RefreshHud();
            }

            if (bannerTimer > 0)
            {
                bannerTimer -= Time.unscaledDeltaTime;
                if (bannerTimer <= 0) HideBanner();
            }
        }

        private void RefreshHud()
        {
            CarromGame game = turns.Game;
            if (game == null)
            {
                return;
            }

            CarromSimulation sim = runner.Simulation;
            for (int p = 0; p < 2; p++)
            {
                DiscKind color = game.ColorOf(p);
                names[p].text = turns.NameOf(p);
                scores[p].text = game.Score(p).ToString();
                chips[p].EnableInClassList("white", color == DiscKind.White);
                chips[p].EnableInClassList("black", color == DiscKind.Black);
                int left = CountOnBoard(sim, color);
                int owed = game.Owed(p);
                string tag = playerTags[p].Length > 0 ? playerTags[p] + " · " : "";
                details[p].text = owed > 0 ? $"{tag}{left} left · owes {owed}" : $"{tag}{left} left";
                details[p].EnableInClassList("warn", owed > 0);
                playerPanels[p].EnableInClassList("active", !game.BoardOver && game.CurrentPlayer == p);
            }

            boardLabel.text = turns.MatchRules.MaxBoards == 1 ? "Quick match" : $"Board {game.BoardNumber} · to {turns.MatchRules.TargetScore}";
            switch (game.Queen)
            {
                case QueenStatus.OnBoard:
                    queenLabel.text = "Queen on board";
                    break;
                case QueenStatus.AwaitingCover:
                    queenLabel.text = "Cover the queen!";
                    break;
                default:
                    queenLabel.text = $"Queen: {ShortName(game.QueenPlayer)}";
                    break;
            }

            queenPill.EnableInClassList("alert", game.Queen == QueenStatus.AwaitingCover);

            int current = game.CurrentPlayer;
            bool human = turns.IsHuman(current);
            if (game.BoardOver)
            {
                status.text = "Board over";
            }
            else if (runner.IsShotRunning)
            {
                status.text = " ";
            }
            else if (turns.AiThinking)
            {
                status.text = $"{turns.NameOf(current)} is thinking…";
            }
            else if (!human)
            {
                status.text = $"{turns.NameOf(current)} is aiming…";
            }
            else
            {
                status.text = turns.NameOf(current) == "You" ? "Your turn: pull back the striker" : $"{turns.NameOf(current)}: your turn";
            }

            message.text = turns.LastMessage;

            bool timer = human && turns.TurnTimeLimit > 0 && !game.BoardOver;
            timerTrack.style.visibility = timer ? Visibility.Visible : Visibility.Hidden;
            if (timer)
            {
                float fraction = Mathf.Clamp01(turns.TurnTimeLeft / turns.TurnTimeLimit);
                timerFill.style.width = Length.Percent(fraction * 100);
                timerFill.EnableInClassList("low", turns.TurnTimeLeft <= 5);
            }
        }

        private string ShortName(int player)
        {
            string n = turns.NameOf(player);
            int paren = n.IndexOf(" (", System.StringComparison.Ordinal);
            return paren > 0 ? n.Substring(0, paren) : n;
        }

        private static int CountOnBoard(CarromSimulation sim, DiscKind kind)
        {
            int n = 0;
            for (int i = 0; i < sim.DiscCount; i++)
            {
                if (sim[i].Kind == kind && sim[i].IsOnBoard) n++;
            }

            return n;
        }

        private void ShowBanner(string text)
        {
            banner.text = text;
            banner.AddToClassList("show");
            bannerTimer = bannerTime;
        }

        private void HideBanner()
        {
            banner.RemoveFromClassList("show");
            bannerTimer = 0;
        }

        // ---------- layout ----------

        private void UpdateLayout()
        {
            Vector2 size = new Vector2(UnityEngine.Screen.width, UnityEngine.Screen.height);
            Rect safeArea = UnityEngine.Screen.safeArea;
            if (size != lastScreenSize || safeArea != lastSafeArea)
            {
                lastScreenSize = size;
                lastSafeArea = safeArea;
                root.EnableInClassList("compact", size.x > size.y);
                ApplySafeArea(safeArea, size);
            }

            // Fit the board between the HUD bars while they are showing.
            float height = root.layout.height;
            bool bars = !hud.ClassListContains("hidden") && height > 0 && !float.IsNaN(height);
            float top = bars ? topBar.worldBound.yMax / height : 0;
            float bottom = bars ? (height - bottomBar.worldBound.yMin) / height : 0;
            cameraRig.SetScreenInsets(Mathf.Clamp(top, 0, 0.45f), Mathf.Clamp(bottom, 0, 0.45f));
        }

        private void ApplySafeArea(Rect safeArea, Vector2 size)
        {
            IPanel panel = root.panel;
            if (panel == null || size.x <= 0 || size.y <= 0)
            {
                return;
            }

            // Screen space has its origin at the bottom left; panel space at the top left.
            Vector2 topLeft = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(safeArea.xMin, size.y - safeArea.yMax));
            Vector2 bottomRight = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(safeArea.xMax, size.y - safeArea.yMin));
            Vector2 full = RuntimePanelUtils.ScreenToPanel(panel, size);
            safe.style.left = topLeft.x;
            safe.style.top = topLeft.y;
            safe.style.right = full.x - bottomRight.x;
            safe.style.bottom = full.y - bottomRight.y;
        }

        /// <summary>True when a screen position (pixels, origin bottom left) is over an interactive part of the UI.</summary>
        private bool IsPointerOverUi(Vector2 screenPosition)
        {
            IPanel panel = root?.panel;
            if (panel == null)
            {
                return false;
            }

            Vector2 p = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screenPosition.x, UnityEngine.Screen.height - screenPosition.y));
            return panel.Pick(p) != null;
        }
    }
}
