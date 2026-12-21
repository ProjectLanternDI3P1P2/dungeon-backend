# ADR-GLOB-013 — Per-Hero Dungeon Exploration

**Status:** Proposed

## Context

A `DungeonRun` keeps one position for the whole party (`HeroX`, `HeroY`), and one
step is one turn followed by the mobs' turn. Mob movement, contacts, fog of war
and chests assume a single hero. The product now requires that **each player
moves their own hero wherever they want**, with up to four heroes per run.

## Decision

**One position per hero.** The position moves from the run to each
`RunParticipant`. The floor stays a property of the run: all heroes are always on
the same floor (see "Gate"). A player can move only the hero they own; Dungeon
checks the hero against the authenticated user (ADR-GLOB-004).

**Light real time.** There is no global turn. Each accepted step by any hero
makes the mobs play one turn. A hero cannot step faster than a configurable
minimum interval. Commands of one run are serialized (concurrency token), applied
in arrival order, and idempotent on `commandId`. Heroes may share a tile, so one
hero cannot block a corridor for the others.

**Mobs.** A mob targets the nearest living hero; ties are broken by hero id so
the result stays deterministic.

**Shared fog of war.** The discovered rooms and visited tiles belong to the run
and are fed by every living hero. A ghost reveals nothing, to the party or to its
own player, and its player does not see the mobs: otherwise a knocked-out player
could scout the floor for the others.

**Contact.** A living hero touching a mob or a boss opens **one** encounter for
the whole group (ADR-GLOB-014). A hero engaged in an encounter cannot move or
interact until it ends.

**Knocked-out heroes are ghosts.** A hero at zero hit points becomes a ghost,
shown with a ghost placeholder. A ghost can still move between fights, but it cannot
trigger an encounter, be targeted by mobs, open chests or interact with anything.
Ghosts are not counted in combats: their players watch them (ADR-GLOB-014).

**Gate.** The first living hero to enter the gate starts a countdown of ten
seconds. Heroes in the gate are held on a waiting screen. The other living heroes
have ten seconds to reach it. At the end of the countdown the screen fades out
and **every** hero, including stragglers, ghosts and absent players, arrives at
the entrance of the next floor. If all living heroes are in the gate before the
end, the transition happens at once. The deadline is a UTC instant stored in the
run, so a pod restart does not lose it. The gate of a floor boss stays closed
until the boss is defeated.

**Contract.** The snapshot gains `heroes[]` (`heroId`, `playerId`, `x`, `y`,
`state` as `alive` or `ghost`, `presence`, `atGate`) and `gate` with its UTC
deadline. The change is additive (ADR-GLOB-007): the former single position stays
until every client has moved.

**Migration.** A migration copies the position of existing runs to each of their
participants.

## Consequences

- `MoveHero`, `MobTurn`, `DistanceField`, contact detection, chest reach and the
  fog update all take a hero instead of the run position.
- Presence (connected, disconnected, absent) stays independent from the position:
  an absent hero stays on the map and never holds the gate timer.
- The client replaces its whole state with every snapshot, as today.
- Dungeon generation by seed is unchanged.

## Alternatives Considered

- One shared party token: rejected by the product.
- Turn per player: rejected, too slow with four players.
- Fog of war per hero: rejected, harder to read and not asked for.

## Open points

- The minimum interval between two steps of a hero, to calibrate during testing.
- Whether a ghost needs to reach the gate (decided: no, it is carried along).
