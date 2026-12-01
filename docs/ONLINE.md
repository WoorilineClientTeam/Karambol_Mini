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
- **Bots fill gaps.** Bot slots and players who disconnect are played by the host's AI.
- **Pacing.** The host waits for a shot's own length plus a margin before the next turn, so screens
  that animate the shot are not overtaken. Early shot requests are held, not dropped.
- **Turn timer** (default 30 s; 90 s for the break) runs on the host; a timeout passes the turn and is broadcast. A timed-out break is not a stroke, so the next player breaks. Local games leave the break untimed.

## Messages

Binary, little-endian, first byte = type (`NetCodec`). `ProtocolVersion` = 5.

| Type | Direction | Fields |
|---|---|---|
| `Hello` (1) | client → host | protocol version, name |
| `MatchStart` (2) | host → each peer | your peer id, mode, match length (quick, medium, full; points: quick = one board, else a round), first breaker (points), board friction and powder wear (the host's settings, as `TableDeceleration` and `PowderWearFactor`), players (name, peer id or -1 for bot, bot level) |
| `ShotRequest` (3) | client → host | turn, shot |
| `Shot` (4) | host → all | turn, player, shot |
| `StateUpdate` (5) | host → all | turn, kind (stroke / timed out / new board), hash, snapshot (discs, shots on the board for powder wear, match state) |
| `Aim` (6) | client → host → others | player, offset, angle, power, aiming (cosmetic, ~10/s) |
| `PlayerLeft` (7) | host → all | player (now a bot) |

The host refuses a `ShotRequest` from the wrong peer, with a stale turn number, from the wrong seat,
with power outside (0, 1], or from a striker spot that is not legal.

## Modes

| Players | Mode | Rules |
|---|---|---|
| 1 | Solo challenge | `FreestyleGame(1)`: clear the board in the fewest strokes, shooting from any side |
| 2 | Singles | `CarromGame`, ICF |
| 4 | Doubles | `CarromGame(…, 4)`, ICF; partners 0+2 vs 1+3 |
| 2–4 | Points (free for all) | `FreestyleGame(n, …)`: white 20, black 10, queen 50; the host draws the first breaker; one board, or a round of one board per player with the break moving on |

## Connecting a real transport

Implement `INetEndpoint` (`Id`, `Send`, `Broadcast`, `Received`, `PeerLeft`) over the chosen
transport (company socket server, Unity Relay, Photon, …) and give it to `MatchHost` (on the host) and
`MatchReplica` (on each client). Matchmaking and lobbies sit in front of this and end by calling
`MatchHost.StartMatch` with the players' peer ids. Until then, the menu's **Online (test)** option runs
the same host, replica and protocol over `LoopbackNetwork`, with simulated remote players.
