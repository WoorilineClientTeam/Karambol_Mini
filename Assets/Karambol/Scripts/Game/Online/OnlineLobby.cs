using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Karambol.Core;
using Karambol.Core.Net;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;

namespace Karambol.Game.Online
{
    /// <summary>
    /// Starts Relay's network for a session (Unity Multiplayer Services) as a <see cref="UtpNetwork"/>: the host
    /// listens on its Relay allocation, a client connects through the host's.
    /// </summary>
    public sealed class SessionNetwork : INetworkHandler
    {
        public UtpNetwork Network { get; private set; }

        /// <summary>The network is up (or failed: see <see cref="UtpNetwork.Error"/>).</summary>
        public event Action<UtpNetwork> Started;

        public Task StartAsync(NetworkConfiguration configuration) => StartAsync(configuration, CancellationToken.None);

        public Task StartAsync(NetworkConfiguration configuration, CancellationToken cancellationToken)
        {
            Stop();
            // RelayServerData is this player's Relay data (the host's allocation, or a client's join allocation).
            Network = configuration.Role == NetworkRole.Client
                ? UtpNetwork.StartClient(configuration.RelayServerData)
                : UtpNetwork.StartHost(configuration.RelayServerData);
            Started?.Invoke(Network);
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            Stop();
            return Task.CompletedTask;
        }

        public void Stop()
        {
            Network?.Dispose();
            Network = null;
        }
    }

    /// <summary>
    /// The way into an online match: signs in to Unity Gaming Services (anonymously), finds or makes a session
    /// (a quick match with the same mode, a private room with a code, or a friend's code), connects through
    /// Relay, and has the session's host start the match when the table is full, or when told to with the
    /// computer in the empty seats. Each player says hello (game version, name, account id) when connected; a
    /// player on another version is turned away.
    /// <para>
    /// If the host leaves, the session (Lobby) picks a new host and moves the Relay network to it (Multiplayer
    /// Services' host migration). Here that shows up as the host's connection dropping, then the network
    /// starting again: as host (<see cref="TookOver"/>: go on from this device's replica) or as a client of the
    /// new host (<see cref="JoinedHost"/>). If no new network comes in time, the table is given up.
    /// </para>
    /// </summary>
    public sealed class OnlineLobby
    {
        public enum Phase
        {
            Idle,
            Connecting,
            Waiting,
            Playing,
            Failed,
        }

        /// <summary>Each player's nickname in the session (other players' lists show it).</summary>
        private const string KeyName = "name";

        // Session properties: what the room plays, for quick join's filter and for players joining by code.
        private const string KeyQuick = "quick";
        private const string KeyMode = "mode";
        private const string KeyPlayers = "players";
        private const string KeyLength = "length";
        private const string KeyVersion = "version";

        /// <summary>Longest wait for the table to come back after the host's connection dropped.</summary>
        private const float MigrationTimeout = 30f;

        private readonly SessionNetwork handler = new SessionNetwork();
        private readonly NoMigrationData migrationData = new NoMigrationData();
        private readonly Dictionary<int, string> names = new Dictionary<int, string>();
        private readonly Dictionary<int, string> idOfPeer = new Dictionary<int, string>();
        private float migrationDeadline = -1;
        private ISession session;
        private string myName = "";
        private int attempt;

        public OnlineLobby()
        {
            handler.Started += OnNetworkStarted;
        }

        public Phase State { get; private set; }

        /// <summary>Localization key of the status line (or the error, when <see cref="State"/> is Failed).</summary>
        public string StatusKey { get; private set; } = "";

        public GameMode Mode { get; private set; }
        public int PlayerCount { get; private set; }
        public MatchLength Length { get; private set; }

        public bool InSession => session != null;
        public bool IsHost => Network != null && Network.IsHost;
        public bool IsPrivate => session != null && session.IsPrivate;
        public string Code => session?.Code ?? "";
        public UtpNetwork Network => handler.Network;

        /// <summary>This player's lasting id (their anonymous account), for <see cref="PlayerSlot.Id"/>.</summary>
        public string PlayerId { get; private set; } = "";

        /// <summary>The host's connection dropped and the table is waiting for a new host.</summary>
        public bool Migrating => migrationDeadline >= 0;

        /// <summary>Host: the player id of each connected player who said hello.</summary>
        public IReadOnlyDictionary<int, string> ConnectedIds => idOfPeer;

        /// <summary>Everyone in the session, in the order they joined (the host first), with this player marked.</summary>
        public IReadOnlyList<(string name, bool isYou, bool isHost)> Players =>
            session == null
                ? Array.Empty<(string, bool, bool)>()
                : session.Players.Select(p => (NameOf(p), p.Id == session.CurrentPlayer?.Id, p.Id == session.Host)).ToList();

        /// <summary>Players connected to this host and ready (host only), not counting the host.</summary>
        public int ReadyGuests => names.Count;

        public event Action Changed;

        /// <summary>Host: start the match on this network with this setup.</summary>
        public event Action<UtpNetwork, MatchSetup> HostStarting;

        /// <summary>Client: connected to a host; its match starts when the host's setup arrives.</summary>
        public event Action<UtpNetwork> JoinedHost;

        /// <summary>Mid-match, the host's connection dropped: the table is moving to a new host.</summary>
        public event Action HostGone;

        /// <summary>Mid-match, this device became the host: take the match over on this network.</summary>
        public event Action<UtpNetwork> TookOver;

        /// <summary>Mid-match, the table could not move to a new host: it is over.</summary>
        public event Action MigrationFailed;

        /// <summary>Finds a public table for this game, or opens one and waits for players.</summary>
        public void QuickMatch(GameMode mode, int players, MatchLength length) => Begin(mode, players, length, () => QuickAsync());

        /// <summary>Opens a private room: friends join with its code.</summary>
        public void CreateRoom(GameMode mode, int players, MatchLength length) => Begin(mode, players, length, () => CreateAsync());

        /// <summary>Joins a friend's room by its code.</summary>
        public void JoinRoom(string code) => Begin(GameMode.Singles, 2, MatchLength.Quick, () => JoinAsync(code));

        /// <summary>Host: start now; the computer plays the empty seats.</summary>
        public void StartNow()
        {
            if (State == Phase.Waiting && IsHost)
            {
                StartMatch();
            }
        }

        /// <summary>A player's match began (the host's setup arrived): the table is playing now.</summary>
        public void MatchBegan()
        {
            if (State == Phase.Waiting || State == Phase.Connecting)
            {
                State = Phase.Playing;
                StatusKey = "";
                Changed?.Invoke();
            }
        }

        /// <summary>Leaves the session (a host closes it) and drops the network.</summary>
        public void Leave()
        {
            attempt++;
            ISession s = session;
            session = null;
            names.Clear();
            idOfPeer.Clear();
            migrationDeadline = -1;
            handler.Stop();
            State = Phase.Idle;
            StatusKey = "";
            if (s != null)
            {
                // Leave, even as host: the session then picks a new host for the others.
                Unhook(s);
                _ = Quietly(s.LeaveAsync());
            }

            Changed?.Invoke();
        }

        /// <summary>Every frame: moves the network along and starts a full table.</summary>
        public void Tick()
        {
            Network?.Pump();
            if (State == Phase.Waiting && IsHost && !Migrating && names.Count >= PlayerCount - 1)
            {
                StartMatch();
            }

            if (Migrating && Time.realtimeSinceStartup > migrationDeadline)
            {
                bool playing = State == Phase.Playing;
                Fail("online.hostleft");
                if (playing) MigrationFailed?.Invoke();
            }
        }

        // ---- flows ----

        private void Begin(GameMode mode, int players, MatchLength length, Func<Task> flow)
        {
            Leave();
            myName = GameSettings.Nickname;
            migrationDeadline = -1;
            Mode = mode;
            PlayerCount = players;
            Length = length;
            State = Phase.Connecting;
            StatusKey = "online.connecting";
            Changed?.Invoke();
            int mine = attempt;
            _ = Run(mine, async () =>
            {
                await SignInAsync();
                if (mine != attempt) return;
                await flow();
                if (mine != attempt || session == null) return;
                Hook(session);
                State = Phase.Waiting;
                StatusKey = "online.waiting";
                Changed?.Invoke();
            });
        }

        private async Task QuickAsync()
        {
            var quick = new QuickJoinOptions
            {
                Filters = new List<FilterOption> { new FilterOption(FilterField.StringIndex1, QuickKey(), FilterOperation.Equal) },
                CreateSession = true,
                Timeout = TimeSpan.FromSeconds(5),
            };
            session = await MultiplayerService.Instance.MatchmakeSessionAsync(quick, Options(false));
        }

        private async Task CreateAsync()
        {
            session = await MultiplayerService.Instance.CreateSessionAsync(Options(true));
        }

        private async Task JoinAsync(string code)
        {
            code = (code ?? "").Trim().ToUpperInvariant();
            if (code.Length == 0)
            {
                Fail("online.error.code");
                return;
            }

            try
            {
                var join = new JoinSessionOptions { PlayerProperties = MyProperties() };
                session = await MultiplayerService.Instance.JoinSessionByCodeAsync(code, join.WithNetworkHandler(handler).WithHostMigration(migrationData, MigrationUpload, MigrationRead));
            }
            catch (SessionException e)
            {
                Debug.LogWarning($"[Online] join {code}: {e.Error} {e.Message}");
                Fail("online.error.code");
                return;
            }

            // The room says what it plays; another game version cannot play with this one.
            if (Property(KeyVersion) != NetCodec.ProtocolVersion.ToString())
            {
                Fail("online.error.version");
                return;
            }

            Mode = (GameMode)ParseInt(Property(KeyMode), (int)GameMode.Singles);
            PlayerCount = ParseInt(Property(KeyPlayers), 2);
            Length = (MatchLength)ParseInt(Property(KeyLength), 0);
        }

        private SessionOptions Options(bool isPrivate)
        {
            var options = new SessionOptions
            {
                MaxPlayers = PlayerCount,
                IsPrivate = isPrivate,
                PlayerProperties = MyProperties(),
                SessionProperties = new Dictionary<string, SessionProperty>
                {
                    [KeyQuick] = new SessionProperty(QuickKey(), VisibilityPropertyOptions.Public, PropertyIndex.String1),
                    [KeyMode] = new SessionProperty(((int)Mode).ToString()),
                    [KeyPlayers] = new SessionProperty(PlayerCount.ToString()),
                    [KeyLength] = new SessionProperty(((int)Length).ToString()),
                    [KeyVersion] = new SessionProperty(NetCodec.ProtocolVersion.ToString()),
                },
            };
            return options.WithRelayNetwork().WithNetworkHandler(handler).WithHostMigration(migrationData, MigrationUpload, MigrationRead);
        }

        // Every replica already holds the whole state, so nothing needs storing with the session for a new
        // host: the upload is a token, rarely sent.
        private static readonly TimeSpan MigrationUpload = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan MigrationRead = TimeSpan.FromSeconds(5);

        private Dictionary<string, PlayerProperty> MyProperties() => new Dictionary<string, PlayerProperty>
        {
            [KeyName] = new PlayerProperty(myName, VisibilityPropertyOptions.Member),
        };

        /// <summary>A session player's nickname, tidied like any received name.</summary>
        private static string NameOf(IReadOnlyPlayer player)
        {
            string name = player.Properties != null && player.Properties.TryGetValue(KeyName, out PlayerProperty p) ? PlayerNames.Clean(p.Value) : "";
            return name.Length > 0 ? name : "?";
        }

        /// <summary>Quick join only finds tables for the same game on the same version.</summary>
        private string QuickKey() => $"{(int)Mode}-{PlayerCount}-{(int)Length}-v{NetCodec.ProtocolVersion}";

        private async Task SignInAsync()
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                var options = new InitializationOptions();
#if UNITY_EDITOR
                // Each editor process (Multiplayer Play Mode's virtual players) signs in as its own player.
                options.SetProfile("editor" + System.Diagnostics.Process.GetCurrentProcess().Id);
#endif
                await UnityServices.InitializeAsync(options);
            }

            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }

            PlayerId = AuthenticationService.Instance.PlayerId ?? "";
        }

        private void StartMatch()
        {
            State = Phase.Playing;
            StatusKey = "online.starting";

            // The host first, then players in the order they connected; the computer takes any empty seat.
            var slots = new List<PlayerSlot> { PlayerSlot.Human(myName, UtpNetwork.LocalPeer, PlayerId) };
            foreach (KeyValuePair<int, string> guest in names.OrderBy(g => g.Key).Take(PlayerCount - 1))
            {
                slots.Add(PlayerSlot.Human(guest.Value, guest.Key, idOfPeer.TryGetValue(guest.Key, out string id) ? id : ""));
            }

            for (int bot = 1; slots.Count < PlayerCount; bot++)
            {
                slots.Add(PlayerSlot.Bot(Loc.T("name.computer.n", bot), AiDifficulty.Normal));
            }

            var setup = new MatchSetup
            {
                Mode = Mode,
                Length = Length,
                FirstPlayer = Mode == GameMode.FreeForAll ? UnityEngine.Random.Range(0, PlayerCount) : 0,
                Players = slots.ToArray(),
            };

            // Nobody else joins a table that has started.
            if (session != null && session.IsHost)
            {
                IHostSession host = session.AsHost();
                host.IsLocked = true;
                _ = Quietly(host.SavePropertiesAsync());
            }

            Changed?.Invoke();
            HostStarting?.Invoke(Network, setup);
        }

        // ---- network ----

        private void OnNetworkStarted(UtpNetwork network)
        {
            if (network.Error != null)
            {
                Debug.LogWarning($"[Online] network: {network.Error}");
                Fail("online.error.unavailable");
                return;
            }

            bool migrated = Migrating;
            migrationDeadline = -1;
            names.Clear();
            idOfPeer.Clear();

            if (network.IsHost)
            {
                bool resuming = migrated && State == Phase.Playing;
                network.Host.Received += OnHostReceived;
                network.Host.PeerLeft += peer =>
                {
                    idOfPeer.Remove(peer);
                    if (names.Remove(peer)) Changed?.Invoke();
                };
                network.PeerConnected += peer =>
                {
                    // Too late: the match has started without them (a table taken over welcomes its players back).
                    if (State == Phase.Playing && !resuming) network.Disconnect(peer);
                };

                if (resuming)
                {
                    TookOver?.Invoke(network);
                }
                else if (migrated)
                {
                    // The waiting room moved here: wait for the players again.
                    StatusKey = "online.waiting";
                    Changed?.Invoke();
                }
            }
            else
            {
                network.PeerConnected += _ => network.Local.Send(UtpNetwork.HostPeer, NetCodec.Encode(new HelloMessage
                {
                    ProtocolVersion = NetCodec.ProtocolVersion,
                    Name = myName,
                    PlayerId = PlayerId,
                }));
                network.HostLost += OnHostLost;
                if (migrated && State != Phase.Playing)
                {
                    StatusKey = "online.waiting";
                    Changed?.Invoke();
                }

                JoinedHost?.Invoke(network);
            }
        }

        /// <summary>
        /// The host's connection dropped. The session may move the table to a new host (when the old one left
        /// it): wait for the network to start again, for up to <see cref="MigrationTimeout"/>.
        /// </summary>
        private void OnHostLost()
        {
            if (State != Phase.Waiting && State != Phase.Connecting && State != Phase.Playing)
            {
                return;
            }

            migrationDeadline = Time.realtimeSinceStartup + MigrationTimeout;
            if (State == Phase.Playing)
            {
                HostGone?.Invoke();
            }
            else
            {
                StatusKey = "online.migrating";
                Changed?.Invoke();
            }
        }

        private void OnHostReceived(int from, byte[] data)
        {
            // Hello is taken in the waiting room, and mid-match on a table this device took over (players coming back).
            bool open = State == Phase.Waiting || State == Phase.Connecting || State == Phase.Playing;
            if (!open || data.Length == 0 || data[0] != (byte)NetMessageType.Hello)
            {
                return;
            }

            HelloMessage hello;
            try
            {
                hello = NetCodec.DecodeHello(data);
            }
            catch (Exception)
            {
                Network.Disconnect(from);
                return;
            }

            if (hello.ProtocolVersion != NetCodec.ProtocolVersion)
            {
                Network.Disconnect(from);
                return;
            }

            string name = PlayerNames.Clean(hello.Name);
            names[from] = name.Length == 0 ? Loc.T("name.player.n", names.Count + 2) : name;
            idOfPeer[from] = hello.PlayerId ?? "";
            Changed?.Invoke();
        }

        // ---- session ----

        private void Hook(ISession s)
        {
            s.Changed += OnSessionChanged;
            s.RemovedFromSession += OnRemoved;
            s.Deleted += OnRemoved;
        }

        private void Unhook(ISession s)
        {
            s.Changed -= OnSessionChanged;
            s.RemovedFromSession -= OnRemoved;
            s.Deleted -= OnRemoved;
        }

        private void OnSessionChanged() => Changed?.Invoke();

        private void OnRemoved()
        {
            // The host closed the room (or this player was removed) before the match started.
            if (State == Phase.Waiting || State == Phase.Connecting) Fail("online.hostleft");
        }

        private void Fail(string key)
        {
            ISession s = session;
            session = null;
            names.Clear();
            idOfPeer.Clear();
            migrationDeadline = -1;
            handler.Stop();
            if (s != null)
            {
                Unhook(s);
                _ = Quietly(s.LeaveAsync());
            }

            State = Phase.Failed;
            StatusKey = key;
            Changed?.Invoke();
        }

        private string Property(string key) => session != null && session.Properties.TryGetValue(key, out SessionProperty p) ? p.Value : null;

        private static int ParseInt(string s, int fallback) => int.TryParse(s, out int v) ? v : fallback;

        /// <summary>Host migration needs a data handler; every replica already has the state, so this carries none.</summary>
        private sealed class NoMigrationData : IMigrationDataHandler
        {
            public byte[] Generate() => new[] { (byte)NetCodec.ProtocolVersion };

            public void Apply(byte[] migrationData)
            {
            }
        }

        private async Task Run(int mine, Func<Task> work)
        {
            try
            {
                await work();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Online] {e}");
                if (mine == attempt) Fail("online.error.unavailable");
            }
        }

        private static async Task Quietly(Task task)
        {
            try
            {
                await task;
            }
            catch (Exception e)
            {
                Debug.Log($"[Online] {e.Message}");
            }
        }
    }
}
