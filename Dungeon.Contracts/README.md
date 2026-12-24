# Dungeon.Contracts

Versioned Protocol Buffers contract and generated C# gRPC client/server types for
the Dungeon service.

## Installation

Configure the organisation's GitHub Packages NuGet source, then pin a released
version of the package. Version 10.0.0 exposes the requester and creator
properties on `CreateDungeonRunRequest` and the initial run snapshot on
`CreateDungeonRunResponse`.
Version 11.0.0 adds `AbandonDungeonRun` for the owning Player service.

```xml
<PackageReference Include="Dungeon.Contracts" Version="[11.0.0]" />
```

For a C# gRPC consumer, also reference `Grpc.Net.Client` (or
`Grpc.Net.ClientFactory`) and create a channel for the Dungeon service's internal
endpoint.

The original `.proto` sources are included in this package under `proto/`.

## Services

| Service | Proto | Client |
| --- | --- | --- |
| `DungeonRunService` | `dungeon_run_v1.proto` | `Dungeon.Contracts.V1.DungeonRunService.DungeonRunServiceClient` |
| `DungeonPlayerService` | `dungeon_player_v1.proto` | `Dungeon.Contracts.V1.DungeonPlayerService.DungeonPlayerServiceClient` |

### `DungeonRunService/CreateDungeonRun`

Player calls it when the creator of a game session starts it. Dungeon generates
the dungeon and starts the run; the response carries the `run_id` (the
`DungeonId`), the `seed` and the `dungeon_level` to keep on the game session,
and the initial `snapshot` of the run.

- `command_id`: the idempotency key of the Player command (UUID). It becomes the
  id of the run when the call creates one.
- `game_session_id`: the Player game session (UUID).
- `participants`: the party, 1 hero (solo) to 4 heroes (multiplayer), each once,
  each with the `player_id` (UUID, the player's `X-User-Id`) who plays it. It is
  locked for the whole run: no hero joins or leaves an active run, a hero takes
  part in one active run at a time, and only these players may join the run on
  the Dungeon hub. The `player_id` also attributes the run in Leaderboard.
- `dungeon_level`: the maximum personal dungeon level in the party, at least 1.
  Older clients can omit this field. In that case the server uses 1.
  A retried call returns the original level even if a different level was sent.
- `seed`: empty for a new dungeon, or a seed of a previous run to replay it.
- `requested_by_player_id` (field 6, required string) is the authenticated
  player's UUID.
- `creator_player_id` (field 7, required string) is the session creator's UUID
  from Player's stored session. Dungeon rejects the start if the IDs differ.

The optional starting context is sent as a complete group. Use `origin=manual`
for a manual lobby or `origin=matchmaking` with a `matchmaking_group_id`.
Provide `class_code` (warrior, shaman or mage), `dungeon_level_at_start` and
`hero_level_at_start` for every participant. Both levels must be positive.
Older clients may omit the entire context.

The response `snapshot` holds the `run_id`, the `game_session_id`, the `status`
(`active`), the `current_floor`, the `turn` (0), the locked `hero_ids`, the
`started_at` instant (ISO 8601, UTC) and the `current_room_id` when the party
stands in a room.

The call is idempotent per game session: a retry, with the same `command_id` or
another one, returns the run already started for the session, with its original
party. It is therefore safe to retry after a deadline.

Send `x-correlation-id`, and `x-causation-id` when the call reacts to a message:
both are echoed in the response trailers and carried by every Dungeon log.

| Status | When |
| --- | --- |
| `INVALID_ARGUMENT` | A malformed or missing id (`player_id` included), no participant or more than 4, a hero listed twice, an invalid seed, a non-positive explicit level or a map with fewer or more than four floors. |
| `PERMISSION_DENIED` | `requested_by_player_id` is not `creator_player_id`: only the creator starts the run. |
| `FAILED_PRECONDITION` | A hero of the party is already in an active run; the detail lists them. |
| `ALREADY_EXISTS` | `command_id` already started the run of another game session. |
| `UNAVAILABLE`, `DEADLINE_EXCEEDED` | Transient: retry with the same `command_id`. |

Use the generated request properties from the [run contract](Protos/dungeon_run_v1.proto).
Player supplies the authenticated requester and reads the creator from the
stored game session on every call, including retries. Deploy this client before
deploying a server that requires both IDs. Older Dungeon servers ignore the
additional fields. Omitting either ID on the new server returns `INVALID_ARGUMENT`
before Dungeon stores a run or queues its start event.

```csharp
var client = new DungeonRunService.DungeonRunServiceClient(channel);
CreateDungeonRunResponse run = await client.CreateDungeonRunAsync(
    new CreateDungeonRunRequest
    {
        CommandId = commandId.ToString(),
        GameSessionId = sessionId.ToString(),
        DungeonLevel = partyLevel,
        Participants =
        {
            new DungeonRunParticipant { HeroId = heroId.ToString(), PlayerId = playerId.ToString() },
        },
        RequestedByPlayerId = playerId.ToString(),
        CreatorPlayerId = session.CreatorPlayerId.ToString(),
    },
    deadline: DateTime.UtcNow.AddSeconds(2),
    cancellationToken: cancellationToken
);
```

### `DungeonRunService/LeaveDungeonRun`

The internal response includes `left` and, when available, the original
`effective_at` timestamp. Player uses this instant even when a successful
reply was lost and the call retried. A refusal or `left=false` leaves the
member in Player's session until the authoritative outcome arrives.

## DungeonCombatService (`dungeon_combat_v1.proto`)

Called by Combat, on the internal gRPC endpoint only, once a fight Dungeon opened
on a contact is over.

| RPC | Purpose |
| --- | --- |
| `ReportCombatResult` | Applies the outcome (`WON`, `LOST`, `FLED`), the heroes' final HP/mana and the defeated mobs (`defeated_element_ids`) to the run. Idempotent on `command_id` / `combat_id`. Returns the run status (`active`, `won`, `lost`). |

Send all participating heroes once, including those knocked out. A winning
report must include at least one survivor. Set `ended_at` to
the instant the fight ended and retain it across retries. If omitted by an older
client, Dungeon uses its first acceptance time.

## Combat results for Reward, Combat and Leaderboard

The durable topic exchange `dungeon.progression` carries a serialized
`Progression.Combat.V1.CombatResolved` under `dungeon.combat-resolved.v1`.
See [combat_resolved_v1.proto](Protos/combat_resolved_v1.proto). The body and
AMQP properties have the same stable `message_id`. Deduplicate by `combat_id`
for business purposes. Every event includes the run and game session IDs, the
frozen dungeon level, the one-based encounter floor, the combat end instant
and hero/owner pairs. Only `won = true` triggers XP. Losses and retreats set
`won = false` explicitly. A knocked-out participant remains in this combat list.


Each consumer binds its own queue. The original delivery ID is also the
Dungeon acceptance ID. `encounter_id` and one-based `resolution_seq` are
scoped to the run. `state_known=true` marks a reported participant's state.
A legacy message lacking that flag cannot certify survival. A report with
`ended_at` yields `time_origin=combat` and sends that timestamp in both
`combat_ended_at` and `occurred_at`. The fallback is `time_origin=acceptance`
with `combat_ended_at` omitted.

New Combat callers send the immutable `started_at` and the optional
`is_simulated` provenance on every report. Dungeon forwards these as
`combat_started_at` and `is_simulated`, plus `hp_end` and `mana_end` per
reported hero. Absence of the simulation flag means unknown provenance.
Only victories include the defeated pack in `defeated_monsters`. Use the pair
(`run_id`, `element_id`) to identify a map monster because replaying a seed
generates the same element IDs. Bosses guard both intermediate and final
floors. The generator does not request any mini-boss. An empty list on a
legacy victory cannot certify an empty encounter. A simulated fight must
not trigger a real reward.

## Confirmed chest openings

`dungeon.chest.opened.v1` retains its existing integration envelope and
zero-based `floor`. Use the one-based `floor_number` for statistics.
`chest_id` matches `element_id`. When available, `opener_hero_id`,
`opener_player_id`, `room_key`, `command_id` and `reward_id` link the
opening to the run and generated loot. A separate Reward claim determines
what was transferred. Leaderboard counts D05 in the exploration batch once.
