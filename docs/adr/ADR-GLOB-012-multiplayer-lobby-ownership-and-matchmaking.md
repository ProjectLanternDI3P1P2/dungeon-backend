# ADR-GLOB-012 — Multiplayer Lobby, Ownership and Matchmaking

**Status:** Proposed

## Context

ADR-GLOB-011 gives Player the `GameSession` and states that a session is a solo
or multiplayer party of at most four heroes, with a roster locked once the
`DungeonRun` starts. Today Player only implements `CreateSoloLobby`: no player
can join another player's lobby, leave it, or be matched with strangers. ADR-GLOB-011
also reserves starting and abandoning a session to "the creator", which does not
say what happens when the creator leaves.

## Decision

**Capacity.** A `GameSession` in `Lobby` holds one to four members. Player
enforces the limit under a row lock on the session and with a database
constraint. Two players taking the last seat at the same time: one succeeds, the
other receives `COMMAND_CONFLICT`.

**Commands.** Player exposes these SignalR commands on `PlayerHub`, each with a
`CommandId` and the idempotency rules of ADR-GLOB-005 and ADR-0025:
`CreateLobby` (returns an invitation code), `JoinLobby` (by code or session id),
`LeaveLobby`, `SetReady`, `KickMember`, `TransferOwnership`, `StartMatchmaking`
and `CancelMatchmaking`. `CreateSoloLobby` becomes a `CreateLobby` of one member.
Existing rules stay: one hero in at most one open session, a hero belongs to the
calling player, and the dungeon levels of the roster are within two levels.

**Owner.** The session has an **owner**, distinct from the immutable
`CreatorPlayerId`. The owner alone starts the session, kicks a member and
abandons the run. This replaces "the creator" in ADR-GLOB-011.

- The owner can give ownership to another member at any time, without leaving.
- When the owner leaves or is lost for good, ownership passes automatically to
  the member present the longest. When the last member leaves, the lobby is
  closed.
- Every member snapshot carries `isOwner`; the client shows a crown icon on the
  owner.

**Invitation and matchmaking coexist.** A player may play with friends through
an invitation code, or search for other players:

- A searching player enters Player's matchmaking queue (`MatchmakingQueueEntry`)
  with a hero.
- Player groups players of **similar rank**. The accepted rank gap starts narrow
  and widens as the wait grows. The existing dungeon-level rule (gap of at most
  two) still applies.
- A formed group becomes a `GameSession` in `Lobby`; the player who waited the
  longest is its owner. Members can still change hero and leave before the start.
- Rank belongs to Leaderboard. Player reads a rank band for each hero through a
  synchronous gRPC call at queue entry, caches it for the search, and falls back
  to the hero's dungeon level when Leaderboard is unavailable.

**Events.** Player publishes `ParticipantJoined` for **every** member who enters
and `ParticipantLeft` for every member who leaves, through the outbox. The
roster lock at start is unchanged.

## Consequences

- Player owns every party rule; Dungeon still receives only the locked roster.
- The queue adds a Player to Leaderboard dependency, degraded gracefully.
- Leaderboard receives joins and leaves for all members, not only the creator,
  so lobby counters change meaning and need a counters version bump.
- A lobby can no longer be assumed to have one actor: every command checks that
  the caller is a member, and the owner for owner-only commands.

## Alternatives Considered

- Creator-only ownership: rejected, a lobby would be stuck or destroyed when the
  creator leaves.
- Invitation only, matchmaking later: rejected by the product, both ship together.
- A separate matchmaking service: rejected, the product is constrained to five
  business microservices (ADR-GLOB-011).

## Open points

- Group size the matchmaker waits for before forming a lobby (four, or fewer
  after a delay).
- Whether matchmaking also fills a not-full lobby that the owner marks public.
- Exact rank-gap widening curve and the rank source contract with Leaderboard.
