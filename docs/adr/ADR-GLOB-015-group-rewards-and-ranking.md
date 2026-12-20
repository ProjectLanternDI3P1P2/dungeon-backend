# ADR-GLOB-015 — Group Rewards and Ranking

**Status:** Proposed

## Context

Reward already knows two group distributions (`Unique`: one copy to one eligible
participant, `SharedPerParticipant`: the same reward to everyone eligible) and the
participation states `Active`, `Dead`, `Disconnected` and `Left`. Leaderboard
ranks **heroes**, derives its statistics from raw events, and can rebuild a whole
generation from them. Nothing ties either of them to a real multi-hero run yet,
and the product adds two rules: playing in a group costs experience, and a dead
hero's score is frozen.

## Decision

**Loot.**

- A chest gives its loot to the hero who opens it.
- Boss loot is **shared, not duplicated**: each item goes to **one** eligible
  hero, drawn with equal chances (`Unique`), so heroes do not receive the same
  items.
- Ordinary enemy loot follows the same rule as boss loot.
- Eligible means: alive at the end of the combat and still `Active`. Ghosts and
  heroes who left are not eligible.

**Experience.** Every eligible hero receives the **same** experience for a
combat. When the run started with **two or more** heroes, every award is reduced
by **15 percent**. The size counted is the roster locked at start, not who is
connected, so leaving does not change it. Reward applies the reduction when it
awards, so the `XpAwarded` event already carries the final value and Leaderboard
never recomputes it.

**Ranking.** The ranking stays **per hero** and the group gives no bonus. Group
play is shown, not rewarded:

- the run history keeps the party size and the teammates (public handles only);
- two counters, runs in a group and runs alone, are displayed and not scored;
- a hero who left before the end gets no `games_completed` for that run.

**Frozen score.** When a hero is knocked out in a run, **its score stops growing
for that run**. Anything its team earns afterwards, such as experience, bosses
killed or the dungeon win, is not credited to it. What it earned before stays.
The rule is part of the Leaderboard projection: it is computed from the order of
the events of the run, so a rebuild gives the same result. It needs the hero's
knock-out instant in the events (combat results already carry it per hero; any
missing field is added additively).

## Consequences

- Reward must receive the roster size at the run start and each hero's state at
  the end of a combat.
- The projection changes its counters version, so Leaderboard rebuilds a new
  generation from the raw events (ADR-0038).
- The 15 percent is the single lever to balance group play against solo play.

## Alternatives Considered

- Score bonus for groups: rejected by the product.
- Same items for everybody: rejected, loot is shared among the group.
- Reducing experience at display time in Leaderboard: rejected, it would
  disagree with the experience the hero actually holds.

## Open points

- Rounding of the reduced experience (down, with a minimum of one).
- Whether ordinary enemy loot really follows the boss rule (assumed here, not
  confirmed by the product).
- Whether the reduction applies to every group size from two to four, or grows
  with the size (decided here: flat 15 percent).
