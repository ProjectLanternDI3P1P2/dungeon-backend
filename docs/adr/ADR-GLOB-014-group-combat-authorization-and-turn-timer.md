# ADR-GLOB-014 — Group Combat, Authorization and Turn Timer

**Status:** Proposed

## Context

Combat already resolves a fight between several heroes and several monsters,
orders turns by speed and broadcasts the state to the group `combat:{id}`. Two
things are missing for multiplayer. `CombatHub` does not check that the caller
owns the acting hero: its own comment says the restriction "comes with
multiplayer". And the turn timer is lazy: an overdue turn is only passed when the
next command or `JoinCombat` arrives, so an absent player blocks everyone.

## Decision

**Who fights.** One encounter opens one combat. Its participants are **all living
heroes of the run, wherever they stand** in the dungeon. Knocked-out heroes
(ghosts) are not participants; their players are taken to the combat as
spectators. At most four heroes fight; monster stats keep
scaling with the group size.

**Authorization.** `CreateCombat` carries the owning `player_id` of each
participant (additive field, ADR-GLOB-007). Combat then enforces:

- `JoinCombat` is refused unless the authenticated user owns at least one
  participant, or is one of the `spectator_player_ids` of `CreateCombat`;
- `SubmitAction` and `PassTurn` are refused unless the `actorId` hero belongs to
  the authenticated user.

**Monster targets.** A monster goes for the hero with the smallest share of its
hit points left 40% of the time, and for any living hero otherwise.

**Active turn timer.** A background worker, safe with several pods, passes the
turn of any fighter whose deadline is over, with the same idempotent command path
and the concurrency token as a manual action. The lazy check stays as a safety
net.

**Turn duration.**

- A turn lasts **60 seconds** by default.
- Each time a hero's turn is passed automatically, that hero's next turn is
  halved: 60, 30, 15, then 10 seconds. **10 seconds is the minimum**; it never
  goes lower.
- A manual action puts that hero back to 60 seconds.
- The counter belongs to the fighter and is stored with the combat, so a restart
  keeps it.
- The deadline stays a UTC instant sent to the client.

**End of combat.** Victory when every monster is knocked out; defeat when every
hero is knocked out. Combat reports the final state of **each** hero to Dungeon
(`ReportCombatResult`), as today. Heroes at zero hit points become ghosts in the
run. The run is lost only when no living hero remains. There is no revival in
this version.

**Allies.** Abilities target enemies or the caster. Targeting allies (healing,
buffs) is **not** in the first release and is recorded as a known shortcut:
`shortcut: no ally targeting, add it with the first healing ability`.

## Consequences

- Combat needs the owner player of every hero in its request; Dungeon already
  knows it from the roster.
- Absent players cost the group at most a few passed turns, then ten seconds a
  turn, never a blocked fight.
- Timer state and counters are part of the combat persistence.

## Alternatives Considered

- Only heroes near the contact fight: rejected by the product.
- Fixed turn duration: rejected, an absent player would slow every round.
- Passing the turn at the next command only (lazy): rejected, it blocks a fight
  whenever nobody sends a command.

## Open points

- Whether an `absent` presence skips straight to the ten-second turn.
- Whether a reconnecting player's counter resets.
