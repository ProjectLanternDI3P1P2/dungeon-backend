# Start a run with a reserve-then-confirm saga

Starting a run changes the state of two services. Player calls `CreateDungeonRun` over
gRPC, Dungeon commits the run and locks its heroes, then Player commits its game session.
No transaction spans both databases (ADR-GLOB-005). If Player fails after Dungeon's
commit (a failed commit, a crash, a lost answer that nobody retries), Dungeon keeps an
active run that no session points to. Its heroes stay locked for good, since a hero takes
part in one active run at a time (ADR-GLOB-011). This is the case for which ADR-GLOB-005
allows a saga: several services, one business outcome, no local transaction possible, and
a compensation after a partial failure.

## Decision

Dungeon reserves the run, and the party confirms it:

1. **Reserve.** `CreateDungeonRun` stores a run with a party as reserved until
   `ReservedUntil` (5 minutes by default). Its heroes are locked, but
   `dungeon-run-started` is not written to the outbox yet.
2. **Confirm.** The first member of the party who joins the hub confirms the run
   (`ConfirmedAt`) and writes `dungeon-run-started` to the outbox, in the same
   transaction. The client learns the run id only from Player's answer, which Player
   sends after committing its session: a join proves that the session exists. Every
   later join is a no-op.
3. **Compensate.** `DungeonRunReservationSweeper` abandons the runs that nobody confirmed
   before the deadline, every 30 seconds, by batches of 100, which frees their heroes.
   The other services never heard of these runs, so no compensating event is needed.

A retry of the same start after expiry is refused with `FAILED_PRECONDITION`, so Player
commits no session on a released run. A new start of the same session gets a new run.

Sandbox runs, which have no party, are never reserved. Runs stored before this change
have no `ReservedUntil` and need no confirmation.

### Concurrency

A join can confirm a run while the sweep abandons it.

- The sweep is one `UPDATE … WHERE "ConfirmedAt" IS NULL … FOR UPDATE SKIP LOCKED`.
  PostgreSQL checks the condition again on each row it locks, so it skips a run
  confirmed in the meantime. `SKIP LOCKED` lets several instances sweep at once.
- `Status` is a concurrency token. A join that loses the race fails with a concurrency
  conflict instead of confirming an abandoned run.

## Considered Options

- **Player confirms through an event.** Player publishes `game-session-started` from its
  outbox, and Dungeon consumes it. This is the textbook version, but it needs a new
  contract in `Player.Contracts` and a RabbitMQ consumer in Dungeon, and the Player
  squad has not planned it. It can be added later as a second source of confirmation:
  confirming is idempotent.
- **Player compensates with a `CancelDungeonRun` call.** This is simpler, but a Player
  that crashes between the two commits never sends the call. A sweep would be needed
  anyway.
- **Two-phase commit.** This is rejected by ADR-GLOB-005.

## Consequences

- A party that never joins its run loses it after the deadline, and starts again from the
  lobby. The deadline is configurable (`DungeonRunReservation:ConfirmationTimeoutSeconds`).
- `dungeon-run-started` is published at the first join, not when Player calls. Its
  `OccurredAt` is still the start of the run.
- Each expired reservation is logged as a warning: it is a start that Player did not
  complete, worth an alert if it keeps happening.
- `DungeonRunReservation:Enabled=false` restores the behaviour from before this decision,
  without a migration. The integration tests of a started run use it.
