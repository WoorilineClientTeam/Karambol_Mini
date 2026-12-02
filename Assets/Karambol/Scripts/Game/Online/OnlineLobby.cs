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
using Unity.Networking.Transport.Relay;
using Unity.Services.Relay.Models;
using Unity.Services.Relay;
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

        /// <summary>
        /// Connects to the host again with a new Relay join allocation (this player's own connection had
        /// dropped; the session still has its network and knows nothing of it).
        /// </summary>
        public void StartClient(RelayServerData relay)
        {
            Stop();
            Network = UtpNetwork.StartClient(relay);
            Started?.Invoke(Network);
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
    /// <para>
    /// A player whose own connection dropped (a bad network, the app sent to the background) joins the host's
    /// Relay allocation again and says hello; the host gives them their seat back (<see cref="PlayerReturning"/>). After the app was closed, <see cref="CheckReturn"/> finds a session this
    /// player is still in, and <see cref="ReturnToMatch"/> goes back to it.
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

        /// <summary>The session of the match under way (kept if the app is closed mid-match, to go back to it).</summary>
        private const string PrefMatchSession = "online.matchSession";

        /// <summary>Longest wait for the table to come back after the connection to the host dropped.</summary>
        private const float ReconnectWindow = 45f;

        /// <summary>Least time between attempts to connect to the session again.</summary>
        private const float ReconnectEvery = 8f;

        /// <summary>Time in the background after which the connection is taken as lost (the host's limit is 15 s).</summary>
        private const float PauseCountsAsDrop = 10f;

        private readonly NoMigrationData migrationData = new NoMigrationData();
        private readonly List<SessionNetwork> retired = new List<SessionNetwork>();
        private readonly Dictionary<int, string> names = new Dictionary<int, string>();
        private readonly Dictionary<int, string> idOfPeer = new Dictionary<int, string>();
        private readonly HashSet<string> left = new HashSet<string>();
        private SessionNetwork handler;
        private bool returning;
        private float reconnectDeadline = -1;
        private float pausedAt = -1;
        private string lostHostId;
        private ISession session;
        private string myName = "";
        private int attempt;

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
        public UtpNetwork Network => handler?.Network;

        /// <summary>This player's lasting id (their anonymous account), for <see cref="PlayerSlot.Id"/>.</summary>
        public string PlayerId { get; private set; } = "";

        /// <summary>The connection to the host dropped: connecting again, or waiting for a new host.</summary>
        public bool Reconnecting => reconnectDeadline >= 0;

        /// <summary>A session this player is still in (the app was closed mid-match), or null.</summary>
        public string ReturnSessionId { get; private set; }

        /// <summary>The app was closed during an online match (worth asking the service whether it goes on).</summary>
        public static bool MatchWasCut => PlayerPrefs.GetString(PrefMatchSession, "").Length > 0;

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

        /// <summary>Mid-match, the connection to the host dropped: connecting again (or to a new host).</summary>
        public event Action HostGone;

        /// <summary>Host, mid-match: a player said hello again on this peer (their player id): give their seat back.</summary>
        public event Action<int, string> PlayerReturning;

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

        /// <summary>Goes back to <see cref="ReturnSessionId"/>, the session this player is still in.</summary>
        public void ReturnToMatch()
        {
            string id = ReturnSessionId;
            if (!string.IsNullOrEmpty(id)) Begin(GameMode.Singles, 2, MatchLength.Quick, () => ReturnAsync(id));
        }

        /// <summary>Looks for a session this player is still in (after the app was closed mid-match).</summary>
        public void CheckReturn()
        {
            if (State != Phase.Idle && State != Phase.Failed)
            {
                return;
            }

            int mine = attempt;
            _ = Quietly(async () =>
            {
                await SignInAsync();
                List<string> ids = await MultiplayerService.Instance.GetJoinedSessionIdsAsync();
                if (mine != attempt) return;
                ReturnSessionId = ids?.FirstOrDefault(id => !left.Contains(id));
                if (ReturnSessionId == null) RememberMatch(null);
                Changed?.Invoke();
            });
        }

        /// <summary>
        /// The app went to the background or came back. Back after longer than the host waits, the connection is
        /// taken as lost (the host has given the seat to the computer) and the table is joined again at once.
        /// </summary>
        public void AppPaused(bool paused)
        {
            if (paused)
            {
                pausedAt = Time.realtimeSinceStartup;
                return;
            }

            float away = pausedAt >= 0 ? Time.realtimeSinceStartup - pausedAt : 0;
            pausedAt = -1;
            if (away > PauseCountsAsDrop && Network != null && !Network.IsHost && !Reconnecting)
            {
                handler.Stop();
                OnHostLost();
            }
        }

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
            returning = false;
            RememberMatch(session?.Id);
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
            returning = false;
            ISession s = session;
            session = null;
            if (s != null) left.Add(s.Id);
            RememberMatch(null);
            names.Clear();
            idOfPeer.Clear();
            reconnectDeadline = -1;
            StopHandlers();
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
            if (State == Phase.Waiting && IsHost && !Reconnecting && names.Count >= PlayerCount - 1)
            {
                StartMatch();
            }

            if (Reconnecting && Time.realtimeSinceStartup > reconnectDeadline)
            {
                bool playing = State == Phase.Playing;
                Fail("online.lost");
                if (playing) MigrationFailed?.Invoke();
            }
        }

        // ---- flows ----

        private void Begin(GameMode mode, int players, MatchLength length, Func<Task> flow)
        {
            Leave();
            myName = GameSettings.Nickname;
            ReturnSessionId = null;
            NewHandler();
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
                if (State != Phase.Connecting) return;   // a match already under way (going back to one)
                State = Phase.Waiting;
                StatusKey = "online.waiting";
                Changed?.Invoke();
            });
        }

        private async Task ReturnAsync(string sessionId)
        {
            returning = true;
            try
            {
                session = await MultiplayerService.Instance.ReconnectToSessionAsync(sessionId, new ReconnectSessionOptions().WithNetworkHandler(handler));
            }
            catch (SessionException e)
            {
                Debug.LogWarning($"[Online] return to {sessionId}: {e.Error} {e.Message}");
                Fail("online.lost");
                return;
            }

            Mode = (GameMode)ParseInt(Property(KeyMode), (int)GameMode.Singles);
            PlayerCount = ParseInt(Property(KeyPlayers), 2);
            Length = (MatchLength)ParseInt(Property(KeyLength), 0);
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

        /// <summary>A handler for the next session (or reconnection); networks the old ones start are dropped.</summary>
        private SessionNetwork NewHandler()
        {
            if (handler != null)
            {
                handler.Stop();
                retired.Add(handler);
            }

            var h = new SessionNetwork();
            h.Started += network => OnNetworkStarted(h, network);
            handler = h;
            return h;
        }

        private void StopHandlers()
        {
            handler?.Stop();
            foreach (SessionNetwork old in retired) old.Stop();
            retired.Clear();
        }

        private void OnNetworkStarted(SessionNetwork source, UtpNetwork network)
        {
            if (source != handler)
            {
                // An old session object moved its network: this player has a newer one.
                source.Stop();
                return;
            }

            if (network.Error != null)
            {
                Debug.LogWarning($"[Online] network: {network.Error}");
                if (Reconnecting)
                {
                    source.Stop();   // the reconnect loop tries again
                    return;
                }

                Fail("online.error.unavailable");
                return;
            }

            bool again = Reconnecting;
            names.Clear();
            idOfPeer.Clear();

            if (network.IsHost)
            {
                reconnectDeadline = -1;
                bool resuming = again && State == Phase.Playing;
                network.Host.Received += OnHostReceived;
                network.Host.PeerLeft += peer =>
                {
                    idOfPeer.Remove(peer);
                    if (names.Remove(peer)) Changed?.Invoke();
                };

                if (resuming)
                {
                    TookOver?.Invoke(network);
                }
                else if (again)
                {
                    // The waiting room moved here: wait for the players again.
                    StatusKey = "online.waiting";
                    Changed?.Invoke();
                }
            }
            else
            {
                network.PeerConnected += _ =>
                {
                    // Back at a table only once really connected to its host.
                    reconnectDeadline = -1;
                    network.Local.Send(UtpNetwork.HostPeer, NetCodec.Encode(new HelloMessage
                    {
                        ProtocolVersion = NetCodec.ProtocolVersion,
                        Name = myName,
                        PlayerId = PlayerId,
                    }));
                    if (State != Phase.Playing && again)
                    {
                        StatusKey = "online.waiting";
                        Changed?.Invoke();
                    }
                };
                network.HostLost += OnHostLost;
                JoinedHost?.Invoke(network);
            }
        }

        /// <summary>
        /// The connection to the host dropped: the host left (the session then moves the table to a new host)
        /// or this player's own connection did (then connect to the session again). Either way, try for up to
        /// <see cref="ReconnectWindow"/>.
        /// </summary>
        private void OnHostLost()
        {
            if (Reconnecting || (State != Phase.Waiting && State != Phase.Connecting && State != Phase.Playing))
            {
                return;
            }

            if (returning && State != Phase.Playing)
            {
                // Going back to a match, the host turned this player away: no seat waits for them any more.
                Fail("online.lost");
                return;
            }

            reconnectDeadline = Time.realtimeSinceStartup + ReconnectWindow;
            lostHostId = session?.Host;
            if (State == Phase.Playing)
            {
                HostGone?.Invoke();
            }
            else
            {
                StatusKey = "online.reconnecting";
                Changed?.Invoke();
            }

            int mine = attempt;
            _ = Quietly(() => ReconnectLoopAsync(mine));
        }

        /// <summary>
        /// Until a network is back (or the window closes): if the session still has the same host, this
        /// player's connection was the one that dropped, so connect to the session again; if it has a new host,
        /// the session moves the table itself, and connecting again also reaches the new host if it is slow.
        /// </summary>
        private async Task ReconnectLoopAsync(int mine)
        {
            float started = Time.realtimeSinceStartup;
            float nextTry = started + 2f;   // a host that left is being replaced already: give it a moment
            while (mine == attempt && Reconnecting)
            {
                await Task.Delay(1000);
                if (mine != attempt || !Reconnecting || session == null || Time.realtimeSinceStartup < nextTry)
                {
                    continue;
                }

                nextTry = Time.realtimeSinceStartup + ReconnectEvery;
                try
                {
                    await session.RefreshAsync();
                }
                catch (Exception e)
                {
                    Debug.Log($"[Online] still offline: {e.Message}");
                    continue;
                }

                if (mine != attempt || !Reconnecting || session == null) return;
                if (session.Host == PlayerId)
                {
                    continue;   // this device is the new host: the session starts its network
                }

                bool sameHost = session.Host == lostHostId;
                if ((sameHost || Time.realtimeSinceStartup - started > 10f) && await ConnectAgainAsync(mine))
                {
                    nextTry = Time.realtimeSinceStartup + 15f;   // give the new connection time to come up
                }
            }
        }

        /// <summary>
        /// Joins the host's Relay allocation again, in the same session (the service allows one session object
        /// per lobby, and this one still has the network the host made). The session is told the new allocation,
        /// so it knows this player is connected.
        /// </summary>
        private async Task<bool> ConnectAgainAsync(int mine)
        {
            ISession s = session;
            try
            {
                await s.ReconnectAsync();   // the session's own events, if they dropped too
                string joinCode = HostJoinCode(s);
                if (joinCode == null)
                {
                    return false;   // the host has not published its network yet
                }

                JoinAllocation join = await RelayService.Instance.JoinAllocationAsync(joinCode);
                if (mine != attempt || session != s || !Reconnecting)
                {
                    return false;
                }

                s.CurrentPlayer?.SetAllocationId(join.AllocationId.ToString());
                _ = Quietly(s.SaveCurrentPlayerDataAsync());
                handler.StartClient(join.ToRelayServerData(RelayProtocol.Default));
                return true;
            }
            catch (Exception e)
            {
                Debug.Log($"[Online] reconnect: {e.Message}");
                return false;
            }
        }

        /// <summary>The session's network as the Sessions SDK publishes it (a session property).</summary>
        [Serializable]
        private sealed class SessionNetworkInfo
        {
            public string RelayJoinCode;
            public string HostId;
        }

        /// <summary>The Relay join code of the current host's network, or null.</summary>
        private static string HostJoinCode(ISession s)
        {
            if (s.Properties == null || !s.Properties.TryGetValue("_session_network", out SessionProperty p) || string.IsNullOrEmpty(p.Value))
            {
                return null;
            }

            SessionNetworkInfo info = JsonUtility.FromJson<SessionNetworkInfo>(p.Value);
            bool current = info != null && !string.IsNullOrEmpty(info.RelayJoinCode) && (string.IsNullOrEmpty(info.HostId) || info.HostId == s.Host);
            return current ? info.RelayJoinCode : null;
        }

        private void OnHostReceived(int from, byte[] data)
        {
            // Hello is taken in the waiting room, and mid-match from players coming back (their seat, or a table taken over).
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
            if (State == Phase.Playing)
            {
                PlayerReturning?.Invoke(from, hello.PlayerId ?? "");
            }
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
            returning = false;
            ISession s = session;
            session = null;
            if (s != null) left.Add(s.Id);
            RememberMatch(null);
            names.Clear();
            idOfPeer.Clear();
            reconnectDeadline = -1;
            StopHandlers();
            if (s != null)
            {
                Unhook(s);
                _ = Quietly(s.LeaveAsync());
            }

            State = Phase.Failed;
            StatusKey = key;
            Changed?.Invoke();
        }

        private static void RememberMatch(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId))
            {
                if (!MatchWasCut) return;
                PlayerPrefs.DeleteKey(PrefMatchSession);
            }
            else
            {
                PlayerPrefs.SetString(PrefMatchSession, sessionId);
            }

            PlayerPrefs.Save();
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

        private static Task Quietly(Func<Task> work) => Quietly(Safe(work));

        private static Task Safe(Func<Task> work)
        {
            try
            {
                return work();
            }
            catch (Exception e)
            {
                return Task.FromException(e);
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
