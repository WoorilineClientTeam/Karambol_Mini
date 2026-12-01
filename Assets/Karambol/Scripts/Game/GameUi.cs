using System.Collections.Generic;
using System.Linq;
using Karambol.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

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
        [SerializeField] private AimGuideView aimGuide;
        [SerializeField] private GameAudio gameAudio;
        [SerializeField] private GameMusic gameMusic;
        [SerializeField] private GraphicsQuality graphicsQuality;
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

        private static readonly string[] Levels = { "Easy", "Normal", "Hard" };
        private static readonly int[] SeatCounts = { 1, 2, 4 };

        /// <summary>Seconds left on a person's turn when they are warned.</summary>
        private const int TimeWarningSeconds = 10;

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

        /// <summary>Shown before the coin count, e.g. a computer's level.</summary>
        private string[] playerTags = { "", "" };

        private IMatchView view;
        private Screen screen = Screen.Menu;
        private Screen settingsReturn = Screen.Menu;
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
            root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            Bind();

            Subscribe(turns);
            Subscribe(online);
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
        }

        private void OnPresetChanged(CameraPreset preset)
        {
            if (GameSettings.CameraView != (int)preset)
            {
                GameSettings.CameraView = (int)preset;
            }

            if (screen == Screen.Playing)
            {
                string name = preset switch
                {
                    CameraPreset.Top => "Top down",
                    CameraPreset.Low => "Low angle",
                    CameraPreset.Side => "Side",
                    _ => "Standard",
                };
                ShowBanner($"View: {name}");
            }
        }

        private void OnDisable()
        {
            Unsubscribe(turns);
            Unsubscribe(online);
            GameSettings.Changed -= ApplySettings;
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
            result = root.Q("result");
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
            for (int i = 0; i < SeatCounts.Length; i++)
            {
                int choice = i;
                Click($"watch-{SeatCounts[i]}", () => StartComputers(choice));
            }
            Click("menu-settings-button", () => OpenSettings(Screen.Menu));
            Click("quit-button", Quit);
            Click("pause-button", Pause);
            Click("view-button", () => cameraRig.CyclePreset());
            sideButton = Click("side-button", NextSide);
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
            SetVisible(menu, s == Screen.Menu);
            SetVisible(hud, s != Screen.Menu && !(s == Screen.Settings && settingsReturn == Screen.Menu));
            SetVisible(pause, s == Screen.Paused);
            SetVisible(settings, s == Screen.Settings);
            SetVisible(result, s == Screen.Result);

            // The menu has its own music; everything from a match (pause, settings, results) keeps the game's.
            bool menuSide = s == Screen.Menu || (s == Screen.Settings && settingsReturn == Screen.Menu);
            if (gameMusic != null) gameMusic.Play(menuSide ? GameMusic.Track.Menu : GameMusic.Track.Game);

            // Online matches keep running for everyone else, so pausing only covers the screen there.
            bool frozen = view != (IMatchView)online && (s == Screen.Paused || (s == Screen.Settings && settingsReturn == Screen.Paused));
            Time.timeScale = frozen ? 0 : 1;
        }

        private static void SetVisible(VisualElement e, bool visible) => e.EnableInClassList("hidden", !visible);

        private void ShowMenu()
        {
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
            bool onlineTest = OnlineTest(count);
            bool doubles = count == 4 && gameChoice == 0;

            Select(playersButtons, playersChoice);
            modeButtons[0].text = solo ? "Solo challenge" : count == 2 ? "Classic" : "Doubles 2 v 2";
            modeButtons[1].text = "Points";
            SetVisible(modeButtons[1], !solo);
            Select(modeButtons, solo ? 0 : gameChoice);
            SetVisible(whereGroup, !solo);
            Select(whereButtons, onlineTest ? 1 : 0);
            SetVisible(lengthGroup, !solo);
            RefreshLengths(count);

            int persons = onlineTest ? 1 : seats.Count(s => s == GameSettings.SeatPerson);
            for (int i = 0; i < seatButtons.Count; i++)
            {
                Button chip = seatButtons[i];
                SetVisible(chip, i < count);
                if (i >= count) continue;
                bool person = onlineTest ? i == 0 : seats[i] == GameSettings.SeatPerson;
                string who = onlineTest
                    ? (i == 0 ? "You" : $"Online {Levels[LevelIndex(seats[i])]}")
                    : person ? PlayerName(GameMode.Singles, seats, i) : $"CPU {Levels[seats[i] - 1]}";   // same name as in the game
                string where = doubles ? $"Team {(i % 2 == 0 ? "A" : "B")}" : $"Seat {i + 1}";
                chip.text = $"<size=75%>{where}</size>\n{who}";
                chip.EnableInClassList("selected", person);
            }

            seatsLabel.text = onlineTest ? "Seats · tap to change their level" : "Seats · tap to change";

            string help = (count, gameChoice) switch
            {
                (1, _) => "Clear the board in as few strokes as you can, shooting from any side.",
                (2, 0) => "One on one, ICF rules: pocket your colour, cover the queen.",
                (2, _) => "Every coin scores: white 20, black 10, queen 50.",
                (_, 0) => "Two teams of two; partners sit opposite and share a colour.",
                _ => "Four players, each for themselves; every coin scores.",
            };
            if (!solo && gameChoice == 1) help += pointsRound ? " Everyone breaks once; points add up." : " The first break is drawn.";
            if (onlineTest) help += "  Online play runs on a built-in test network for now.";
            else if (persons == 0) help += solo ? "  The computer plays; you watch." : "  Computers in every seat: you watch.";
            modeHelp.text = help;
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
                    name = length == MatchLength.Quick ? "One board" : "Round";
                    limits = length == MatchLength.Quick ? "first break drawn" : $"{count} boards, all break once";
                }
                else
                {
                    RulesConfig rules = new RulesConfig().WithLength(length);
                    name = length.ToString();
                    limits = rules.MaxBoards == 1 ? "1 board" : $"{rules.TargetScore} pts or {rules.MaxBoards} boards";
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

        private bool OnlineTest(int count) => playOnline && count > 1 && online != null;

        /// <summary>Seat code to an index into <see cref="Levels"/>; a person counts as Normal where only levels make sense.</summary>
        private static int LevelIndex(int seat) => seat == GameSettings.SeatPerson ? 1 : seat - 1;

        /// <summary>Person, Easy, Normal, Hard, person… (online: the other seats only change level).</summary>
        private void CycleSeat(int index)
        {
            int count = SeatCounts[playersChoice];
            int[] seats = seatSetups[playersChoice];
            if (index >= count) return;
            if (OnlineTest(count))
            {
                if (index == 0) return;
                seats[index] = (LevelIndex(seats[index]) + 1) % 3 + 1;   // Easy → Normal → Hard → Easy, as seat codes
            }
            else
            {
                seats[index] = (seats[index] + 1) % 4;
            }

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
            int count = SeatCounts[playersChoice];
            StartSeats(seatSetups[playersChoice], OnlineTest(count));
        }

        /// <summary>A computer in every seat: a person's seat gets a Normal computer, computers keep their level.</summary>
        private void StartComputers(int choice)
        {
            int[] seats = seatSetups[choice].Select(s => s == GameSettings.SeatPerson ? GameSettings.SeatNormal : s).ToArray();
            StartSeats(seats, false);
        }

        /// <summary>Starts a match with one entry of <paramref name="seats"/> per player (see <see cref="GameSettings.Seats"/>).</summary>
        private void StartSeats(int[] seats, bool onlineTest)
        {
            int count = seats.Length;
            GameMode mode = count == 1 ? GameMode.Solo : gameChoice == 1 ? GameMode.FreeForAll : count == 4 ? GameMode.Doubles : GameMode.Singles;
            lastTurnPlayer = -1;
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
                playerTags[p] = seats[p] == GameSettings.SeatPerson ? "" : Levels[LevelIndex(seats[p])];
            }

            turns.AutoContinueBoards = seats.All(s => s != GameSettings.SeatPerson);
            turns.StartMatch(mode, controls, names, ChosenLength);
            view = turns;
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
                return person ? $"Player {number}" : seats.Length == 1 ? "Computer" : $"Computer {number}";
            }

            if (person) return "You";
            if (seats.Length == 2) return "Computer";
            if (mode == GameMode.Doubles)
            {
                int you = System.Array.IndexOf(seats, GameSettings.SeatPerson);
                if (player % 2 == you % 2) return "Partner";
                int rival = 1 + Enumerable.Range(0, player).Count(p => p % 2 != you % 2);
                return $"Rival {rival}";
            }

            return $"Computer {number}";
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
            ShowBanner($"Side {cameraRig.Seat + 1} of {BoardSpec.SeatCount}");
        }

        private void Restart()
        {
            Show(Screen.Playing);
            lastTurnPlayer = -1;
            view?.Restart();
        }

        private void OpenSettings(Screen from)
        {
            settingsReturn = from;
            Show(Screen.Settings);
        }

        private void CloseSettings() => Show(settingsReturn);

        private void NextFromResult()
        {
            if (view == null) return;
            if (view.Match == null || view.Match.MatchOver)
            {
                Restart();
                return;
            }

            Show(Screen.Playing);
            view.ContinueToNextBoard();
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
            if (powder != appliedPowder)
            {
                appliedPowder = powder;
                runner.Physics.TableDeceleration = BoardPowder.ToDeceleration(powder);
            }

            bool wear = GameSettings.PowderWear;
            SetSwitch(wearToggle, wear);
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
            return $" · powder {Mathf.RoundToInt((float)left * 100)}%";
        }

        private static string PowderText(float powder)
        {
            string amount = powder < 0.2f ? "Very light" : powder < 0.4f ? "Light" : powder < 0.6f ? "Normal" : powder < 0.8f ? "Heavy" : "Very heavy";
            return $"{amount} · slides {BoardPowder.SlideFactor(powder):0.0}×";
        }

        private static void SetSwitch(Button b, bool on)
        {
            b.text = on ? "On" : "Off";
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
                string name = view.NameOf(game.CurrentPlayer);
                ShowBanner(name == "You" ? "Your turn" : $"{name}'s turn");
                if (gameAudio != null) gameAudio.PlayYourTurn();
            }
        }

        private void OnStrokeResolved(StrokeOutcome o)
        {
            if (o.Foul != FoulKind.None) ShowBanner("Foul!");
            else if (o.QueenCovered) ShowBanner("Queen covered!");
            else if (o.QueenAwaitingCover) ShowBanner("Cover the queen!");
            else if (o.QueenReturned) ShowBanner("Queen returned");

            if (gameAudio == null) return;
            if (o.Foul != FoulKind.None) gameAudio.PlayFoul();
            else if (o.QueenCovered) gameAudio.PlayQueenCovered();
        }

        private void OnBoardEnded(StrokeOutcome o)
        {
            if (view == null) return;
            IMatch game = view.Match;
            bool solo = game.Mode == GameMode.Solo;
            bool points = game.Mode == GameMode.FreeForAll;
            int winnerSide = o.BoardWinner;
            string winner = winnerSide >= 0 ? view.SideName(winnerSide) : "";
            bool you = winner == "You" || winner.StartsWith("You ");
            bool localWin = solo || you || (winnerSide >= 0 && SideHasLocalHuman(winnerSide));
            if (gameAudio != null) gameAudio.PlayBoardEnd(localWin, o.MatchOver);

            // A points round goes on to the next board: nobody has won yet, somebody leads.
            bool roundGoesOn = points && !o.MatchOver;
            string leads = winnerSide < 0 ? "Level so far" : you ? "You lead" : $"{winner} leads";

            if (!o.MatchOver && view.AutoContinueBoards)
            {
                ShowBanner(roundGoesOn ? leads : winnerSide >= 0 ? $"{winner} {(you ? "win" : "wins")} the board" : "Board over");
                return;
            }

            if (solo)
            {
                // Only a person's clear counts as a record; the computer's is shown against it.
                bool person = view.IsLocalHuman(0);
                int strokes = o.Strokes;
                int best = GameSettings.BestSoloStrokes;
                bool record = person && (best == 0 || strokes < best);
                if (record) GameSettings.BestSoloStrokes = strokes;
                resultTitle.text = person ? "Board cleared!" : "The computer cleared the board";
                resultDetail.text = $"{strokes} strokes · {game.Score(0)} points" + (record ? "   New best!" : "");
                var rows = new List<(string, int)> { (person ? "This game" : "Computer", strokes) };
                if (record || best > 0) rows.Add((person ? "Best" : "Your best", record ? strokes : best));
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
                    resultTitle.text = "It's a draw!";
                }
                else if (o.MatchOver)
                {
                    resultTitle.text = you ? "You win!" : $"{winner} {(winner.Contains("&") ? "win" : "wins")}!";
                }
                else
                {
                    resultTitle.text = you ? "You win the board!" : $"{winner} {(winner.Contains("&") ? "win" : "wins")} the board";
                }

                resultDetail.text = points
                    ? game is FreestyleGame round && round.Boards > 1
                        ? o.MatchOver ? "Final points after the round" : $"Points after board {round.BoardNumber} of {round.Boards}"
                        : "Final points"
                    : $"+{o.BoardPoints} point{(o.BoardPoints == 1 ? "" : "s")}{(o.QueenBonus ? " (queen included)" : "")}";
                if (!o.MatchOver && game is CarromGame classic)
                {
                    resultDetail.text += $"  ·  {MatchText.Progress(classic)}";
                }

                var rows = new List<(string, int)>();
                for (int s = 0; s < game.SideCount; s++) rows.Add((view.SideName(s), game.Score(s)));
                if (points) rows = rows.OrderByDescending(r => r.Item2).ToList();
                FillRows(rows, points ? (winnerSide >= 0 ? 0 : -1) : winnerSide);
            }

            SetVisible(resultTrophy, o.MatchOver && localWin && (!solo || view.IsLocalHuman(0)));
            resultNext.text = o.MatchOver ? "Play again" : "Next board";
            Show(Screen.Result);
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

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                if (screen == Screen.Playing) Pause();
                else if (screen == Screen.Paused) Resume();
                else if (screen == Screen.Settings) CloseSettings();
            }

            if (kb != null && kb.tabKey.wasPressedThisFrame && screen == Screen.Playing)
            {
                NextSide();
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
            IMatch game = view?.Match;
            if (game == null)
            {
                status.text = "Connecting…";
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
                panel.Score.text = game.Score(side).ToString();

                bool classic = color != DiscKind.Striker;
                panel.Chip.EnableInClassList("white", classic && color == DiscKind.White);
                panel.Chip.EnableInClassList("black", classic && color == DiscKind.Black);
                for (int k = 0; k < 4; k++) panel.Chip.EnableInClassList($"p{k}", !classic && k == side);

                // Every computer level on the side ("Hard/Normal" for a mixed team).
                string levels = string.Join("/", Enumerable.Range(0, game.PlayerCount)
                    .Where(p => game.SideOf(p) == side && p < playerTags.Length && playerTags[p].Length > 0)
                    .Select(p => playerTags[p]).Distinct());
                string tag = levels.Length > 0 ? levels + " · " : "";
                if (game.Mode == GameMode.Solo)
                {
                    int best = GameSettings.BestSoloStrokes;
                    panel.Detail.text = $"Strokes {(game.LastOutcome?.Strokes ?? 0)}{(best > 0 ? $" · best {best}" : "")}";
                }
                else if (classic)
                {
                    int left = MatchUtil.CountOnBoard(sim, color);
                    int owed = game.Owed(side);
                    panel.Detail.text = owed > 0 ? $"{tag}{left} left · owes {owed}" : $"{tag}{left} left";
                    panel.Detail.EnableInClassList("warn", owed > 0);
                }
                else
                {
                    panel.Detail.text = tag.Length > 0 ? tag.Substring(0, tag.Length - 3) : view.IsLocalHuman(player) ? "" : "Online";
                }

                panel.Root.EnableInClassList("active", !game.BoardOver && game.SideOf(game.CurrentPlayer) == side && game.Mode != GameMode.Solo);
            }

            boardLabel.text = view.MatchLabel + PowderLeftText();
            queenLabel.text = game.Queen switch
            {
                QueenStatus.OnBoard => "Queen on board",
                QueenStatus.AwaitingCover => "Cover the queen!",
                _ => $"Queen: {ShortName(view.NameOf(game.QueenPlayer))}",
            };
            queenPill.EnableInClassList("alert", game.Queen == QueenStatus.AwaitingCover);

            int current = game.CurrentPlayer;
            bool local = view.IsLocalHuman(current);
            string currentName = view.NameOf(current);
            if (game.BoardOver)
            {
                status.text = "Board over";
            }
            else if (runner.IsShotRunning)
            {
                status.text = " ";
            }
            else if (game.Mode == GameMode.Solo && local)
            {
                status.text = "Pull back the striker";
            }
            else if (view.AiThinking)
            {
                status.text = $"{currentName} is thinking…";
            }
            else if (!local)
            {
                status.text = view.IsComputer(current) ? $"{currentName} is aiming…" : $"{currentName} is playing…";
            }
            else
            {
                status.text = currentName == "You" ? "Your turn: pull back the striker" : $"{currentName}: your turn";
            }

            message.text = view.LastMessage;

            bool sides = view == (IMatchView)turns && game.AnySeat && !game.BoardOver && local;
            SetVisible(sideButton, sides);
            sideButton.SetEnabled(sides && turns.CanChangeSide);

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
            ShowBanner($"{TimeWarningSeconds} seconds left");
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

        private static string ShortName(string n)
        {
            int paren = n.IndexOf(" (", System.StringComparison.Ordinal);
            return paren > 0 ? n.Substring(0, paren) : n;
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
