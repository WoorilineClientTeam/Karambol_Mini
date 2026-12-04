using System.Collections.Generic;
using System.Linq;
using Karambol.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Karambol.Game.Online;
using Karambol.Core.Net;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;

namespace Karambol.Game
{
    /// <summary>
    /// The game's screens (menu, HUD, pause, settings, results) on one UI Toolkit document, and the flow
    /// between them. The menu picks the seats at the board (1, 2 or 4), the game (solo challenge; classic ICF or
    /// doubles; points), this device or the online test, and who sits in each seat (a person or the computer
    /// at a level), then starts the match on <see cref="TurnManager"/> or <see cref="OnlineMatchController"/>;
    /// the HUD and results read whichever is running through <see cref="IMatchView"/>.
    /// <para>
    /// Also keeps the camera fitting the board between the HUD bars, keeps the UI inside the screen's safe
    /// area, and stops presses on the UI from reaching the striker.
    /// </para>
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class GameUi : MonoBehaviour
    {
        [SerializeField] private TurnManager turns;
        [SerializeField] private OnlineMatchController online;
        [SerializeField] private SimulationRunner runner;
        [SerializeField] private BoardCameraRig cameraRig;

        [Tooltip("Where pockets are on screen, for score pop-ups (found in the scene when empty).")]
        [SerializeField] private BoardView boardView;

        [Tooltip("Board effects for moments the rules decide (queen covered, your turn); found in the scene when empty.")]
        [SerializeField] private BoardEffects boardEffects;
        [SerializeField] private AimGuideView aimGuide;
        [SerializeField] private GameAudio gameAudio;
        [SerializeField] private GameMusic gameMusic;
        [SerializeField] private GraphicsQuality graphicsQuality;
        [SerializeField] private GreyboxDebugController debugController;
        [SerializeField] private ShotDirector shotDirector;

        [Tooltip("Every UI font asset: the device's CJK font is added to their fallbacks, for players' names.")]
        [SerializeField] private FontAsset[] uiFonts;

        [Tooltip("Seconds a banner (\"Queen covered!\", \"Your turn\") stays up.")]
        [SerializeField] private float bannerTime = 1.3f;

        private enum Screen
        {
            Menu,
            Playing,
            Paused,
            Settings,
            Language,
            Online,
            Result,

            /// <summary>The result's last shot playing again (the board shows, the result card waits).</summary>
            Replay,

            /// <summary>How to play, opened from the menu or the pause card (see rulesReturn).</summary>
            Rules,

            /// <summary>Records and achievements, from the menu.</summary>
            Records,

            /// <summary>Striker and board looks, from the menu.</summary>
            Looks,

            /// <summary>The trick shots and their stars, from the menu.</summary>
            Tricks,
        }

        private static readonly string[] LevelKeys = { "level.easy", "level.normal", "level.hard" };
        private static readonly int[] SeatCounts = { 1, 2, 4 };

        /// <summary>Seconds left on a person's turn when they are warned.</summary>
        private const int TimeWarningSeconds = 10;

        private UIDocument document;
        private VisualElement root;
        private VisualElement safe;
        private VisualElement hud;
        private VisualElement topBar;
        private Button viewButton;
        private VisualElement viewMenu;
        private VisualElement viewMenuScrim;
        private Button viewReset;
        private readonly Button[] viewItems = new Button[4];
        private VisualElement bottomBar;
        private VisualElement menu;
        private VisualElement pause;
        private VisualElement settings;
        private VisualElement result;
        private VisualElement language;
        private VisualElement languageList;
        private Button languageButton;
        private Label banner;

        private VisualElement playersRow;
        private readonly List<SidePanel> sidePanels = new List<SidePanel>();
        private Label boardLabel;
        private Label queenLabel;
        private VisualElement queenPill;
        private Label status;
        private Label message;
        private VisualElement timerTrack;
        private VisualElement timerFill;
        private Button sideButton;
        private Button hintButton;
        private Button restartButton;

        private VisualElement onlineScreen;
        private VisualElement onlineChoose;
        private VisualElement onlineWait;
        private VisualElement onlineCodeBox;
        private VisualElement onlinePlayers;
        private Label onlineSummary;
        private Label onlineCode;
        private Label onlineStatus;
        private Label onlineStartNote;
        private TextField onlineCodeField;
        private Button onlineStart;
        private Button onlineBack;
        private Button onlineTestButton;
        private Button onlineReturn;
        private Button menuReturn;

        /// <summary>Shown on the online screen until the next action (e.g. the host left).</summary>
        private string onlineNotice;

        /// <summary>The nickname, in Settings and on the online screen.</summary>
        private readonly List<TextField> nicknameFields = new List<TextField>();

        private readonly List<Button> playersButtons = new List<Button>();
        private readonly List<Button> modeButtons = new List<Button>();
        private readonly List<Button> whereButtons = new List<Button>();
        private readonly List<Button> seatButtons = new List<Button>();
        private readonly List<Button> lengthButtons = new List<Button>();
        private VisualElement whereGroup;
        private VisualElement lengthGroup;
        private Label seatsLabel;
        private Label modeHelp;

        private Button soundToggle;
        private Button vibrationToggle;
        private Button guideToggle;
        private Button highlightsToggle;
        private Button shakeToggle;
        private Button timerToggle;
        private Button debugToggle;
        private Slider volumeSlider;
        private Button musicToggle;
        private Button graphicsToggle;
        private bool? appliedGraphics;
        private Slider musicSlider;
        private Slider powderSlider;
        private Label powderValue;
        private Button wearToggle;
        private float appliedPowder = float.NaN;
        private bool? appliedWear;

        private VisualElement resultTrophy;
        private Label resultTitle;
        private Label resultDetail;
        private VisualElement resultRows;
        private Button resultNext;
        private Button resultReplay;
        private Button resultAgain;

        // Replays: the match as it was before the last shot (so the highlight director judges the shot again), and when
        // the replay began (a tap straight after the button press is not a skip).
        private IMatch replayMatch;
        private float replayStarted;

        // Score pop-ups rising from pockets, and the last value each score or "left" label showed (to pop it on change).
        private readonly List<(Label label, float age, Vector2 at)> pops = new List<(Label, float, Vector2)>();
        private readonly Dictionary<VisualElement, int> lastShown = new Dictionary<VisualElement, int>();
        private IMatchView lastShownView;
        private const float PopSeconds = 0.95f;

        /// <summary>Shown before the coin count, e.g. a computer's level.</summary>
        private string[] playerTags = { "", "" };

        /// <summary>The local match's seats and mode, to rename the players when the language changes.</summary>
        private int[] matchSeats;
        private GameMode matchMode;

        private IMatchView view;
        private Screen screen = Screen.Menu;
        private Screen settingsReturn = Screen.Menu;
        private VisualElement rules;
        private VisualElement records;
        private VisualElement recordsList;
        private VisualElement looks;
        private VisualElement tricks;
        private VisualElement trickList;
        private Label trickNote;
        private Label trickTotal;
        private Label trickReward;
        private VisualElement looksStrikers;
        private VisualElement looksCoins;
        private VisualElement looksBoards;
        private Label looksNote;
        private Button emoteButton;
        private VisualElement emoteMenu;
        private float lastEmote = -10;
        private readonly Dictionary<Label, float> bubbles = new Dictionary<Label, float>();
        private Label toast;
        private float toastAge = -1;
        private float toastSeconds;

        // The day of the daily challenge being played (yyyymmdd), or 0; fouls by people here this match; whether the
        // stroke being played is a break.
        private int challengeDay;

        // The trick shot being played (index into TrickShots.All), or -1.
        private int trickIndex = -1;
        private int matchFouls;
        private bool strokeIsBreak;
        private Screen rulesReturn = Screen.Menu;
        private Button bigTextToggle;
        private Button leftHandToggle;
        private Button aimWidthButton;
        private static readonly string[] AimWidthKeys = { "aimwidth.thin", "aimwidth.normal", "aimwidth.thick" };
        private static readonly float[] AimWidthScales = { 0.65f, 1f, 1.6f };
        private int playersChoice;
        private int gameChoice;
        private bool playOnline;
        private MatchLength matchLength;

        /// <summary>Points games: a round (one board per player, the break moving on) instead of one board.</summary>
        private bool pointsRound;

        /// <summary>Seat setup for each board size (see <see cref="GameSettings.Seats"/>), by <see cref="playersChoice"/>.</summary>
        private readonly int[][] seatSetups = new int[3][];
        private float bannerTimer;
        private float lastTimeLeft;
        private int lastTurnPlayer = -1;
        private Rect lastSafeArea;
        private Vector2 lastScreenSize;

        /// <summary>"Seconds left" warnings given since the scene loaded (diagnostics and tests).</summary>
        public int TimeWarnings { get; private set; }

        private sealed class SidePanel
        {
            public VisualElement Root;
            public VisualElement Chip;
            public Label Name;
            public Label Detail;
            public Label Score;
        }

        private void OnEnable()
        {
            document = GetComponent<UIDocument>();
            InputSystem.onEvent += OnInputEvent;
            if (boardView == null) boardView = FindFirstObjectByType<BoardView>();
            if (boardEffects == null) boardEffects = FindFirstObjectByType<BoardEffects>();
            root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            SystemFontFallback.Attach(uiFonts);
            Loc.Init();
            Bind();
            AddCardTrim();
            Loc.Changed += OnLanguageChanged;
            ApplyLanguage();

            Subscribe(turns);
            Subscribe(online);
            if (shotDirector != null)
            {
                shotDirector.MatchSource = () => runner.IsReplaying ? replayMatch : view?.Match;
                shotDirector.Dropped += OnHighlightDropped;
            }

            runner.ShotStarted += OnRunnerShotStarted;
            runner.EventRaised += OnRunnerEvent;
            runner.ReplayFinished += OnReplayFinished;
            Records.Unlocked += OnAchievement;
            if (online != null) online.Emoted += OnEmoted;

            if (online != null)
            {
                online.Lobby.Changed += RefreshOnline;
                online.MatchBegan += OnOnlineMatchBegan;
                online.ConnectionLost += OnOnlineConnectionLost;
                online.TableMoved += OnOnlineTableMoved;

                // Closed mid-match last time: ask whether that match goes on (a button then offers to go back).
                if (OnlineLobby.MatchWasCut) online.Lobby.CheckReturn();
            }

            GameSettings.Changed += ApplySettings;
            StrikerController.PointerBlocked = IsPointerOverUi;
            cameraRig.PresetChanged += OnPresetChanged;

            GameSettings.MigrateMenu();
            playersChoice = Mathf.Clamp(GameSettings.LastPlayers, 0, 2);
            gameChoice = Mathf.Clamp(GameSettings.LastGame, 0, 1);
            playOnline = GameSettings.PlayOnline;
            matchLength = GameSettings.LastMatchLength;
            pointsRound = GameSettings.PointsRound;
            for (int i = 0; i < SeatCounts.Length; i++) seatSetups[i] = GameSettings.Seats(SeatCounts[i]);
        }

        private void Start()
        {
            // After every Awake, so the board, the AI and the aim guide are ready.
            ApplySettings();
            cameraRig.SetPreset((CameraPreset)Mathf.Clamp(GameSettings.CameraView, 0, 3));
            ShowMenu();
            ShowSplash();
        }

        // ---------- view list ----------

        private bool ViewMenuOpen => viewMenu != null && !viewMenu.ClassListContains("hidden");

        private void ToggleViewMenu()
        {
            if (ViewMenuOpen) CloseViewMenu();
            else OpenViewMenu();
        }

        /// <summary>
        /// Drops the view list from the view button into the space above the board: the four views (the current
        /// one ticked) and, after the view was zoomed or turned by hand, "Reset view".
        /// </summary>
        private void OpenViewMenu()
        {
            if (screen != Screen.Playing)
            {
                return;
            }

            for (int i = 0; i < viewItems.Length; i++)
            {
                viewItems[i].EnableInClassList("selected", (int)cameraRig.Preset == i);
            }

            SetVisible(viewReset, cameraRig.IsAdjusted);
            Rect button = viewButton.worldBound, area = hud.worldBound;
            viewMenu.style.top = topBar.worldBound.yMax - area.y + 10;
            // Hanging from the button: right-aligned to it, or left-aligned when the buttons are on the left.
            if (GameSettings.LeftHanded)
            {
                viewMenu.style.left = Mathf.Max(8, button.xMin - area.x);
                viewMenu.style.right = StyleKeyword.Auto;
            }
            else
            {
                viewMenu.style.right = Mathf.Max(8, area.xMax - button.xMax);
                viewMenu.style.left = StyleKeyword.Auto;
            }
            SetVisible(viewMenuScrim, true);
            SetVisible(viewMenu, true);
            viewButton.AddToClassList("open");
        }

        private void CloseViewMenu()
        {
            if (viewMenu == null) return;
            SetVisible(viewMenu, false);
            SetVisible(viewMenuScrim, false);
            viewButton.RemoveFromClassList("open");
        }

        /// <summary>A view from the list (the current one again clears zoom and turns).</summary>
        private void ChooseView(CameraPreset preset)
        {
            CloseViewMenu();
            cameraRig.SetPreset(preset);
        }

        private void OnPresetChanged(CameraPreset preset)
        {
            if (GameSettings.CameraView != (int)preset)
            {
                GameSettings.CameraView = (int)preset;
            }

            if (screen == Screen.Playing)
            {
                string name = Loc.T(preset switch
                {
                    CameraPreset.Top => "view.top",
                    CameraPreset.Low => "view.low",
                    CameraPreset.Side => "view.side",
                    _ => "view.standard",
                });
                ShowBanner(Loc.T("banner.view", name));
            }
        }

        private void OnDisable()
        {
            InputSystem.onEvent -= OnInputEvent;
            Unsubscribe(turns);
            Unsubscribe(online);
            if (shotDirector != null) shotDirector.Dropped -= OnHighlightDropped;
            runner.ShotStarted -= OnRunnerShotStarted;
            runner.EventRaised -= OnRunnerEvent;
            runner.ReplayFinished -= OnReplayFinished;
            Records.Unlocked -= OnAchievement;
            if (online != null) online.Emoted -= OnEmoted;
            if (online != null)
            {
                online.Lobby.Changed -= RefreshOnline;
                online.MatchBegan -= OnOnlineMatchBegan;
                online.ConnectionLost -= OnOnlineConnectionLost;
                online.TableMoved -= OnOnlineTableMoved;
            }

            GameSettings.Changed -= ApplySettings;
            Loc.Changed -= OnLanguageChanged;
            cameraRig.PresetChanged -= OnPresetChanged;
            if (StrikerController.PointerBlocked == IsPointerOverUi)
            {
                StrikerController.PointerBlocked = null;
            }

            Time.timeScale = 1;
        }

        private void Subscribe(IMatchView v)
        {
            if (v == null) return;
            v.TurnStarted += OnTurnStarted;
            v.StrokeResolved += OnStrokeResolved;
            v.BoardEnded += OnBoardEnded;
        }

        private void Unsubscribe(IMatchView v)
        {
            if (v == null) return;
            v.TurnStarted -= OnTurnStarted;
            v.StrokeResolved -= OnStrokeResolved;
            v.BoardEnded -= OnBoardEnded;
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
            rules = root.Q("rules");
            records = root.Q("records");
            recordsList = root.Q("records-list");
            looks = root.Q("looks");
            tricks = root.Q("tricks");
            trickList = root.Q("tricks-list");
            trickNote = root.Q<Label>("tricks-note");
            trickTotal = root.Q<Label>("tricks-total");
            trickReward = root.Q<Label>("tricks-reward");
            looksStrikers = root.Q("looks-strikers");
            looksCoins = root.Q("looks-coins");
            looksBoards = root.Q("looks-boards");
            looksNote = root.Q<Label>("looks-note");
            emoteMenu = root.Q("emote-menu");
            result = root.Q("result");
            language = root.Q("language");
            languageList = root.Q("language-list");
            banner = root.Q<Label>("banner");

            playersRow = root.Q("players");
            boardLabel = root.Q<Label>("board-label");
            queenLabel = root.Q<Label>("queen-label");
            queenPill = root.Q("queen-pill");
            status = root.Q<Label>("status");
            message = root.Q<Label>("message");
            timerTrack = root.Q("timer-track");
            timerFill = root.Q("timer-fill");

            BindSegments("players-choice", playersButtons, i => { playersChoice = i; GameSettings.LastPlayers = i; RefreshMenu(); });
            BindSegments("mode-choice", modeButtons, i => { gameChoice = i; GameSettings.LastGame = i; RefreshMenu(); });
            BindSegments("where-choice", whereButtons, i => { playOnline = i == 1; GameSettings.PlayOnline = playOnline; RefreshMenu(); });
            BindSegments("seats", seatButtons, CycleSeat);
            BindSegments("match-length", lengthButtons, SelectLength);
            whereGroup = root.Q("where-group");
            lengthGroup = root.Q("length-group");
            seatsLabel = root.Q<Label>("seats-label");
            modeHelp = root.Q<Label>("mode-help");

            Click("play-button", StartGame);
            menuReturn = Click("menu-return", ReturnToOnlineMatch);
            for (int i = 0; i < SeatCounts.Length; i++)
            {
                int choice = i;
                Click($"watch-{SeatCounts[i]}", () => StartComputers(choice));
            }
            Click("menu-settings-button", () => OpenSettings(Screen.Menu));
            Click("menu-rules-button", () => OpenRules(Screen.Menu));
            Click("pause-rules-button", () => OpenRules(Screen.Paused));
            Click("rules-back-button", CloseRules);
            Click("menu-records-button", OpenRecords);
            Click("menu-looks-button", OpenLooks);
            Click("menu-challenge-button", StartChallenge);
            Click("menu-tricks-button", OpenTricks);
            Click("tricks-back-button", () => Show(Screen.Menu));
            Click("records-back-button", () => Show(Screen.Menu));
            Click("looks-back-button", () => Show(Screen.Menu));
            emoteButton = Click("emote-button", ToggleEmoteMenu);
            for (int i = 0; i < 4; i++)
            {
                int emote = i;
                Click($"emote-{i}", () => SendEmote(emote));
            }
            Click("quit-button", Quit);
            Click("pause-button", Pause);
            viewButton = Click("view-button", ToggleViewMenu);
            viewMenu = root.Q("view-menu");
            viewMenuScrim = root.Q("view-menu-scrim");
            viewMenuScrim.RegisterCallback<PointerDownEvent>(_ => CloseViewMenu());
            viewReset = Click("view-reset", () => ChooseView(cameraRig.Preset));
            string[] viewNames = { "view-standard", "view-top", "view-low", "view-side" };
            for (int i = 0; i < viewItems.Length; i++)
            {
                var preset = (CameraPreset)i;
                viewItems[i] = Click(viewNames[i], () => ChooseView(preset));
            }
            sideButton = Click("side-button", NextSide);
            hintButton = Click("hint-button", AskHint);
            Click("resume-button", Resume);
            restartButton = Click("restart-button", Restart);
            Click("pause-settings-button", () => OpenSettings(Screen.Paused));
            Click("leave-button", ShowMenu);
            Click("settings-back-button", CloseSettings);
            languageButton = Click("language-button", () => Show(Screen.Language));
            Click("language-back-button", () => Show(Screen.Settings));

            onlineScreen = root.Q("online");
            onlineChoose = root.Q("online-choose");
            onlineWait = root.Q("online-wait");
            onlineCodeBox = root.Q("online-code-box");
            onlinePlayers = root.Q("online-players");
            onlineSummary = root.Q<Label>("online-summary");
            onlineCode = root.Q<Label>("online-code");
            onlineStatus = root.Q<Label>("online-status");
            onlineStartNote = root.Q<Label>("online-start-note");
            onlineCodeField = root.Q<TextField>("online-code-field");
            Click("online-quick", () => OnlineAction(l => l.QuickMatch(OnlineMode, SeatCounts[playersChoice], ChosenLength)));
            Click("online-create", () => OnlineAction(l => l.CreateRoom(OnlineMode, SeatCounts[playersChoice], ChosenLength)));
            Click("online-join", () => OnlineAction(l => l.JoinRoom(onlineCodeField.value)));
            onlineStart = Click("online-start", () => online.Lobby.StartNow());
            onlineBack = Click("online-back", OnlineBack);
            onlineTestButton = Click("online-test", StartOnlineTest);
            onlineReturn = Click("online-return", ReturnToOnlineMatch);

            nicknameFields.Clear();
            foreach (string fieldName in new[] { "nickname-field", "online-nickname-field" })
            {
                TextField field = root.Q<TextField>(fieldName);
                if (field == null) continue;
                field.maxLength = PlayerNames.MaxLength;
                field.SetValueWithoutNotify(GameSettings.Nickname);
                field.RegisterCallback<FocusOutEvent>(_ => CommitNickname(field));
                field.RegisterCallback<KeyDownEvent>(e =>
                {
                    if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) CommitNickname(field);
                }, TrickleDown.TrickleDown);
                nicknameFields.Add(field);
            }
            BuildLanguageList();
            Click("result-menu-button", ShowMenu);
            resultNext = Click("result-next-button", NextFromResult);
            resultReplay = Click("result-replay-button", StartReplay);
            resultAgain = Click("result-again-button", Restart);

            soundToggle = Click("sound-toggle", () => GameSettings.Sound = !GameSettings.Sound);
            vibrationToggle = Click("vibration-toggle", () => GameSettings.Vibration = !GameSettings.Vibration);
            guideToggle = Click("guide-toggle", () => GameSettings.AimGuide = !GameSettings.AimGuide);
            highlightsToggle = Click("highlights-toggle", () => GameSettings.ShotHighlights = !GameSettings.ShotHighlights);
            shakeToggle = Click("shake-toggle", () => GameSettings.ScreenShake = !GameSettings.ScreenShake);
            bigTextToggle = Click("bigtext-toggle", () => GameSettings.BigText = !GameSettings.BigText);
            leftHandToggle = Click("lefthand-toggle", () => GameSettings.LeftHanded = !GameSettings.LeftHanded);
            aimWidthButton = Click("aimwidth-button", () => GameSettings.AimLineWidth = (GameSettings.AimLineWidth + 1) % 3);
            timerToggle = Click("timer-toggle", () => GameSettings.TurnTimer = !GameSettings.TurnTimer);
            debugToggle = Click("debug-toggle", () => GameSettings.DebugInfo = !GameSettings.DebugInfo);
            volumeSlider = root.Q<Slider>("volume-slider");
            volumeSlider.RegisterValueChangedCallback(e => GameSettings.Volume = e.newValue);
            musicToggle = Click("music-toggle", () => GameSettings.Music = !GameSettings.Music);
            graphicsToggle = Click("graphics-toggle", () => GameSettings.HighGraphics = !GameSettings.HighGraphics);
            musicSlider = root.Q<Slider>("music-slider");
            musicSlider.RegisterValueChangedCallback(e => GameSettings.MusicVolume = e.newValue);
            powderSlider = root.Q<Slider>("powder-slider");
            powderSlider.RegisterValueChangedCallback(e => GameSettings.Powder = e.newValue);
            powderValue = root.Q<Label>("powder-value");
            wearToggle = Click("wear-toggle", () => GameSettings.PowderWear = !GameSettings.PowderWear);

            resultTrophy = root.Q("result-trophy");
            resultTitle = root.Q<Label>("result-title");
            resultDetail = root.Q<Label>("result-detail");
            resultRows = root.Q("result-rows");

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
            CloseViewMenu();
            // The bar's buttons work only in play. Under a result, the pause card or settings they would show
            // through the dimmed overlay and look live while the overlay takes every tap.
            if (topBar != null) topBar.EnableInClassList("controls-off", s != Screen.Playing);
            bool settingsLike = s == Screen.Settings || s == Screen.Language;   // the language list opens from settings
            // Settings and how-to-play cover the screen they were opened from: the menu, or a paused match.
            bool fromMenuOnly = s == Screen.Records || s == Screen.Looks || s == Screen.Tricks;
            Screen under = settingsLike ? settingsReturn : s == Screen.Rules ? rulesReturn : fromMenuOnly ? Screen.Menu : s;
            bool overMenu = (settingsLike || s == Screen.Rules || fromMenuOnly) && under == Screen.Menu;
            bool overPause = (settingsLike || s == Screen.Rules) && under == Screen.Paused;
            SetVisible(records, s == Screen.Records);
            SetVisible(looks, s == Screen.Looks);
            SetVisible(tricks, s == Screen.Tricks);
            CloseEmoteMenu();
            SetVisible(menu, s == Screen.Menu);
            SetVisible(hud, s != Screen.Menu && s != Screen.Online && !overMenu);
            SetVisible(rules, s == Screen.Rules);
            SetVisible(onlineScreen, s == Screen.Online);
            SetVisible(restartButton, !(view == (IMatchView)online && online.IsNetworked));
            SetVisible(pause, s == Screen.Paused);
            SetVisible(settings, s == Screen.Settings);
            SetVisible(language, s == Screen.Language);
            SetVisible(result, s == Screen.Result);
            if (s != Screen.Result && s != Screen.Replay) ClearConfetti();

            // The menu has its own music; everything from a match (pause, settings, results) keeps the game's.
            bool menuSide = s == Screen.Menu || s == Screen.Online || overMenu;
            if (gameMusic != null) gameMusic.Play(menuSide ? GameMusic.Track.Menu : GameMusic.Track.Game);

            // Online matches keep running for everyone else, so pausing only covers the screen there.
            bool frozen = view != (IMatchView)online && (s == Screen.Paused || overPause);
            Time.timeScale = frozen ? 0 : 1;
        }

        private static void SetVisible(VisualElement e, bool visible) => e.EnableInClassList("hidden", !visible);

        private void ShowMenu()
        {
            runner.StopReplay();
            ClearPops();
            turns.Stop();
            if (online != null) online.Stop();
            view = null;
            Show(Screen.Menu);
            RefreshMenu();
            HideBanner();
        }

        private void RefreshMenu()
        {
            int count = SeatCounts[playersChoice];
            int[] seats = seatSetups[playersChoice];
            bool solo = count == 1;
            bool onlineTest = OnlineChosen(count);
            bool doubles = count == 4 && gameChoice == 0;

            Select(playersButtons, playersChoice);
            modeButtons[0].text = Loc.T(solo ? "mode.solo" : count == 2 ? "mode.classic" : "mode.doubles");
            modeButtons[1].text = Loc.T("mode.points");
            SetVisible(modeButtons[1], !solo);
            Select(modeButtons, solo ? 0 : gameChoice);
            SetVisible(whereGroup, !solo);
            Select(whereButtons, onlineTest ? 1 : 0);
            SetVisible(lengthGroup, !solo);
            SetVisible(root.Q("seats-group"), !onlineTest);
            RefreshLengths(count);

            int persons = onlineTest ? 1 : seats.Count(s => s == GameSettings.SeatPerson);
            for (int i = 0; i < seatButtons.Count; i++)
            {
                Button chip = seatButtons[i];
                SetVisible(chip, i < count);
                if (i >= count) continue;
                bool person = onlineTest ? i == 0 : seats[i] == GameSettings.SeatPerson;
                string who = onlineTest
                    ? (i == 0 ? Loc.T("name.you") : Loc.T("seat.online", LevelName(LevelIndex(seats[i]))))
                    : person ? PlayerName(GameMode.Singles, seats, i) : Loc.T("seat.cpu", LevelName(seats[i] - 1));   // same name as in the game
                string where = doubles ? Loc.T(i % 2 == 0 ? "team.a" : "team.b") : Loc.T("seat.n", i + 1);
                chip.text = $"<size=75%>{where}</size>\n{who}";
                chip.EnableInClassList("selected", person);
            }

            seatsLabel.text = Loc.T(onlineTest ? "menu.seats.online" : "menu.seats");

            var help = new List<string>
            {
                Loc.T((count, gameChoice) switch
                {
                    (1, _) => "help.solo",
                    (2, 0) => "help.singles",
                    (2, _) => "help.points2",
                    (_, 0) => "help.doubles",
                    _ => "help.points4",
                }),
            };
            if (!solo && gameChoice == 1) help.Add(Loc.T(pointsRound ? "help.round" : "help.drawn"));
            if (onlineTest) help.Add(Loc.T("help.online"));
            else if (persons == 0) help.Add(Loc.T(solo ? "help.watch.solo" : "help.watch"));
            modeHelp.text = Loc.Sentences(help);
        }

        /// <summary>
        /// Classic: Quick, Medium or Full. Points: one board (first button) or a round (last button); the middle
        /// one is hidden.
        /// </summary>
        private void RefreshLengths(int count)
        {
            bool points = gameChoice == 1;
            for (int i = 0; i < lengthButtons.Count; i++)
            {
                var length = (MatchLength)i;
                string name, limits;
                if (points)
                {
                    name = Loc.T(length == MatchLength.Quick ? "length.points.one" : "length.points.round");
                    limits = length == MatchLength.Quick ? Loc.T("length.points.one.detail") : Loc.T("length.points.round.detail", count);
                }
                else
                {
                    RulesConfig rules = new RulesConfig().WithLength(length);
                    name = Loc.T(length == MatchLength.Quick ? "length.quick" : length == MatchLength.Medium ? "length.medium" : "length.full");
                    limits = rules.MaxBoards == 1 ? Loc.T("length.oneboard") : Loc.T("length.limits", rules.TargetScore, rules.MaxBoards);
                }

                lengthButtons[i].text = $"{name}\n<size=75%>{limits}</size>";
            }

            SetVisible(lengthButtons[(int)MatchLength.Medium], !points);
            Select(lengthButtons, points ? (int)(pointsRound ? MatchLength.Full : MatchLength.Quick) : (int)matchLength);
        }

        private void SelectLength(int index)
        {
            if (gameChoice == 1)
            {
                pointsRound = index != (int)MatchLength.Quick;
                GameSettings.PointsRound = pointsRound;
            }
            else
            {
                matchLength = (MatchLength)index;
                GameSettings.LastMatchLength = matchLength;
            }

            RefreshMenu();
        }

        /// <summary>The length to play: classic as chosen; points Quick (one board) or Full (a round).</summary>
        private MatchLength ChosenLength => gameChoice == 1 ? (pointsRound ? MatchLength.Full : MatchLength.Quick) : matchLength;

        private static string LevelName(int index) => Loc.T(LevelKeys[Mathf.Clamp(index, 0, LevelKeys.Length - 1)]);

        // ---------- language ----------

        /// <summary>Texts fixed in the UXML carry their table key in binding-path; they are filled from the table.</summary>
        private void ApplyStaticTexts()
        {
            root.Query<TextElement>().ForEach(e =>
            {
                if (!string.IsNullOrEmpty(e.bindingPath)) e.text = Loc.T(e.bindingPath);
            });
        }

        /// <summary>Everything that shows the language: fixed texts, fonts, the menu, settings and the language list.</summary>
        private void ApplyLanguage()
        {
            ApplyStaticTexts();
            string code = Loc.Code;
            foreach ((string c, string _) in Loc.Languages)
            {
                root.EnableInClassList("lang-" + c, c == code);
            }

            if (languageButton != null) languageButton.text = Loc.NameOf(code);
            if (languageList != null)
            {
                foreach (Button b in languageList.Query<Button>().ToList())
                {
                    b.EnableInClassList("selected", (string)b.userData == code);
                }
            }
        }

        private void OnLanguageChanged()
        {
            ApplyLanguage();
            RefreshMenu();
            ApplySettings();

            // A local match in progress: the players and computer levels are renamed in the new language.
            if (view == (IMatchView)turns && turns.Match != null && matchSeats != null)
            {
                turns.SetNames(Enumerable.Range(0, matchSeats.Length).Select(p => PlayerName(matchMode, matchSeats, p)).ToArray());
                for (int p = 0; p < matchSeats.Length && p < playerTags.Length; p++)
                {
                    playerTags[p] = matchSeats[p] == GameSettings.SeatPerson ? "" : LevelName(LevelIndex(matchSeats[p]));
                }
            }
        }

        /// <summary>One button per language, each in its own script and font, with a dot on the one in use.</summary>
        private void BuildLanguageList()
        {
            if (languageList == null) return;
            languageList.Clear();
            var columns = new[] { new VisualElement(), new VisualElement() };
            foreach (VisualElement c in columns)
            {
                c.AddToClassList("language-column");
                languageList.Add(c);
            }

            int half = (Loc.Languages.Length + 1) / 2;
            for (int i = 0; i < Loc.Languages.Length; i++)
            {
                (string code, string name) = Loc.Languages[i];
                var button = new Button { userData = code };
                button.AddToClassList("language-option");
                button.AddToClassList("font-" + code);
                var label = new Label(name);
                label.AddToClassList("language-name");
                var dot = new VisualElement();
                dot.AddToClassList("language-dot");
                button.Add(label);
                button.Add(dot);
                button.clicked += () =>
                {
                    if (gameAudio != null) gameAudio.PlayUi();
                    Loc.Select(code);
                };
                columns[i < half ? 0 : 1].Add(button);
            }
        }

        /// <summary>Online chosen in the menu (people over the internet; not for one player).</summary>
        private bool OnlineChosen(int count) => playOnline && count > 1 && online != null;

        private GameMode OnlineMode => gameChoice == 1 ? GameMode.FreeForAll : SeatCounts[playersChoice] == 4 ? GameMode.Doubles : GameMode.Singles;

        /// <summary>Seat code to an index into <see cref="Levels"/>; a person counts as Normal where only levels make sense.</summary>
        private static int LevelIndex(int seat) => seat == GameSettings.SeatPerson ? 1 : seat - 1;

        /// <summary>Person, Easy, Normal, Hard, person… (online: the other seats only change level).</summary>
        private void CycleSeat(int index)
        {
            int count = SeatCounts[playersChoice];
            int[] seats = seatSetups[playersChoice];
            if (index >= count || OnlineChosen(count)) return;
            seats[index] = (seats[index] + 1) % 4;

            GameSettings.SetSeats(seats);
            RefreshMenu();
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
            EndChallenge();
            int count = SeatCounts[playersChoice];
            if (OnlineChosen(count))
            {
                OpenOnline();
                return;
            }

            StartSeats(seatSetups[playersChoice], false);
        }

        // ---------- online ----------

        private void OpenOnline()
        {
            online.enabled = true;
            onlineNotice = null;
            Show(Screen.Online);
            online.Lobby.CheckReturn();
            RefreshOnline();
        }

        /// <summary>Back to the online match this player is still in (the app was closed during it).</summary>
        private void ReturnToOnlineMatch()
        {
            online.enabled = true;
            onlineNotice = null;
            Show(Screen.Online);
            online.Lobby.ReturnToMatch();
            RefreshOnline();
        }

        private void OnlineAction(System.Action<OnlineLobby> action)
        {
            online.enabled = true;
            onlineNotice = null;
            action(online.Lobby);
            RefreshOnline();
        }

        /// <summary>Back to the menu from the choices; out of a table (or a failed attempt) back to the choices.</summary>
        private void OnlineBack()
        {
            OnlineLobby lobby = online.Lobby;
            if (lobby.State == OnlineLobby.Phase.Idle)
            {
                Show(Screen.Menu);
                RefreshMenu();
                return;
            }

            lobby.Leave();
            onlineNotice = null;
            RefreshOnline();
        }

        /// <summary>
        /// Saves what was typed as the nickname: tidied, without characters no font here can draw; nothing left
        /// keeps the old name. Both fields then show the saved name.
        /// </summary>
        private void CommitNickname(TextField field)
        {
            string name = SystemFontFallback.Drawable(PlayerNames.Clean(field.value));
            if (name.Length > 0) GameSettings.Nickname = name;
            foreach (TextField f in nicknameFields) f.SetValueWithoutNotify(GameSettings.Nickname);
        }

        /// <summary>Developer: the same online match against simulated players on the built-in test network.</summary>
        private void StartOnlineTest()
        {
            online.Lobby.Leave();
            int count = SeatCounts[playersChoice];
            int[] seats = Enumerable.Range(0, count).Select(i => i == 0 ? GameSettings.SeatPerson : GameSettings.SeatNormal).ToArray();
            StartSeats(seats, true);
        }

        private void RefreshOnline()
        {
            if (online == null || onlineScreen == null) return;
            OnlineLobby lobby = online.Lobby;
            bool choosing = lobby.State == OnlineLobby.Phase.Idle || lobby.State == OnlineLobby.Phase.Failed;
            bool canReturn = choosing && !string.IsNullOrEmpty(lobby.ReturnSessionId);
            SetVisible(menuReturn, canReturn);
            SetVisible(onlineReturn, canReturn);
            SetVisible(onlineChoose, choosing);
            SetVisible(onlineWait, !choosing);
            SetVisible(onlineTestButton, choosing && GameSettings.DebugInfo);

            GameMode mode = choosing ? OnlineMode : lobby.Mode;
            int count = choosing ? SeatCounts[playersChoice] : lobby.PlayerCount;
            MatchLength length = choosing ? ChosenLength : lobby.Length;
            string modeName = Loc.T(mode == GameMode.FreeForAll ? "mode.points" : mode == GameMode.Doubles ? "mode.doubles" : "mode.classic");
            string lengthName = Loc.T(mode == GameMode.FreeForAll
                ? (length == MatchLength.Quick ? "length.points.one" : "length.points.round")
                : length == MatchLength.Quick ? "length.quick" : length == MatchLength.Medium ? "length.medium" : "length.full");
            onlineSummary.text = $"{modeName} · {Loc.T("menu.players." + count)} · {lengthName}";

            bool hasCode = lobby.IsPrivate && lobby.Code.Length > 0;
            SetVisible(onlineCodeBox, !choosing && hasCode);
            onlineCode.text = lobby.Code;

            onlinePlayers.Clear();
            if (!choosing)
            {
                var players = lobby.Players;
                for (int i = 0; i < Mathf.Max(count, players.Count); i++)
                {
                    var row = new Label();
                    row.AddToClassList("online-player");
                    if (i < players.Count)
                    {
                        (string name, bool isYou, bool isHost) = players[i];
                        row.text = isYou ? Loc.T("online.you", name) : isHost ? Loc.T("online.host", name) : name;
                        row.EnableInClassList("you", isYou);
                    }
                    else
                    {
                        row.text = Loc.T("online.slot.waiting");
                        row.AddToClassList("empty");
                    }

                    onlinePlayers.Add(row);
                }
            }

            bool canStart = lobby.State == OnlineLobby.Phase.Waiting && lobby.IsHost;
            SetVisible(onlineStart, canStart);
            SetVisible(onlineStartNote, canStart);

            string status = onlineNotice ?? (lobby.StatusKey == "online.waiting"
                ? Loc.T("online.waiting", lobby.Players.Count, count)
                : lobby.StatusKey.Length > 0 ? Loc.T(lobby.StatusKey) : "");
            onlineStatus.text = status;
            onlineStatus.EnableInClassList("warn", onlineNotice != null || lobby.State == OnlineLobby.Phase.Failed);
            onlineBack.text = Loc.T(choosing ? "lang.back" : "online.leave");
        }

        /// <summary>The host's setup arrived: show the board.</summary>
        private void OnOnlineMatchBegan()
        {
            if (screen != Screen.Online) return;
            playerTags = Enumerable.Repeat("", online.Match.PlayerCount).ToArray();
            lastTurnPlayer = -1;
            lastShown.Clear();   // a new match: no score pops for the reset
            matchFouls = 0;
            HideBanner();
            view = online;
            Show(Screen.Playing);
        }

        /// <summary>The match went on under a new host: say so over the board.</summary>
        private void OnOnlineTableMoved(string hostName) => ShowBanner(Loc.T("online.resumed", hostName));

        /// <summary>The host is gone mid-match: back to the online screen, saying why.</summary>
        private void OnOnlineConnectionLost()
        {
            online.Stop();
            view = null;
            onlineNotice = Loc.T("online.lost");
            Show(Screen.Online);
            RefreshOnline();
        }

        /// <summary>A computer in every seat: a person's seat gets a Normal computer, computers keep their level.</summary>
        private void StartComputers(int choice)
        {
            EndChallenge();
            int[] seats = seatSetups[choice].Select(s => s == GameSettings.SeatPerson ? GameSettings.SeatNormal : s).ToArray();
            StartSeats(seats, false);
        }

        /// <summary>Starts a match with one entry of <paramref name="seats"/> per player (see <see cref="GameSettings.Seats"/>).</summary>
        private void StartSeats(int[] seats, bool onlineTest)
        {
            int count = seats.Length;
            GameMode mode = count == 1 ? GameMode.Solo : gameChoice == 1 ? GameMode.FreeForAll : count == 4 ? GameMode.Doubles : GameMode.Singles;
            lastTurnPlayer = -1;
            lastShown.Clear();   // a new match: no score pops for the reset
            matchFouls = 0;
            HideBanner();

            if (onlineTest)
            {
                turns.Stop();
                playerTags = Enumerable.Repeat("", count).ToArray();
                online.StartLoopbackMatch(mode, count, ChosenLength, seats.Select(s => (AiDifficulty)LevelIndex(s)).ToArray());
                view = online;
                Show(Screen.Playing);
                return;
            }

            var controls = new PlayerControl[count];
            var names = new string[count];
            playerTags = new string[count];
            for (int p = 0; p < count; p++)
            {
                controls[p] = seats[p] switch
                {
                    GameSettings.SeatPerson => PlayerControl.Human,
                    GameSettings.SeatEasy => PlayerControl.AiEasy,
                    GameSettings.SeatHard => PlayerControl.AiHard,
                    _ => PlayerControl.AiNormal,
                };
                names[p] = PlayerName(mode, seats, p);
                playerTags[p] = seats[p] == GameSettings.SeatPerson ? "" : LevelName(LevelIndex(seats[p]));
            }

            matchSeats = (int[])seats.Clone();
            matchMode = mode;
            turns.AutoContinueBoards = seats.All(s => s != GameSettings.SeatPerson);
            view = turns;   // before the match starts, so its first turn is announced (banner, base line glow)
            turns.StartMatch(mode, controls, names, ChosenLength);
            Show(Screen.Playing);
        }

        /// <summary>
        /// With one person at the board: "You", and "Computer", "Partner", "Rival 1" or "Computer 2" for the
        /// rest. Otherwise people and computers are numbered in seat order: "Player 1", "Computer 1", "Player 2"…
        /// </summary>
        private static string PlayerName(GameMode mode, int[] seats, int player)
        {
            bool person = seats[player] == GameSettings.SeatPerson;
            int persons = seats.Count(s => s == GameSettings.SeatPerson);
            int number = 1 + seats.Take(player).Count(s => (s == GameSettings.SeatPerson) == person);
            if (persons != 1)
            {
                return person ? Loc.T("name.player.n", number) : seats.Length == 1 ? Loc.T("name.computer") : Loc.T("name.computer.n", number);
            }

            if (person) return Loc.T("name.you");
            if (seats.Length == 2) return Loc.T("name.computer");
            if (mode == GameMode.Doubles)
            {
                int you = System.Array.IndexOf(seats, GameSettings.SeatPerson);
                if (player % 2 == you % 2) return Loc.T("name.partner");
                int rival = 1 + Enumerable.Range(0, player).Count(p => p % 2 != you % 2);
                return Loc.T("name.rival.n", rival);
            }

            return Loc.T("name.computer.n", number);
        }

        /// <summary>
        /// Starts a game as if chosen in the menu (automation and tests). players: 0 = one seat (solo), 1 = two,
        /// 2 = four; game: 0 = classic (doubles with four), 1 = points; seats: one digit per player, 0 = a person,
        /// 1-3 = computer Easy, Normal, Hard (missing digits: a person first, Normal computers after);
        /// length: 0 quick, 1 medium, 2 full (<see cref="MatchLength"/>; points: 0 one board, else a round).
        /// Nothing is saved.
        /// </summary>
        public void StartFromMenu(int players, int game, string seats = "", bool onlineTest = false, int length = 0)
        {
            playersChoice = Mathf.Clamp(players, 0, 2);
            gameChoice = Mathf.Clamp(game, 0, 1);
            matchLength = (MatchLength)Mathf.Clamp(length, 0, (int)MatchLength.Full);
            pointsRound = length > 0;
            int[] setup = GameSettings.DefaultSeats(SeatCounts[playersChoice]);
            seats ??= "";
            for (int i = 0; i < setup.Length && i < seats.Length; i++)
            {
                if (seats[i] >= '0' && seats[i] <= '3') setup[i] = seats[i] - '0';
            }

            RefreshMenu();
            StartSeats(setup, onlineTest && online != null && setup.Length > 1);
        }

        private void Pause()
        {
            if (screen == Screen.Playing)
            {
                Show(Screen.Paused);
            }
        }

        private void Resume() => Show(Screen.Playing);

        /// <summary>Solo: move round to the next side of the board.</summary>
        private void NextSide()
        {
            if (view != (IMatchView)turns || !turns.CanChangeSide)
            {
                return;
            }

            turns.NextSide();
            ShowBanner(Loc.T("banner.side", cameraRig.Seat + 1, BoardSpec.SeatCount));
        }

        /// <summary>A hint for the person at the board (matches on this device only).</summary>
        private void AskHint()
        {
            if (view == (IMatchView)turns) turns.AskHint();
        }

        private void Restart()
        {
            Show(Screen.Playing);
            lastTurnPlayer = -1;
            lastShown.Clear();   // a new match: no score pops for the reset
            matchFouls = 0;
            view?.Restart();
        }

        private void OpenSettings(Screen from)
        {
            settingsReturn = from;
            Show(Screen.Settings);
        }

        private void CloseSettings() => Show(settingsReturn);

        /// <summary>How to play, from the menu or the pause card; it opens at the top.</summary>
        private void OpenRules(Screen from)
        {
            rulesReturn = from;
            Show(Screen.Rules);
            root.Q<ScrollView>("rules-scroll").scrollOffset = Vector2.zero;
        }

        private void CloseRules() => Show(rulesReturn);

        private void NextFromResult()
        {
            if (view == null) return;
            if (trickIndex >= 0 && view.Match != null && view.Match.MatchOver && trickIndex + 1 < TrickShots.All.Length)
            {
                StartTrick(trickIndex + 1);
                return;
            }

            if (view.Match == null || view.Match.MatchOver)
            {
                Restart();
                return;
            }

            Show(Screen.Playing);
            view.ContinueToNextBoard();
        }

        // ---------- replay ----------

        /// <summary>
        /// The board's last shot can be played again: always on this device; not at a real online table, whose
        /// board may still be changed by the others while it plays.
        /// </summary>
        private bool CanReplayHere => runner.CanReplay && !(view == (IMatchView)online && online.IsNetworked);

        /// <summary>The result card steps aside and the last shot plays again; a tap ends it early.</summary>
        private void StartReplay()
        {
            if (!CanReplayHere)
            {
                return;
            }

            replayStarted = Time.unscaledTime;
            Show(Screen.Replay);
            ShowBanner(Loc.T("replay.playing"));
            if (!runner.Replay())
            {
                Show(Screen.Result);
            }
        }

        private void OnReplayFinished()
        {
            if (screen == Screen.Replay)
            {
                HideBanner();
                Show(Screen.Result);
            }
        }

        /// <summary>Keeps the match as it stands before each real shot, for judging that shot again in a replay.</summary>
        private void OnRunnerShotStarted(ShotInput shot)
        {
            if (!runner.IsReplaying)
            {
                replayMatch = view?.Match?.CloneMatch();
                strokeIsBreak = view?.Match?.IsBreak ?? false;
            }
        }

        // ---------- score pop-ups ----------

        /// <summary>
        /// A coin dropping in pops its worth up from the pocket: its points in a points game, "+1" in its own colour in
        /// the classic modes (scores there only change when the board ends), "Queen!" for the queen.
        /// </summary>
        private void OnRunnerEvent(ShotEvent e)
        {
            if (e.Type != ShotEventType.Pocketed || (screen != Screen.Playing && screen != Screen.Replay) || boardView == null)
            {
                return;
            }

            DiscKind kind = runner.Simulation[e.Disc].Kind;
            if (kind == DiscKind.Striker)
            {
                return;
            }

            string text;
            string style;
            StyleColor color = new StyleColor(StyleKeyword.Null);
            bool number = true;
            if (kind == DiscKind.Queen)
            {
                text = Loc.T("shot.queen");
                style = "queen";
                number = false;
            }
            else if (view?.Match is FreestyleGame points)
            {
                text = "+" + points.Points.ValueOf(kind);
                style = "gold";
            }
            else
            {
                text = "+1";
                style = kind == DiscKind.White ? "white" : "black";
                color = CoinColor(kind);
            }

            Vector3 world = boardView.BoardToWorld(runner.Board.PocketCenter(e.Other), 0.01f);
            Vector2 at = RuntimePanelUtils.CameraTransformWorldToPanel(root.panel, world, cameraRig.Camera);
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.AddToClassList("score-pop");
            label.AddToClassList(style);
            label.style.color = color;
            if (number) label.AddToClassList("number");
            root.Add(label);
            pops.Add((label, 0, at));
            PlacePop(label, 0, at);
        }

        /// <summary>
        /// The chosen coin set's colour for a light or dark coin, set over the chips' and pop-ups' own classic colours;
        /// none (the styles' own) for the classic set and for other discs.
        /// </summary>
        private static StyleColor CoinColor(DiscKind kind)
        {
            Cosmetics.Look coins = Cosmetics.Chosen(Cosmetics.Coins, GameSettings.CoinSet);
            if (coins.Id == Cosmetics.ClassicCoins || (kind != DiscKind.White && kind != DiscKind.Black))
            {
                return new StyleColor(StyleKeyword.Null);
            }

            return new StyleColor(kind == DiscKind.White ? coins.Light : coins.Dark);
        }

        /// <summary>Rises about 80 px over the pop's life, swelling in quickly and fading over the second half.</summary>
        private static void PlacePop(Label label, float age, Vector2 at)
        {
            float t = Mathf.Clamp01(age / PopSeconds);
            float rise = 80 * (1 - (1 - t) * (1 - t));
            float scale = t < 0.12f ? Mathf.Lerp(0.5f, 1.2f, t / 0.12f) : Mathf.Lerp(1.2f, 1f, Mathf.Clamp01((t - 0.12f) / 0.15f));
            label.style.left = at.x - 100;
            label.style.top = at.y - 28 - rise;
            label.style.scale = new Scale(new Vector2(scale, scale));
            label.style.opacity = t < 0.5f ? 1 : 1 - (t - 0.5f) / 0.5f;
        }

        private void UpdatePops()
        {
            for (int i = pops.Count - 1; i >= 0; i--)
            {
                (Label label, float age, Vector2 at) = pops[i];
                age += Time.unscaledDeltaTime;
                if (age >= PopSeconds)
                {
                    label.RemoveFromHierarchy();
                    pops.RemoveAt(i);
                    continue;
                }

                pops[i] = (label, age, at);
                PlacePop(label, age, at);
            }
        }

        // ---------- records and achievements ----------

        private static readonly (Records.Stat stat, string key)[] StatKeys =
        {
            (Records.Stat.Matches, "stat.matches"), (Records.Stat.MatchesWon, "stat.matcheswon"),
            (Records.Stat.BoardsWon, "stat.boardswon"), (Records.Stat.CoinsPocketed, "stat.coins"),
            (Records.Stat.QueensCovered, "stat.queens"), (Records.Stat.BestStroke, "stat.beststroke"),
            (Records.Stat.Fouls, "stat.fouls"), (Records.Stat.OnlineWins, "stat.onlinewins"),
        };

        /// <summary>A stroke by a person here: coins, the best stroke, queens, fouls and the stroke achievements.</summary>
        private void CountStroke(StrokeOutcome o)
        {
            if (view == null || !view.IsLocalHuman(o.Player))
            {
                return;
            }

            int coins = o.Foul == FoulKind.None ? Mathf.Max(0, o.OwnPocketed - o.DuesPaid) : 0;
            Records.Add(Records.Stat.CoinsPocketed, coins);
            if (Records.Get(Records.Stat.CoinsPocketed) >= 100) Records.Unlock("coins100");
            int stroke = coins + (o.Foul == FoulKind.None && o.QueenPocketed && !o.QueenReturned ? 1 : 0);
            Records.Max(Records.Stat.BestStroke, stroke);
            if (stroke >= 3) Records.Unlock("triple");
            if (strokeIsBreak && coins >= 2) Records.Unlock("break2");
            if (o.QueenCovered)
            {
                Records.Add(Records.Stat.QueensCovered);
                Records.Unlock("queen");
                if (Records.Get(Records.Stat.QueensCovered) >= 10) Records.Unlock("queen10");
            }

            if (o.Foul != FoulKind.None)
            {
                Records.Add(Records.Stat.Fouls);
                matchFouls++;
            }
        }

        /// <summary>A board (and maybe the match) over, with a person here: boards, matches and their achievements.</summary>
        private void CountBoard(StrokeOutcome o)
        {
            IMatch game = view.Match;
            if (game == null || !Enumerable.Range(0, game.PlayerCount).Any(view.IsLocalHuman))
            {
                return;
            }

            bool solo = game.Mode == GameMode.Solo;
            bool won = solo ? view.IsLocalHuman(0) : o.BoardWinner >= 0 && SideHasLocalHuman(o.BoardWinner);
            if (won && !solo)
            {
                Records.Add(Records.Stat.BoardsWon);

                // A clean sweep: the losing colour still has all nine coins on the board.
                DiscKind color = game.ColorOf(FirstPlayerOf(game, o.BoardWinner));
                if (color == DiscKind.White || color == DiscKind.Black)
                {
                    DiscKind other = color == DiscKind.White ? DiscKind.Black : DiscKind.White;
                    if (MatchUtil.CountOnBoard(view.Simulation, other) >= 9) Records.Unlock("sweep");
                }
            }

            if (!o.MatchOver || trickIndex >= 0)
            {
                return;   // a made trick shot is no match: its stars are kept with the result
            }

            Records.Add(Records.Stat.Matches);
            if (Records.Get(Records.Stat.Matches) >= 10) Records.Unlock("regular");
            if (Records.Get(Records.Stat.Matches) >= 50) Records.Unlock("veteran");
            if (solo)
            {
                if (!won) return;
                if (challengeDay != 0)
                {
                    Records.SetChallengeBest(challengeDay, o.Strokes);
                    if (o.Strokes <= DailyChallenge.Par) Records.Unlock("challenger");
                }
                else if (o.Strokes <= 15)
                {
                    Records.Unlock("solo_fast");
                }

                return;
            }

            if (!won) return;
            Records.Add(Records.Stat.MatchesWon);
            Records.Unlock("first_win");
            if (matchFouls == 0) Records.Unlock("clean");
            if (view == (IMatchView)online && online.IsNetworked)
            {
                Records.Add(Records.Stat.OnlineWins);
                Records.Unlock("online_win");
            }
            else if (view == (IMatchView)turns && matchSeats != null && matchSeats.Contains(GameSettings.SeatHard))
            {
                Records.Unlock("hard");
            }
        }

        private void OnAchievement(string id)
        {
            ShowToast(Loc.T("ach.unlocked", Loc.T("ach." + id)));
            if (gameAudio != null) gameAudio.PlayQueenCovered();
        }

        /// <summary>The records screen: the running totals, then every achievement (unlocked ones lit, with a tick).</summary>
        private void OpenRecords()
        {
            recordsList.Clear();
            recordsList.Add(Heading(Loc.T("records.stats")));
            foreach ((Records.Stat stat, string key) in StatKeys)
            {
                var row = new VisualElement();
                row.AddToClassList("record-row");
                row.Add(Text(Loc.T(key), "record-name"));
                row.Add(Text(Records.Get(stat).ToString(), "record-value"));
                recordsList.Add(row);
            }

            recordsList.Add(Heading(Loc.T("records.achievements", Records.UnlockedCount, Records.Achievements.Length)));
            foreach (string id in Records.Achievements)
            {
                var row = new VisualElement();
                row.AddToClassList("ach-row");
                row.EnableInClassList("done", Records.Has(id));
                var mark = new VisualElement();
                mark.AddToClassList("ach-mark");
                row.Add(mark);
                var words = new VisualElement();
                words.AddToClassList("ach-text");
                words.Add(Text(Loc.T("ach." + id), "ach-title"));
                words.Add(Text(Loc.T("ach." + id + ".desc"), "ach-desc"));
                row.Add(words);
                recordsList.Add(row);
            }

            Show(Screen.Records);
            root.Q<ScrollView>("records-scroll").scrollOffset = Vector2.zero;
        }

        private static Label Heading(string text) => Text(text, "rules-heading");

        private static Label Text(string text, string style)
        {
            var label = new Label(text);
            label.AddToClassList(style);
            return label;
        }

        // ---------- looks ----------

        /// <summary>
        /// The looks screen: a choice per striker colour, coin set and board finish; the board behind shows them as
        /// chosen.
        /// </summary>
        private void OpenLooks()
        {
            looksNote.text = "";
            FillLooks(looksStrikers, Cosmetics.Strikers, "skin.", StrikerSwatch, () => GameSettings.StrikerSkin, i => GameSettings.StrikerSkin = i);
            FillLooks(looksCoins, Cosmetics.Coins, "coins.", CoinSwatch, () => GameSettings.CoinSet, i => GameSettings.CoinSet = i);
            FillLooks(looksBoards, Cosmetics.Boards, "finish.", BoardSwatch, () => GameSettings.BoardFinish, i => GameSettings.BoardFinish = i);
            root.Q<ScrollView>("looks-scroll").scrollOffset = Vector2.zero;
            Show(Screen.Looks);
        }

        /// <summary>A round swatch of <paramref name="baseColor"/> in the look's tint.</summary>
        private static System.Func<Cosmetics.Look, VisualElement> TintSwatch(Color baseColor) => look =>
        {
            var swatch = new VisualElement();
            swatch.AddToClassList("look-swatch");
            swatch.style.backgroundColor = baseColor * look.Tint;
            return swatch;
        };

        /// <summary>A striker look: its own face when it has one, else the striker's cream in the look's tint.</summary>
        private VisualElement StrikerSwatch(Cosmetics.Look look)
        {
            VisualElement swatch = TintSwatch(new Color(0.98f, 0.95f, 0.88f))(look);
            if (boardView != null && boardView.StrikerFace(look.Id) is Texture2D face)
            {
                swatch.style.backgroundImage = new StyleBackground(face);
                swatch.style.backgroundColor = new StyleColor(StyleKeyword.Null);
            }

            return swatch;
        }

        /// <summary>A board finish: its own board in small when it has one, else the wood's colour in the finish's tint.</summary>
        private VisualElement BoardSwatch(Cosmetics.Look look)
        {
            VisualElement swatch = TintSwatch(new Color(0.91f, 0.7f, 0.44f))(look);
            if (boardView != null && boardView.BoardSurface(look.Id) is Texture2D board)
            {
                swatch.style.backgroundImage = new StyleBackground(board);
                swatch.style.backgroundColor = new StyleColor(StyleKeyword.Null);
            }

            return swatch;
        }

        /// <summary>A coin set's light coin, dark coin and queen side by side, drawn with their own maps.</summary>
        private VisualElement CoinSwatch(Cosmetics.Look look)
        {
            var coins = new VisualElement();
            coins.AddToClassList("look-coins");
            foreach (DiscKind kind in new[] { DiscKind.White, DiscKind.Black, DiscKind.Queen })
            {
                var coin = new VisualElement();
                coin.AddToClassList("look-coin");
                Texture map = boardView != null ? boardView.CoinTexture(look.Id, kind) : null;
                if (map is Texture2D texture) coin.style.backgroundImage = new StyleBackground(texture);
                else coin.style.backgroundColor = kind == DiscKind.White ? look.Light : kind == DiscKind.Black ? look.Dark : new Color(0.64f, 0.03f, 0.02f);
                coins.Add(coin);
            }

            return coins;
        }

        private void FillLooks(VisualElement row, Cosmetics.Look[] choices, string keyStem, System.Func<Cosmetics.Look, VisualElement> swatchOf, System.Func<int> chosen, System.Action<int> choose)
        {
            row.Clear();
            int current = System.Array.IndexOf(choices, Cosmetics.Chosen(choices, chosen()));
            for (int i = 0; i < choices.Length; i++)
            {
                Cosmetics.Look look = choices[i];
                int index = i;
                var button = new Button();
                button.AddToClassList("look");
                button.EnableInClassList("selected", i == current);
                button.EnableInClassList("locked", !look.Available);
                button.Add(swatchOf(look));
                button.Add(Text(Loc.T(keyStem + look.Id), "look-name"));
                button.clicked += () =>
                {
                    if (gameAudio != null) gameAudio.PlayUi();
                    if (!look.Available)
                    {
                        looksNote.text = Loc.T("looks.locked", Loc.T("ach." + look.UnlockedBy));
                        return;
                    }

                    choose(index);
                    looksNote.text = "";
                    FillLooks(row, choices, keyStem, swatchOf, chosen, choose);
                };
                row.Add(button);
            }
        }

        // ---------- daily challenge ----------

        /// <summary>Today's challenge: a few coins laid out by the date, cleared solo within its par (any side).</summary>
        private void StartChallenge()
        {
            EndChallenge();
            challengeDay = DailyChallenge.DayOf(System.DateTime.Now);
            turns.CustomLayout = DailyChallenge.Layout(runner.Board, challengeDay);
            StartSeats(new[] { GameSettings.SeatPerson }, false);
            ShowToast(Loc.T("challenge.help", DailyChallenge.Coins, DailyChallenge.Par), 4.5f);
        }

        private void EndChallenge()
        {
            challengeDay = 0;
            turns.CustomLayout = null;
            if (trickIndex >= 0)
            {
                // Back to the player's own powder.
                trickIndex = -1;
                turns.Puzzle = null;
                appliedPowder = float.NaN;
                appliedWear = null;
                ApplyPowder();
            }
        }

        // ---------- trick shots ----------

        /// <summary>The trick shots in order, each with its stars; a closed one says which to make first.</summary>
        private void OpenTricks()
        {
            Records.CountTrickStars();   // stars from before the rewards existed count too
            trickNote.text = "";
            trickList.Clear();
            int stars = 0;
            for (int i = 0; i < TrickShots.All.Length; i++)
            {
                int index = i;
                TrickShot shot = TrickShots.All[i];
                int earned = Records.TrickStars(shot.Id);
                bool open = Records.TrickOpen(i);
                stars += earned;
                var row = new Button();
                row.AddToClassList("trick-row");
                row.EnableInClassList("locked", !open);
                row.Add(Text((i + 1).ToString(), "trick-number"));
                row.Add(Text(MatchText.TrickGoalName(shot.Goal), "trick-goal"));
                row.Add(Stars(earned, "trick-stars"));
                row.clicked += () =>
                {
                    if (gameAudio != null) gameAudio.PlayUi();
                    if (!open)
                    {
                        trickNote.text = Loc.T("trick.locked", index);
                        return;
                    }

                    StartTrick(index);
                };
                trickList.Add(row);
            }

            trickTotal.text = Loc.T("trick.total", stars, TrickShots.All.Length * 3);
            trickReward.text = NextTrickReward(stars);
            root.Q<ScrollView>("tricks-scroll").scrollOffset = Vector2.zero;
            Show(Screen.Tricks);
        }

        /// <summary>Plays a trick shot: its layout, solo from the south side, on the usual powder without wear.</summary>
        private void StartTrick(int index)
        {
            EndChallenge();
            TrickShot shot = TrickShots.All[index];
            trickIndex = index;
            turns.Puzzle = shot;
            turns.CustomLayout = shot.Layout(runner.Board);
            PhysicsConfig physics = TrickShots.Physics(runner.Physics);
            runner.Physics.TableDeceleration = physics.TableDeceleration;
            runner.Physics.PowderWearFactor = physics.PowderWearFactor;
            StartSeats(new[] { GameSettings.SeatPerson }, false);
            ShowToast(MatchText.TrickHelp(shot), 4.5f);
        }

        /// <summary>A trick shot made: its stars (the best kept), and on to the next one or try again.</summary>
        private void ShowTrickResult(TrickShotGame trick)
        {
            TrickShot shot = trick.Puzzle;
            int stars = shot.Stars(trick.Count);
            Records.SetTrickStars(shot.Id, stars);
            Records.CountTrickStars();
            if (gameAudio != null) gameAudio.PlayBoardEnd(true, true);
            resultTitle.text = Loc.T("trick.done");
            resultDetail.text = shot.OneStroke ? Loc.T("trick.detail.once", trick.Count) : Loc.T("trick.detail.clear", trick.Count, shot.Par);
            resultRows.Clear();
            resultRows.Add(Stars(stars, "result-stars"));
            SetVisible(resultTrophy, true);
            StartConfetti();
            bool next = trickIndex + 1 < TrickShots.All.Length;
            resultNext.text = Loc.T(next ? "trick.next" : "result.again");
            SetVisible(resultNext, true);
            SetVisible(resultAgain, next);
            SetVisible(resultReplay, CanReplayHere);
            Show(Screen.Result);
        }

        /// <summary>The next star reward still to earn ("Next reward · 30 stars: Rosewood board"), or that all are earned.</summary>
        private static string NextTrickReward(int stars)
        {
            if (!Records.Has("trick10")) return Loc.T("trick.reward.next.stars", Records.TrickStarsFew, RewardName("trick10"));
            if (!Records.Has("trick30")) return Loc.T("trick.reward.next.stars", Records.TrickStarsMany, RewardName("trick30"));
            if (!Records.Has("trickall")) return Loc.T("trick.reward.next.all", RewardName("trickall"));
            return Loc.T("trick.reward.done");
        }

        /// <summary>The look an achievement opens, with its kind: "Amethyst striker".</summary>
        private static string RewardName(string achievement)
        {
            foreach (Cosmetics.Look look in Cosmetics.Strikers) if (look.UnlockedBy == achievement) return Loc.T("trick.reward.striker", Loc.T("skin." + look.Id));
            foreach (Cosmetics.Look look in Cosmetics.Boards) if (look.UnlockedBy == achievement) return Loc.T("trick.reward.board", Loc.T("finish." + look.Id));
            foreach (Cosmetics.Look look in Cosmetics.Coins) if (look.UnlockedBy == achievement) return Loc.T("trick.reward.coins", Loc.T("coins." + look.Id));
            return "";
        }

        /// <summary>Three stars in a row, the first <paramref name="earned"/> lit.</summary>
        private static VisualElement Stars(int earned, string style)
        {
            var row = new VisualElement();
            row.AddToClassList(style);
            for (int s = 0; s < 3; s++)
            {
                var star = new VisualElement();
                star.AddToClassList("star");
                star.EnableInClassList("earned", s < earned);
                star.style.backgroundImage = new StyleBackground(StarTexture());
                row.Add(star);
            }

            return row;
        }

        private static Texture2D starTexture;

        /// <summary>A white five-pointed star, tinted by the styles; drawn once, smoothed by 4x4 samples a pixel.</summary>
        private static Texture2D StarTexture()
        {
            if (starTexture != null) return starTexture;
            const int size = 64, samples = 4;
            var points = new Vector2[10];
            for (int i = 0; i < points.Length; i++)
            {
                float angle = Mathf.PI / 2 + i * Mathf.PI / 5;
                float radius = i % 2 == 0 ? 0.48f : 0.2f;
                points[i] = new Vector2(0.5f + radius * Mathf.Cos(angle), 0.53f + radius * Mathf.Sin(angle));
            }

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int inside = 0;
                    for (int sy = 0; sy < samples; sy++)
                    {
                        for (int sx = 0; sx < samples; sx++)
                        {
                            var p = new Vector2((x + (sx + 0.5f) / samples) / size, (y + (sy + 0.5f) / samples) / size);
                            if (InsidePolygon(points, p)) inside++;
                        }
                    }

                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255 * inside / (samples * samples)));
                }
            }

            starTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Star", wrapMode = TextureWrapMode.Clamp };
            starTexture.SetPixels32(pixels);
            starTexture.Apply();
            return starTexture;
        }

        private static bool InsidePolygon(Vector2[] polygon, Vector2 p)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                Vector2 a = polygon[i], b = polygon[j];
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
            }

            return inside;
        }

        // ---------- quick messages ----------

        private bool EmoteMenuOpen => emoteMenu != null && !emoteMenu.ClassListContains("hidden");

        private void ToggleEmoteMenu()
        {
            if (EmoteMenuOpen)
            {
                CloseEmoteMenu();
                return;
            }

            if (screen != Screen.Playing || !online.CanEmote) return;
            CloseViewMenu();
            Rect button = emoteButton.worldBound, area = hud.worldBound;
            emoteMenu.style.top = topBar.worldBound.yMax - area.y + 10;
            if (GameSettings.LeftHanded)
            {
                emoteMenu.style.left = Mathf.Max(8, button.xMin - area.x);
                emoteMenu.style.right = StyleKeyword.Auto;
            }
            else
            {
                emoteMenu.style.right = Mathf.Max(8, area.xMax - button.xMax);
                emoteMenu.style.left = StyleKeyword.Auto;
            }

            SetVisible(viewMenuScrim, true);
            SetVisible(emoteMenu, true);
        }

        private void CloseEmoteMenu()
        {
            if (emoteMenu == null || !EmoteMenuOpen) return;
            SetVisible(emoteMenu, false);
            if (!ViewMenuOpen) SetVisible(viewMenuScrim, false);
        }

        /// <summary>Sends a quick message to the table, at most one every second and a half.</summary>
        private void SendEmote(int emote)
        {
            CloseEmoteMenu();
            if (Time.unscaledTime - lastEmote < 1.5f) return;
            lastEmote = Time.unscaledTime;
            online.SendEmote(emote);
        }

        /// <summary>A quick message from a player: a bubble under their side's panel for a couple of seconds.</summary>
        private void OnEmoted(int player, int emote)
        {
            IMatch game = view?.Match;
            if (view != (IMatchView)online || game == null || player < 0 || player >= game.PlayerCount || emote < 0 || emote > 3)
            {
                return;
            }

            int side = game.SideOf(player);
            if (side < 0 || side >= sidePanels.Count) return;
            VisualElement panel = sidePanels[side].Root;
            Label bubble = panel.Q<Label>(className: "emote-bubble");
            if (bubble == null)
            {
                bubble = new Label { pickingMode = PickingMode.Ignore };
                bubble.AddToClassList("emote-bubble");
                panel.Add(bubble);
            }

            bubble.text = Loc.T("emote." + emote);
            bubble.style.display = DisplayStyle.Flex;
            bubble.style.opacity = 1;
            bubbles[bubble] = 0;
        }

        private void UpdateBubbles()
        {
            if (bubbles.Count == 0) return;
            foreach (Label bubble in bubbles.Keys.ToList())
            {
                float age = bubbles[bubble] + Time.unscaledDeltaTime;
                bubbles[bubble] = age;
                bubble.style.opacity = Mathf.Clamp01((2.4f - age) / 0.4f);
                if (age >= 2.4f)
                {
                    bubble.style.display = DisplayStyle.None;
                    bubbles.Remove(bubble);
                }
            }
        }

        // ---------- toast ----------

        /// <summary>A message across the top of the screen for a few seconds (achievements, the challenge's goal).</summary>
        private void ShowToast(string text, float seconds = 3f)
        {
            if (toast == null)
            {
                toast = new Label { pickingMode = PickingMode.Ignore };
                toast.AddToClassList("toast");
                root.Add(toast);
            }

            toast.text = text;
            toast.style.display = DisplayStyle.Flex;
            toast.style.opacity = 0;
            toast.BringToFront();
            toastAge = 0;
            toastSeconds = seconds;
        }

        private void UpdateToast()
        {
            if (toastAge < 0 || toast == null) return;
            toastAge += Time.unscaledDeltaTime;
            toast.style.opacity = Mathf.Min(Mathf.Clamp01(toastAge / 0.2f), Mathf.Clamp01((toastSeconds - toastAge) / 0.5f));
            if (toastAge >= toastSeconds)
            {
                toast.style.display = DisplayStyle.None;
                toastAge = -1;
            }
        }

        // ---------- logo screen ----------

        private VisualElement splash;
        private VisualElement splashLogo;
        private float splashAge = -1;
        private const float SplashHold = 1.7f;
        private const float SplashFade = 0.5f;

        /// <summary>
        /// At start, the logo fades in over the screen, stays a moment and the whole screen fades out onto the menu
        /// (about two seconds; a tap skips to the fade). It also covers the first frames while everything warms up.
        /// Faded in code and only hidden at the end: a USS transition on it, followed by removing it, upset the text
        /// drawing of the whole panel in Unity 6.3.
        /// </summary>
        private void ShowSplash()
        {
            splash = new VisualElement { name = "splash" };
            splash.AddToClassList("splash");
            splashLogo = new VisualElement { pickingMode = PickingMode.Ignore };
            splashLogo.AddToClassList("splash-logo");
            splashLogo.style.opacity = 0;
            splash.Add(splashLogo);
            root.Add(splash);
            splash.RegisterCallback<PointerDownEvent>(_ => splashAge = Mathf.Max(splashAge, SplashHold));
            splashAge = 0;
        }

        private void UpdateSplash()
        {
            if (splashAge < 0 || splash == null)
            {
                return;
            }

            splashAge += Mathf.Min(Time.unscaledDeltaTime, 0.05f);   // the first frames can be long: do not skip the fade-in
            splashLogo.style.opacity = Mathf.Clamp01((splashAge - 0.05f) / 0.5f);
            float fade = Mathf.Clamp01((splashAge - SplashHold) / SplashFade);
            splash.style.opacity = 1 - fade;
            if (fade >= 1)
            {
                splash.style.display = DisplayStyle.None;
                splash.pickingMode = PickingMode.Ignore;
                splashAge = -1;
            }
        }

        // ---------- confetti ----------

        private struct Confetto
        {
            public VisualElement Element;
            public Vector2 Position;
            public Vector2 Velocity;
            public float Spin;
            public float Angle;
            public float Phase;
            public float Age;
        }

        private readonly List<Confetto> confetti = new List<Confetto>();
        private VisualElement confettiLayer;

        private static readonly Color[] ConfettiColors =
        {
            new Color(1f, 0.82f, 0.3f), new Color(0.91f, 0.27f, 0.24f), new Color(0.98f, 0.95f, 0.89f),
            new Color(0.3f, 0.76f, 0.48f), new Color(0.3f, 0.64f, 1f), new Color(1f, 0.6f, 0.24f),
        };

        /// <summary>
        /// A match won here: paper confetti tumbles down the result screen, in front of its dimming and behind its card,
        /// fluttering (it spins and seems to turn over) for a few seconds.
        /// </summary>
        private void StartConfetti()
        {
            ClearConfetti();
            if (confettiLayer == null)
            {
                confettiLayer = new VisualElement { name = "confetti", pickingMode = PickingMode.Ignore };
                confettiLayer.style.position = Position.Absolute;
                confettiLayer.style.left = confettiLayer.style.top = confettiLayer.style.right = confettiLayer.style.bottom = 0;
                result.Insert(0, confettiLayer);
            }

            float width = Mathf.Max(root.layout.width, 400), height = Mathf.Max(root.layout.height, 400);
            for (int i = 0; i < 90; i++)
            {
                var e = new VisualElement { pickingMode = PickingMode.Ignore };
                e.style.position = Position.Absolute;
                e.style.width = Random.Range(12f, 22f);
                e.style.height = Random.Range(7f, 12f);
                e.style.backgroundColor = ConfettiColors[Random.Range(0, ConfettiColors.Length)];
                e.style.borderTopLeftRadius = e.style.borderTopRightRadius = e.style.borderBottomLeftRadius = e.style.borderBottomRightRadius = 2;
                confettiLayer.Add(e);
                confetti.Add(new Confetto
                {
                    Element = e,
                    Position = new Vector2(Random.Range(0, width), Random.Range(-height * 0.7f, -20f)),
                    Velocity = new Vector2(Random.Range(-60f, 60f), Random.Range(260f, 480f)),
                    Spin = Random.Range(-540f, 540f),
                    Angle = Random.Range(0f, 360f),
                    Phase = Random.Range(0f, 6.3f),
                });
            }

            UpdateConfetti();
        }

        private void UpdateConfetti()
        {
            if (confetti.Count == 0)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            float bottom = Mathf.Max(root.layout.height, 400) + 40;
            for (int i = confetti.Count - 1; i >= 0; i--)
            {
                Confetto c = confetti[i];
                c.Age += dt;
                c.Position += new Vector2(c.Velocity.x + 70 * Mathf.Sin(c.Age * 2.6f + c.Phase), c.Velocity.y) * dt;
                c.Angle += c.Spin * dt;
                if (c.Position.y > bottom || c.Age > 7)
                {
                    c.Element.RemoveFromHierarchy();
                    confetti.RemoveAt(i);
                    continue;
                }

                // Turning over: its width narrows and widens as it tumbles.
                float turn = Mathf.Max(0.12f, Mathf.Abs(Mathf.Cos(c.Age * 5.5f + c.Phase)));
                c.Element.style.left = c.Position.x;
                c.Element.style.top = c.Position.y;
                c.Element.style.rotate = new Rotate(c.Angle);
                c.Element.style.scale = new Scale(new Vector2(turn, 1));
                confetti[i] = c;
            }
        }

        private void ClearConfetti()
        {
            foreach (Confetto c in confetti) c.Element.RemoveFromHierarchy();
            confetti.Clear();
        }

        private void ClearPops()
        {
            foreach ((Label label, _, _) in pops) label.RemoveFromHierarchy();
            pops.Clear();
        }

        /// <summary>
        /// Pops a label for a moment when the number it shows changes (only when it goes down, with
        /// <paramref name="downOnly"/>). Nothing pops the first time a label is seen or after the match changes.
        /// </summary>
        private void PopOnChange(VisualElement label, int value, bool downOnly)
        {
            if (view != lastShownView)
            {
                lastShown.Clear();
                lastShownView = view;
            }

            if (lastShown.TryGetValue(label, out int was) && was != value && (!downOnly || value < was))
            {
                label.AddToClassList("bump");
                label.schedule.Execute(() => label.RemoveFromClassList("bump")).StartingIn(150);
            }

            lastShown[label] = value;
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
            SetSwitch(highlightsToggle, GameSettings.ShotHighlights);
            SetSwitch(shakeToggle, GameSettings.ScreenShake);
            SetSwitch(bigTextToggle, GameSettings.BigText);
            SetSwitch(leftHandToggle, GameSettings.LeftHanded);
            aimWidthButton.text = Loc.T(AimWidthKeys[GameSettings.AimLineWidth]);
            root.EnableInClassList("big-text", GameSettings.BigText);
            root.EnableInClassList("left-hand", GameSettings.LeftHanded);
            if (aimGuide != null) aimGuide.WidthScale = AimWidthScales[GameSettings.AimLineWidth];
            Cosmetics.Look strikerLook = Cosmetics.Chosen(Cosmetics.Strikers, GameSettings.StrikerSkin);
            Cosmetics.Look boardLook = Cosmetics.Chosen(Cosmetics.Boards, GameSettings.BoardFinish);
            if (boardView != null) boardView.SetLooks(strikerLook.Id, strikerLook.Tint, Cosmetics.Chosen(Cosmetics.Coins, GameSettings.CoinSet).Id, boardLook.Id, boardLook.Tint);
            SetSwitch(timerToggle, GameSettings.TurnTimer);
            SetSwitch(debugToggle, GameSettings.DebugInfo);
            volumeSlider.SetValueWithoutNotify(GameSettings.Volume);
            volumeSlider.SetEnabled(GameSettings.Sound);
            SetSwitch(musicToggle, GameSettings.Music);
            SetSwitch(graphicsToggle, GameSettings.HighGraphics);
            musicSlider.SetValueWithoutNotify(GameSettings.MusicVolume);
            musicSlider.SetEnabled(GameSettings.Music);

            Haptics.Enabled = GameSettings.Vibration;
            turns.TurnTimerSeconds = GameSettings.TurnTimer ? 30 : 0;
            turns.DebugKeys = GameSettings.DebugInfo;
            if (aimGuide != null) aimGuide.ShowPrediction = GameSettings.AimGuide;
            if (gameAudio != null) gameAudio.Volume = GameSettings.Sound ? GameSettings.Volume : 0;
            if (gameMusic != null) gameMusic.Volume = GameSettings.Music ? GameSettings.MusicVolume : 0;

            // Only on a change: switching levels rebuilds render targets and re-renders the reflections.
            if (graphicsQuality != null && appliedGraphics != GameSettings.HighGraphics)
            {
                appliedGraphics = GameSettings.HighGraphics;
                graphicsQuality.SetHigh(GameSettings.HighGraphics);
            }
            if (debugController != null) debugController.enabled = GameSettings.DebugInfo;
            ApplyPowder();
        }

        /// <summary>
        /// Sets the board friction and powder wear from the settings. Only on a change, so values tried in the
        /// developer panel survive other settings changes. Local games feel them from the next shot; an online
        /// match keeps what the host started it with, and a new one starts with these.
        /// </summary>
        private void ApplyPowder()
        {
            float powder = GameSettings.Powder;
            powderSlider.SetValueWithoutNotify(powder);
            powderValue.text = PowderText(powder);
            bool wear = GameSettings.PowderWear;
            SetSwitch(wearToggle, wear);
            if (trickIndex >= 0) return;   // trick shots keep their own powder (applied again when they end)
            if (powder != appliedPowder)
            {
                appliedPowder = powder;
                runner.Physics.TableDeceleration = BoardPowder.ToDeceleration(powder);
            }

            if (wear != appliedWear)
            {
                appliedWear = wear;
                runner.Physics.PowderWearFactor = wear ? BoardPowder.WearFactor(BoardPowder.DefaultWearPerShot) : 1;
            }
        }

        /// <summary>" · powder 80%": what is left of the board's fresh powder, when it wears off.</summary>
        private string PowderLeftText()
        {
            CarromSimulation sim = runner.Simulation;
            if (sim == null || !(sim.Physics.PowderWearFactor > 1))
            {
                return "";
            }

            double fresh = BoardPowder.FromDeceleration(sim.Physics.TableDeceleration);
            if (fresh < 0.01)
            {
                return "";
            }

            double left = BoardPowder.FromDeceleration(sim.NextShotTableDeceleration) / fresh;
            return " · " + Loc.T("label.powderleft", Mathf.RoundToInt((float)left * 100));
        }

        private static string PowderText(float powder)
        {
            string amount = Loc.T(powder < 0.2f ? "powder.verylight" : powder < 0.4f ? "powder.light" : powder < 0.6f ? "powder.normal" : powder < 0.8f ? "powder.heavy" : "powder.veryheavy");
            return Loc.T("powder.value", amount, BoardPowder.SlideFactor(powder).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
        }

        private static void SetSwitch(Button b, bool on)
        {
            b.text = Loc.T(on ? "switch.on" : "switch.off");
            b.EnableInClassList("on", on);
        }

        // ---------- match events ----------

        private void OnTurnStarted()
        {
            IMatch game = view?.Match;
            if (game == null || game.CurrentPlayer == lastTurnPlayer || game.Mode == GameMode.Solo)
            {
                return;
            }

            lastTurnPlayer = game.CurrentPlayer;
            if (view.IsLocalHuman(game.CurrentPlayer))
            {
                ShowBanner(view.IsYou(game.CurrentPlayer) ? Loc.T("banner.yourturn") : Loc.T("banner.turn", view.NameOf(game.CurrentPlayer)));
                if (boardEffects != null) boardEffects.TurnGlow(game.SeatOf(game.CurrentPlayer));
                if (gameAudio != null) gameAudio.PlayYourTurn();
            }
        }

        private void OnStrokeResolved(StrokeOutcome o)
        {
            CountStroke(o);
            if (o.QueenCovered && boardEffects != null) boardEffects.QueenCovered();
            if (o.Foul != FoulKind.None) ShowBanner(Loc.T("banner.foul"));
            else if (o.QueenCovered) ShowBanner(Loc.T("banner.queencovered"));
            else if (o.QueenAwaitingCover) ShowBanner(Loc.T("banner.coverqueen"));
            else if (o.QueenReturned) ShowBanner(Loc.T("banner.queenreturned"));

            if (gameAudio == null) return;
            if (o.Foul != FoulKind.None) gameAudio.PlayFoul();
            else if (o.QueenCovered) gameAudio.PlayQueenCovered();
        }

        private void OnBoardEnded(StrokeOutcome o)
        {
            if (view == null) return;
            CountBoard(o);
            IMatch game = view.Match;
            if (game is TrickShotGame trick && trickIndex >= 0)
            {
                // A miss, and why: the same layout comes back by itself for the next attempt.
                if (!o.MatchOver) ShowBanner(MatchText.TrickMissText(trick.LastMiss));
                else ShowTrickResult(trick);
                return;
            }

            bool solo = game.Mode == GameMode.Solo;
            bool points = game.Mode == GameMode.FreeForAll;
            int winnerSide = o.BoardWinner;
            string winner = winnerSide >= 0 ? view.SideName(winnerSide) : "";
            bool you = winnerSide >= 0 && SideHasYou(winnerSide);
            bool team = game.Mode == GameMode.Doubles;   // two names: "win", not "wins", in English
            bool localWin = solo || you || (winnerSide >= 0 && SideHasLocalHuman(winnerSide));
            if (gameAudio != null) gameAudio.PlayBoardEnd(localWin, o.MatchOver);

            // A points round goes on to the next board: nobody has won yet, somebody leads.
            bool roundGoesOn = points && !o.MatchOver;
            string leads = winnerSide < 0 ? Loc.T("result.level") : you ? Loc.T("result.leads.you") : Loc.T(team ? "result.leads.plural" : "result.leads", winner);
            string winsBoard = you ? Loc.T("result.youwinboard") : Loc.T(team ? "result.winsboard.plural" : "result.winsboard", winner);

            if (!o.MatchOver && view.AutoContinueBoards)
            {
                ShowBanner(roundGoesOn ? leads : winnerSide >= 0 ? winsBoard : Loc.T("status.boardover"));
                return;
            }

            if (solo && challengeDay != 0)
            {
                // The day's challenge: cleared within its par or not, and the day's best (kept by CountBoard).
                int strokes = o.Strokes;
                resultTitle.text = Loc.T(strokes <= DailyChallenge.Par ? "challenge.done" : "challenge.over");
                resultDetail.text = Loc.T("challenge.detail", strokes, DailyChallenge.Par);
                var rows = new List<(string, int)> { (Loc.T("result.thisgame"), strokes) };
                int best = Records.ChallengeBest(challengeDay);
                if (best > 0) rows.Add((Loc.T("challenge.best"), best));
                FillRows(rows, -1);
            }
            else if (solo)
            {
                // Only a person's clear counts as a record; the computer's is shown against it.
                bool person = view.IsLocalHuman(0);
                int strokes = o.Strokes;
                int best = GameSettings.BestSoloStrokes;
                bool record = person && (best == 0 || strokes < best);
                if (record) GameSettings.BestSoloStrokes = strokes;
                resultTitle.text = Loc.T(person ? "result.boardcleared" : "result.cpucleared");
                resultDetail.text = Loc.T("result.solodetail", strokes, game.Score(0)) + (record ? "   " + Loc.T("result.newbest") : "");
                var rows = new List<(string, int)> { (Loc.T(person ? "result.thisgame" : "name.computer"), strokes) };
                if (record || best > 0) rows.Add((Loc.T(person ? "result.best" : "result.yourbest"), record ? strokes : best));
                FillRows(rows, -1);
            }
            else
            {
                if (roundGoesOn)
                {
                    resultTitle.text = leads;
                }
                else if (winnerSide < 0)
                {
                    resultTitle.text = Loc.T("result.draw");
                }
                else if (o.MatchOver)
                {
                    resultTitle.text = you ? Loc.T("result.youwin") : Loc.T(team ? "result.wins.plural" : "result.wins", winner);
                }
                else
                {
                    resultTitle.text = winsBoard;
                }

                resultDetail.text = points
                    ? game is FreestyleGame round && round.Boards > 1
                        ? o.MatchOver ? Loc.T("result.finalround") : Loc.T("result.pointsafter", round.BoardNumber, round.Boards)
                        : Loc.T("result.final")
                    : Loc.T(o.BoardPoints == 1 ? "result.points.one" : "result.points.many", o.BoardPoints) + (o.QueenBonus ? " " + Loc.T("result.queenincl") : "");
                if (!o.MatchOver && game is CarromGame classic)
                {
                    resultDetail.text += "  ·  " + MatchText.Progress(classic);
                }

                var rows = new List<(string, int)>();
                for (int s = 0; s < game.SideCount; s++) rows.Add((view.SideName(s), game.Score(s)));
                if (points) rows = rows.OrderByDescending(r => r.Item2).ToList();
                FillRows(rows, points ? (winnerSide >= 0 ? 0 : -1) : winnerSide);
            }

            bool trophy = o.MatchOver && localWin && (!solo || view.IsLocalHuman(0));
            SetVisible(resultTrophy, trophy);
            if (trophy) StartConfetti();
            SetVisible(resultAgain, false);
            resultNext.text = Loc.T(o.MatchOver ? "result.again" : "result.next");
            // A real online table cannot simply play again: back to the menu, then find a table.
            SetVisible(resultNext, !(view == (IMatchView)online && online.IsNetworked && o.MatchOver));
            SetVisible(resultReplay, CanReplayHere);
            Show(Screen.Result);
        }

        private bool SideHasYou(int side)
        {
            IMatch game = view.Match;
            for (int p = 0; p < game.PlayerCount; p++)
            {
                if (game.SideOf(p) == side && view.IsYou(p)) return true;
            }

            return false;
        }

        private bool SideHasLocalHuman(int side)
        {
            IMatch game = view.Match;
            for (int p = 0; p < game.PlayerCount; p++)
            {
                if (game.SideOf(p) == side && view.IsLocalHuman(p)) return true;
            }

            return false;
        }

        private void FillRows(IReadOnlyList<(string name, int score)> rows, int highlight)
        {
            resultRows.Clear();
            for (int i = 0; i < rows.Count; i++)
            {
                var row = new VisualElement();
                row.AddToClassList("result-row");
                if (i == highlight) row.AddToClassList("winner");
                var name = new Label(rows[i].name);
                name.AddToClassList("result-row-name");
                var score = new Label(rows[i].score.ToString());
                score.AddToClassList("result-row-score");
                row.Add(name);
                row.Add(score);
                resultRows.Add(row);
            }
        }

        // ---------- per frame ----------

        // The Android back button (and gesture) comes in as the keyboard's Escape, pressed and released within one
        // frame, which Keyboard.escapeKey.wasPressedThisFrame misses (a known Input System issue): the press is
        // caught from the input events themselves, and acted on in Update.
        private bool backPressed;

        private void OnInputEvent(UnityEngine.InputSystem.LowLevel.InputEventPtr eventPtr, InputDevice device)
        {
            if (!(device is Keyboard keyboard)) return;
            if (!eventPtr.IsA<UnityEngine.InputSystem.LowLevel.StateEvent>() && !eventPtr.IsA<UnityEngine.InputSystem.LowLevel.DeltaStateEvent>()) return;
            if (keyboard.escapeKey.ReadValueFromEvent(eventPtr, out float value) && keyboard.escapeKey.IsValueConsideredPressed(value))
            {
                backPressed = true;
            }
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            bool back = backPressed || (kb != null && kb.escapeKey.wasPressedThisFrame);
            backPressed = false;
            if (back)
            {
                if (ViewMenuOpen) CloseViewMenu();
                else if (screen == Screen.Playing) Pause();
                else if (screen == Screen.Paused) Resume();
                else if (screen == Screen.Settings) CloseSettings();
                else if (screen == Screen.Rules) CloseRules();
                else if (screen == Screen.Records || screen == Screen.Looks || screen == Screen.Tricks) Show(Screen.Menu);
                else if (screen == Screen.Language) Show(Screen.Settings);
                else if (screen == Screen.Online) OnlineBack();
                else if (screen == Screen.Replay) runner.StopReplay();
            }

            if (kb != null && kb.tabKey.wasPressedThisFrame && screen == Screen.Playing)
            {
                NextSide();
            }

            // A tap ends a replay early (not the tap on the button that started it).
            if (screen == Screen.Replay && Time.unscaledTime - replayStarted > 0.35f)
            {
                Pointer pointer = Pointer.current;
                if (pointer != null && pointer.press.wasPressedThisFrame) runner.StopReplay();
            }

            UpdatePops();
            UpdateConfetti();
            UpdateSplash();
            UpdateToast();
            UpdateBubbles();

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
            IMatch game = view?.Match;
            if (game == null)
            {
                status.text = Loc.T("status.connecting");
                return;
            }

            EnsurePanels(game);
            CarromSimulation sim = view.Simulation;
            for (int side = 0; side < game.SideCount; side++)
            {
                SidePanel panel = sidePanels[side];
                int player = FirstPlayerOf(game, side);
                DiscKind color = game.ColorOf(player);
                panel.Name.text = view.SideName(side);
                bool many = game.SideCount > 2;
                FitToWidth(panel.Name, many ? 24 : 30, many ? 14 : 16);
                panel.Score.text = game.Score(side).ToString();
                PopOnChange(panel.Score, game.Score(side), false);

                bool classic = color != DiscKind.Striker;
                panel.Chip.EnableInClassList("white", classic && color == DiscKind.White);
                panel.Chip.EnableInClassList("black", classic && color == DiscKind.Black);
                panel.Chip.style.backgroundColor = classic ? CoinColor(color) : new StyleColor(StyleKeyword.Null);
                for (int k = 0; k < 4; k++) panel.Chip.EnableInClassList($"p{k}", !classic && k == side);

                // Every computer level on the side ("Hard/Normal" for a mixed team).
                string levels = string.Join("/", Enumerable.Range(0, game.PlayerCount)
                    .Where(p => game.SideOf(p) == side && p < playerTags.Length && playerTags[p].Length > 0)
                    .Select(p => playerTags[p]).Distinct());
                string tag = levels.Length > 0 ? levels + " · " : "";
                if (game.Mode == GameMode.Solo)
                {
                    int best = GameSettings.BestSoloStrokes;
                    panel.Detail.text = Loc.T("panel.strokes", game.LastOutcome?.Strokes ?? 0) + (best > 0 ? " · " + Loc.T("panel.best", best) : "");
                }
                else if (classic)
                {
                    int left = MatchUtil.CountOnBoard(sim, color);
                    PopOnChange(panel.Detail, left, true);
                    int owed = game.Owed(side);
                    panel.Detail.text = tag + Loc.T("panel.left", left) + (owed > 0 ? " · " + Loc.T("panel.owes", owed) : "");
                    panel.Detail.EnableInClassList("warn", owed > 0);
                }
                else
                {
                    panel.Detail.text = tag.Length > 0 ? tag.Substring(0, tag.Length - 3) : view.IsLocalHuman(player) ? "" : Loc.T("panel.online");
                }

                panel.Root.EnableInClassList("active", !game.BoardOver && game.SideOf(game.CurrentPlayer) == side && game.Mode != GameMode.Solo);
            }

            boardLabel.text = view.MatchLabel + PowderLeftText();
            queenLabel.text = game.Queen switch
            {
                QueenStatus.OnBoard => Loc.T("queen.onboard"),
                QueenStatus.AwaitingCover => Loc.T("banner.coverqueen"),
                _ => Loc.T("queen.who", ShortName(view.NameOf(game.QueenPlayer))),
            };
            queenPill.EnableInClassList("alert", game.Queen == QueenStatus.AwaitingCover);
            // A board laid out without the queen (the day's challenge, trick shots) has nothing to say about it.
            SetVisible(queenPill, game.Queen != QueenStatus.OnBoard || (view.Simulation != null && MatchUtil.CountOnBoard(view.Simulation, DiscKind.Queen) > 0));

            int current = game.CurrentPlayer;
            bool local = view.IsLocalHuman(current);
            string currentName = view.NameOf(current);
            if (game.BoardOver)
            {
                // A missed trick shot is only a pause before the next attempt (its banner says why).
                status.text = game is TrickShotGame && !game.MatchOver ? " " : Loc.T("status.boardover");
            }
            else if (runner.IsShotRunning)
            {
                status.text = " ";
            }
            else if (local && view == (IMatchView)turns && turns.HintThinking)
            {
                status.text = Loc.T("status.hint");
            }
            else if (game.Mode == GameMode.Solo && local)
            {
                status.text = Loc.T("status.pull");
            }
            else if (view.AiThinking)
            {
                status.text = Loc.T("status.thinking", currentName);
            }
            else if (!local)
            {
                status.text = Loc.T(view.IsComputer(current) ? "status.aiming" : "status.playing", currentName);
            }
            else
            {
                status.text = view.IsYou(current) ? Loc.T("status.yourturn") : Loc.T("status.turn", currentName);
            }

            message.text = view.LastMessage;

            bool sides = view == (IMatchView)turns && game.AnySeat && !game.BoardOver && local;
            SetVisible(sideButton, sides);
            sideButton.SetEnabled(sides && turns.CanChangeSide);

            // Hints: on this device only, while somebody here plays; lit while one is planned or shown.
            bool hints = view == (IMatchView)turns && turns.HasHuman;
            SetVisible(hintButton, hints);
            SetVisible(emoteButton, view == (IMatchView)online && online.IsNetworked && online.CanEmote);
            if (hints)
            {
                hintButton.text = Loc.T("hud.hint", turns.HintsLeftNow);
                hintButton.SetEnabled(turns.CanAskHint);
                hintButton.EnableInClassList("active", turns.HintThinking || turns.HintShowing);
            }

            bool timer = local && view.TurnTimeLimit > 0 && !game.BoardOver && game.Mode != GameMode.Solo;
            timerTrack.style.visibility = timer ? Visibility.Visible : Visibility.Hidden;
            float timeLeft = view.TurnTimeLeft;
            if (timer)
            {
                float fraction = Mathf.Clamp01(timeLeft / view.TurnTimeLimit);
                timerFill.style.width = Length.Percent(fraction * 100);
                timerFill.EnableInClassList("warn", timeLeft <= TimeWarningSeconds && timeLeft > 5);
                timerFill.EnableInClassList("low", timeLeft <= 5);

                // Once per turn, as the clock passes the warning mark (not when a turn starts below it).
                if (timeLeft <= TimeWarningSeconds && lastTimeLeft > TimeWarningSeconds)
                {
                    WarnTimeRunningOut();
                }
            }

            lastTimeLeft = timer ? timeLeft : 0;
        }

        /// <summary>Ten seconds left on this player's turn: a banner, two beeps and a buzz.</summary>
        private void WarnTimeRunningOut()
        {
            ShowBanner(Loc.T("banner.timewarn", TimeWarningSeconds));
            if (gameAudio != null) gameAudio.PlayTimeWarning();
            Haptics.Pulse(60);
            TimeWarnings++;
        }

        private static int FirstPlayerOf(IMatch game, int side)
        {
            for (int p = 0; p < game.PlayerCount; p++)
            {
                if (game.SideOf(p) == side) return p;
            }

            return side;
        }

        /// <summary>One panel per scoring side; rebuilt when the number of sides changes.</summary>
        private void EnsurePanels(IMatch game)
        {
            if (sidePanels.Count == game.SideCount)
            {
                return;
            }

            playersRow.Clear();
            sidePanels.Clear();
            playersRow.EnableInClassList("many", game.SideCount > 2);
            for (int s = 0; s < game.SideCount; s++)
            {
                var panel = new SidePanel { Root = new VisualElement(), Chip = new VisualElement(), Name = new Label(), Detail = new Label(), Score = new Label() };
                panel.Root.AddToClassList("player-panel");
                panel.Chip.AddToClassList("chip");
                var text = new VisualElement { pickingMode = PickingMode.Ignore };
                text.AddToClassList("player-text");
                panel.Name.AddToClassList("player-name");
                panel.Detail.AddToClassList("player-detail");
                panel.Score.AddToClassList("player-score");
                text.Add(panel.Name);
                text.Add(panel.Detail);
                panel.Root.Add(panel.Chip);
                panel.Root.Add(text);
                panel.Root.Add(panel.Score);
                playersRow.Add(panel.Root);
                sidePanels.Add(panel);
            }
        }

        /// <summary>
        /// Shrinks a one-line label's font so its text fits the label's width (a long name, two names in doubles,
        /// a narrow screen), down to <paramref name="minSize"/>; grows it back up to <paramref name="maxSize"/>
        /// when the text is shorter again. Width grows in step with the font size, so one measurement is enough.
        /// </summary>
        private static void FitToWidth(Label label, float maxSize, float minSize)
        {
            float width = label.contentRect.width;
            if (width <= 1 || string.IsNullOrEmpty(label.text))
            {
                return;
            }

            float size = label.resolvedStyle.fontSize;
            float measured = label.MeasureTextSize(label.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
            if (measured <= 0 || size <= 0)
            {
                return;
            }

            float fit = Mathf.Clamp(Mathf.Floor(size * width / measured), minSize, maxSize);
            if (Mathf.Abs(fit - size) >= 1)
            {
                label.style.fontSize = fit;
            }
        }

        private static string ShortName(string n)
        {
            int paren = n.IndexOf(" (", System.StringComparison.Ordinal);
            return paren > 0 ? n.Substring(0, paren) : n;
        }

        /// <summary>A highlight shot's coin just dropped: say what was special, over the board.</summary>
        private void OnHighlightDropped(ShotHighlight h)
        {
            if (view == null) return;
            switch (h.Main)
            {
                case HighlightReason.Queen: ShowBanner(Loc.T("shot.queen")); break;
                case HighlightReason.Finish: ShowBanner(Loc.T("shot.finish")); break;
                case HighlightReason.Bank: ShowBanner(Loc.T("shot.bank")); break;
                case HighlightReason.Combination: ShowBanner(Loc.T("shot.combo")); break;
                case HighlightReason.Several: ShowBanner(Loc.T("shot.several", h.Count)); break;
                case HighlightReason.Long: ShowBanner(Loc.T("shot.long")); break;
            }
        }

        /// <summary>
        /// The skin's trim on every card: a gold fret frame just inside its edge, and a gold divider under its
        /// title. Added once (the layout keeps them across language changes).
        /// </summary>
        private void AddCardTrim()
        {
            root.Query(className: "card").ForEach(card =>
            {
                if (card.Q(className: "card-frame") != null) return;
                var frame = new VisualElement { pickingMode = PickingMode.Ignore };
                frame.AddToClassList("card-frame");
                card.Add(frame);
            });

            foreach (string titleClass in new[] { "title", "card-title" })
            {
                root.Query<Label>(className: titleClass).ForEach(title =>
                {
                    VisualElement parent = title.parent;
                    int at = parent.IndexOf(title) + 1;
                    if (at < parent.childCount && parent[at].ClassListContains("title-divider")) return;
                    var divider = new VisualElement { pickingMode = PickingMode.Ignore };
                    divider.AddToClassList("title-divider");
                    divider.EnableInClassList("wide", titleClass == "title");
                    parent.Insert(at, divider);
                });
            }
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
