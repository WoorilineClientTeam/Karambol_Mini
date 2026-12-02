# Karambol online play

How networked matches work, for whoever connects a real server or relay. The code is in
`Assets/Karambol/Scripts/Core/Net` (no Unity dependencies) and
`Assets/Karambol/Scripts/Game/OnlineMatchController.cs`.

## Model

- **Turn-based, host-authoritative.** One peer is the *host* (a player's device, a dedicated server or
  a relay-hosted process). It owns the real board and rules (`MatchHost`).
- **Only shots travel.** A shot is four numbers (`seat, offset, angle, power`). The simulation is
  deterministic, so every peer plays the shot from the same state and gets the same result.
- **State checks every stroke.** After each stroke the host sends a snapshot of the board and match
  state with a 64-bit FNV-1a hash. A replica compares its own hash and adopts the snapshot if they
  differ (e.g. different floating-point hardware). On the same platform no correction is ever needed
  (covered by tests).
- **Every breaker sees the same pack.** Each board is laid out turned (by exact quarter turns) towards the player who breaks it (`StandardLayout.ForBreaker`).
- **Bots fill gaps.** Bot slots and players who disconnect are played by the host's AI, until they come
  back (see "Reconnecting" below).
- **The host can leave.** Another player's device takes the match over from its own replica (every
  replica holds the whole state); see "Host migration" below.
- **Pacing.** The host waits for a shot's own length plus a margin before the next turn, so screens
  that animate the shot are not overtaken; for a highlight shot (`ShotHighlight`: the queen, the winning
  coin, a bank or a combination, ...) it also waits for the slow motion screens play round the drop
  (`ExtraSeconds`, under a second). A screen still playing the last shot when the next one arrives
  finishes it at once. Early shot requests are held, not dropped.
- **Turn timer** (default 30 s; 90 s for the break) runs on the host; a timeout passes the turn and is broadcast. A timed-out break is not a stroke, so the next player breaks. Local games leave the break untimed.

## Messages

Binary, little-endian, first byte = type (`NetCodec`). `ProtocolVersion` = 7.

| Type | Direction | Fields |
|---|---|---|
| `Hello` (1) | client → host | protocol version, name, player id |
| `MatchStart` (2) | host → each peer | your peer id, resumed (a new host took over, or this player came back), mode, match length (quick, medium, full; points: quick = one board, else a round), first breaker (points), board friction and powder wear (the host's settings, as `TableDeceleration` and `PowderWearFactor`), players (name, peer id or -1 for bot, bot level, player id) |
| `ShotRequest` (3) | client → host | turn, shot |
| `Shot` (4) | host → all | turn, player, shot |
| `StateUpdate` (5) | host → all | turn, kind (stroke / timed out / new board / resumed), hash, snapshot (discs, shots on the board for powder wear, match state) |
| `Aim` (6) | client → host → others | player, offset, angle, power, aiming (cosmetic, ~10/s) |
| `PlayerLeft` (7) | host → all | player (now a bot) |
| `PlayerBack` (8) | host → all | player, their new peer id (the bot gives the seat back) |

The host refuses a `ShotRequest` from the wrong peer, with a stale turn number, from the wrong seat,
with power outside (0, 1], or from a striker spot that is not legal.

## Modes

| Players | Mode | Rules |
|---|---|---|
| 1 | Solo challenge | `FreestyleGame(1)`: clear the board in the fewest strokes, shooting from any side |
| 2 | Singles | `CarromGame`, ICF |
| 4 | Doubles | `CarromGame(…, 4)`, ICF; partners 0+2 vs 1+3 |
| 2–4 | Points (free for all) | `FreestyleGame(n, …)`: white 20, black 10, queen 50; the host draws the first breaker; one board, or a round of one board per player with the break moving on |

## Unity Relay and Multiplayer Services

Online play runs over **Unity Relay**, found through **Multiplayer Services** sessions (packages
`com.unity.services.multiplayer`, `com.unity.transport`). The session's host is a player's device: it runs
`MatchHost` next to its own replica; the other players connect to it through Relay. No game server.

| Piece | File | Job |
|---|---|---|
| `UtpNetwork` | `Scripts/Game/Online/UtpNetwork.cs` | `INetEndpoint`s over Unity Transport (reliable, ordered, fragmented). On the host, the host (peer 0) and its own player (peer 1) talk in memory; each player who connects gets the next id (2, 3, …). A client's one endpoint talks to the host. |
| `SessionNetwork` | `Scripts/Game/Online/OnlineLobby.cs` | The sessions' network handler: starts a `UtpNetwork` from the Relay allocation (host) or join data (client). |
| `OnlineLobby` | same file | Signs in anonymously, then a **quick match** (joins a public session for the same mode, players, length and protocol version, or opens one), **a private room** (with a code) or **join by code**. Each player sends `Hello` (protocol version, name, player id) on connecting; another version is turned away. The host starts when the table is full, or on **Start now** with the computer in the empty seats, and locks the session. |
| `OnlineMatchController` | `Scripts/Game/OnlineMatchController.cs` | Plays the match on the lobby's network (`StartHosted` / `JoinHosted`), or on `LoopbackNetwork` for the test. |

Players are named by their **nickname** (Settings, or the online screen): up to 12 characters, tidied by
`PlayerNames.Clean` (no control characters or emoji), "Player" and four digits until one is chosen. It
travels as a session player property (for the waiting room's list) and in `Hello` (for the match), and the
host cleans what it receives. A player who leaves is played by the host's AI.

### Host migration

Sessions are made with Multiplayer Services' host migration (`WithHostMigration`, no data uploaded: every
replica already holds the state). When the host leaves (it leaves the session; it no longer deletes it), the
Lobby picks a new host and the Relay network moves: the new host's network handler starts as host, the
others' as clients of it.

- Players see the host's connection drop (`UtpNetwork.HostLost`, at once when the host quits, after 15 s of
  silence when its device vanished) and hold the board ("Connection lost. Reconnecting…"). With no new
  network within 45 s the table is given up.
- The new host takes its replica's last state (`MatchReplica.TakeOver`, a shot still playing out is run to
  rest first), waits up to 12 s for the others to say hello again, finds their seats by player id
  (`PlayerSlot.Id`, their anonymous account id), and calls `MatchHost.ResumeMatch`: everyone gets the setup
  marked resumed, then the state (`Resumed`). The old host's seat, and anyone not back, is played by the AI.
- In the waiting room the new host simply waits for players again.
- `HostTakeoverTests` covers the takeover on the loopback network; it was also tried live with three
  Multiplayer Play Mode players (the host left mid-match, the other two finished it in step).

### Reconnecting

A player whose own connection dropped (a bad network; the app in the background for more than 10 s, which
the game counts as a drop since the host gives up on a silent player after 15 s) gets their seat back:

- The host's AI plays the seat meanwhile (`PlayerLeft`). The player holds the board ("Connection lost.
  Reconnecting…") and, every 8 s for up to 45 s, refreshes the session. If it has the same host, the player
  joins the host's Relay allocation again on the same session (`RelayService.JoinAllocationAsync` with the
  join code the Sessions SDK keeps in the `_session_network` property, then `IPlayer.SetAllocationId` so
  the session knows the new connection). A second session object for the same lobby is not possible (the
  service refuses its event subscription), so `ReconnectToSessionAsync` is not used here. If the session
  has a new host, the SDK moves the network as in host migration.
- Connected again, the player says `Hello`; mid-match the lobby passes it on (`PlayerReturning`) and the
  host calls `MatchHost.Rejoin(peer, playerId)`: the seat with that player id is theirs again (also when
  the host has not yet noticed the old connection drop). They get the setup marked resumed and the state;
  everyone gets `PlayerBack` ("{name} is back."). If it was their turn and the bot had not shot, the turn is
  theirs with a fresh clock. A connection that already plays a seat cannot take another; a player with no
  seat is turned away.
- **The app was closed mid-match** (killed in the background): the game remembers the session while a match
  is on (`online.matchSession` in PlayerPrefs, cleared on leaving). On the next start it asks the service
  for the sessions this player is still in (`GetJoinedSessionIdsAsync`) and, if that match goes on, the menu
  and the online screen offer **Back to your match** (`ReconnectToSessionAsync`, then the same hello).
- Not covered: the host's own device going silent for long (its Relay allocation may lapse while the
  session still has it as host). Players then wait out the 45 s and leave; when the Lobby drops a host
  that vanished, host migration takes over instead.
- `RejoinTests` covers the host side on the loopback network. Tried live with two Multiplayer Play Mode
  players: a 20 s background drop (back in about 2 s, in step) and a killed app coming back through the
  menu button.

### Setting up (once per Unity project)

1. Unity: **Edit → Project Settings → Services**: sign in, pick the organization and link (or create) the
   Unity Cloud project.
2. [Unity Cloud dashboard](https://cloud.unity.com): in that project, turn on **Relay** and **Lobby**
   (Multiplayer), and check **Authentication** allows anonymous sign-in.
3. Without this, the online screen says online play is not available (the services cannot start).

### Testing

- `Tests/EditMode/Online/UtpNetworkTests.cs` plays whole matches over Unity Transport on 127.0.0.1 (no
  Relay, no account): a host device and clients, a player leaving, the host vanishing.
- Two players on one PC: **Window → Multiplayer → Multiplayer Play Mode**, turn on Player 2, play; each
  editor process signs in as its own player. One creates a room, the other joins with its code (or both
  pick Quick match).
- With **Developer info** on, the online screen also offers **Test against computers**: the same host,
  replica and protocol over `LoopbackNetwork`, with simulated remote players, and no internet.
- Another transport later (company server, Photon, …) only needs its own `INetEndpoint`s.
