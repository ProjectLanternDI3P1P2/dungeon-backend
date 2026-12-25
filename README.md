# Dungeon backend

Deployment parameters and target service communications are documented in
[deployment configuration](docs/deployment-configuration.md).

The Dungeon microservice: it generates the dungeons, owns the dungeon runs and
serves their gameplay. A .NET 10 Clean Architecture solution, created from the
backend template, with its CI pipeline and branching flow.

Vocabulary is defined in [CONTEXT.md](./CONTEXT.md). Shared technical choices are
recorded in [BACKEND_TECHNICAL_DECISIONS.md](./docs/BACKEND_TECHNICAL_DECISIONS.md),
and the decisions behind this repository's own shape in [docs/adr](./docs/adr).

[![Quality gate status](https://sonarcloud.io/api/project_badges/measure?project=ProjectLanternDI3P1P2_dungeon-backend&metric=alert_status)](https://sonarcloud.io/summary/new_code?id=ProjectLanternDI3P1P2_dungeon-backend)

## Structure

```text
Dungeon.Domain/          entities, enums, domain services, repository interfaces
Dungeon.Application/     commands, queries, handlers, validators, pipeline behaviours
Dungeon.Infrastructure/  EF Core, repository implementations, external services
Dungeon.Presentation/    HTTP API: controllers, DTOs, middleware
Dungeon.Contracts/       owned Protobuf contracts and generated gRPC client/server types
Dungeon.Test/            xUnit tests for all of the above
```

`Presentation` is the Clean Architecture layer name for the HTTP API. There is no
user interface.

## Commands

```powershell
dotnet tool restore
dotnet restore Dungeon.Presentation.slnx
dotnet build Dungeon.Presentation.slnx
dotnet test --solution Dungeon.Presentation.slnx
dotnet run --project Dungeon.Presentation/Dungeon.Presentation.csproj
```

## Private NuGet packages

When a restore needs a private `*.Contracts` package from GitHub Packages, define
these credentials in the current PowerShell session before `dotnet restore` or
`dotnet run`:

```powershell
$env:NuGetPackageSourceCredentials_github = "Username=<github-login>;Password=<personal-access-token>;ValidAuthenticationTypes=Basic"
```

The token needs the `read:packages` scope. The `github` suffix matches the source
name in `NuGet.config`; never commit the token or add it to a tracked `.env` file.

## Dungeon generation

Dungeons are generated from a seed by `Dungeon.Domain/Services/Generation`, with a
versioned deterministic PRNG (`Dungeon.Domain/Services/Randomness`). The algorithm,
its guarantees, the seed rules and the HTTP contract are described in
[docs/architecture/GENERATION_DONJON.fr.md](docs/architecture/GENERATION_DONJON.fr.md).
The shape of new dungeons is configured under `Dungeon:Generation`
(`RoomCount`, `FloorCount`, `EasterEggOneIn`), the mobs under `Dungeon:Mobs`
([docs/architecture/DEPLACEMENT_MOBS.fr.md](docs/architecture/DEPLACEMENT_MOBS.fr.md)).

## Internal gRPC contract

`Dungeon.Contracts` owns the versioned `dungeon_run_v1.proto` and
`dungeon_player_v1.proto` contracts and the generated C# gRPC types. It is
referenced locally by the server projects; it never pulls this service's Domain or
Application types into the wire contract.

The internal gRPC endpoint exposes:

- `DungeonRunService/CreateDungeonRun`: Player calls it when the creator of a game
  session starts it (ADR-GLOB-011). Dungeon generates the dungeon, starts the run
  for a party of 1 hero (solo) to 4 heroes (multiplayer), locked for the whole
  run, and answers its `run_id`, `seed` and initial snapshot. Only the session
  creator starts it, and a hero takes part in one active run at a time. The call
  is idempotent per game session: a retry, with the same `command_id` or another
  one, returns the run the session already has. Statuses and an example are in
  [Dungeon.Contracts/README.md](Dungeon.Contracts/README.md).
- `DungeonPlayerService/GetPlayer`: the template example.

Clients reach the service through REST for non-gameplay reads and through the
SignalR `DungeonHub` at `/hubs/dungeons` for gameplay (moving, descending, drinking
a potion): its contract is in [docs/architecture/DUNGEON_HUB.fr.md](docs/architecture/DUNGEON_HUB.fr.md).
Locally, gRPC listens on
`http://localhost:8081`; Docker binds it only to loopback. In Kubernetes, expose
that port through an internal-only Service, never through the ingress.

Concrete gRPC service implementations in `Presentation/Grpc/Services` are mapped
automatically at startup. A new service only needs to inherit from its generated
contract base class; no additional `MapGrpcService<T>()` call is needed.

`Infrastructure/Grpc/Clients/PlayerGrpcClient` shows the consumer-side pattern.
Handlers depend on the `Application/Ports/IPlayerClient` port and its application
model, never on Protobuf or gRPC types. The adapter uses the generated typed client,
maps its response, and applies the configurable `Grpc:Player:TimeoutSeconds` deadline.
`RewardGrpcClient` follows it to ask Reward for a chest's loot and to take the potion
a hero drinks (`Grpc:Rewards`, `Reward.Contracts` package).

`Dungeon.Contracts` has an independent release line. A change outside
`Dungeon.Contracts/` never releases the package. When a contract release is made,
release-please creates a `contracts-vN.0.0` tag and `publish-contracts.yaml`
publishes the matching stable NuGet package to GitHub Packages. Each release
increments the major version.

[contracts.json](contracts.json) declares the versions, consumers and aliases.
The shared generator keeps NuGet references, Dockerfile.dev and Compose contexts
in sync. Use the producer PR label `contracts:preview` to opt in across declared
consumers or run **Update contract dependencies** on dev for a single consumer.
The workflow proposes each new stable major and can merge one approved bot PR
after checking the latest commit, its complete CI and the exact generated diff.
Application releases require stable contracts and verified image contents.
See the [shared contract guide](https://github.com/ProjectLanternDI3P1P2/leaderboard-backend/blob/036a2c5705b1c8078d4f8ebb1bde5bf1a14ac6ab/docs/contract-lifecycle.md)
for release matching, local Compose and retention safeguards.

The package page appears after the first release. To let a consuming repository's
GitHub Actions workflow restore the package without a personal token, grant that
repository `Read` access under **Package settings > Manage Actions access**. Its
workflow then needs `permissions: { packages: read }` and can authenticate its NuGet
source with the automatically-provided `GITHUB_TOKEN`. Developers authenticate once
on their own workstation with a personal access token (classic) scoped to
`read:packages`; neither kind of token belongs in a repository.

## Running the stack

```bash
cp .env.example .env   # once: the local RabbitMQ password, kept out of git
docker compose up -d --build
```

The API listens on <http://localhost:8080>, Postgres on host port 5433, and the
RabbitMQ management UI on <http://localhost:15672> (`dungeon` / the password in `.env`).
No password is committed: `appsettings.json` has none, and with `RabbitMq:Enabled`
the service refuses to start until one is configured. Because
`ASPNETCORE_ENVIRONMENT` is `Development`, the OpenAPI document is served at
`/openapi/v1.json` and the Scalar UI at `/scalar`.

```bash
curl http://localhost:8080/health/live
curl http://localhost:8080/health/ready
docker compose down -v   # -v also drops the database volume
```

In Development, the application applies the service migrations and seeds example
players on startup. The migrations live in `Dungeon.Infrastructure/Migrations`.

## Toolchain

The SDK version is pinned in `global.json`; `dotnet tool restore` installs the
coverage collector, EF Core Tools, CSharpier, and the git-hook runner declared in
`.config/dotnet-tools.json`.
Run `dotnet husky install` once per clone to enable the pre-commit hook — git
hook paths are local configuration and cannot be committed.

## Configuration

PostgreSQL is configured through the `ConnectionStrings` section.

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Port=5432;Database=dungeon;Username=dungeon",
    "PasswordFile": "/run/secrets/postgres_password"
  }
}
```

`PasswordFile` is optional. It injects the password from a Docker or Kubernetes
secret instead of storing it in the configuration file.

## Database migrations

`Dungeon.Infrastructure` owns both the migrations and the design-time
`DungeonDbContextFactory`, including the EF Core Design dependency. The factory
loads the Presentation configuration from the repository root and lets
`ConnectionStrings__DefaultConnection` override it.

```powershell
dotnet tool restore
dotnet tool run dotnet-ef migrations add <MigrationName> --project Dungeon.Infrastructure --startup-project Dungeon.Infrastructure
dotnet tool run dotnet-ef database update --project Dungeon.Infrastructure --startup-project Dungeon.Infrastructure
```

Development startup applies migrations before seeding. Production-like deployments
must run migrations as a controlled rollout step, never by every application instance.

For host-based development, `appsettings.Development.json` targets the Compose
PostgreSQL port `5433`. The Compose API uses its own `postgres:5432` connection.

## Asynchronous messaging

Use cases never publish to RabbitMQ directly. They save an `OutboxMessage` in the
PostgreSQL transaction of the command (`OutboxMessages.From` turns a broker-independent
`MessageEnvelope` into a row), so a message leaves only once the change it reports is
committed (ADR-GLOB-005). When `RabbitMq:Enabled` is true, the outbox worker sends the
pending rows to the durable `dungeon.events` topic exchange with the routing key
`<type>.v<version>` and publisher confirms; a row stays pending until RabbitMQ
confirms it.

Creating a player saves `dungeon.player.created.v1`, whose payload is the versioned
`PlayerCreated` Protobuf message wrapped in the envelope of `dungeon_events_v1.proto`.
Opening a chest saves `dungeon.chest.opened.v1` (`ChestOpened`). In Compose, the worker
connects to the `rabbitmq` service. For a local run without the broker, leave `Enabled`
false: the rows stay in PostgreSQL and the application keeps running.

Starting a run through gRPC stores a `DungeonRunStarted` collection event in the same
PostgreSQL transaction as the run when Player provides every participant's owner ID.
Sandbox and older clients can still start runs. With `RabbitMq:Enabled` set to true,
the outbox worker sends the stored `Leaderboard.Contracts` Protobuf envelope to
`dungeon.events` with routing key `dungeon.dungeon-run-started.v1`. A message stays
pending until RabbitMQ confirms routing. Retries reuse the message ID and body so
Leaderboard can deduplicate redeliveries. The first floor is reported as 1.

### Run statistics

Join the start and end on both `game_session_id` and `dungeon_id` (the run ID).
Both envelopes use the run ID as `transaction_id` and have different message IDs.
Keep each start actor's player and hero IDs, the initial floor and the envelope's
`occurred_at`. The start actor count fixes the original party size, even if a
member leaves before the end. A retry of the start command keeps the original
snapshot.

The end envelope carries the time of the terminal transition, final floor and
group outcome. Losses and abandonments list the remaining participants.
When the last player leaves an empty party, the run ends abandoned, with
the last leavers as actors and every departure marked `left`. If ghosts
remain after the last living hero leaves, the run ends lost. For a
win, only surviving heroes of the last fight appear. A missing starter can
therefore be a departure or a knockout. Keep the starter's participation when
joining an end received first, and treat conflicting terminal results for the
same run as an inconsistency. Individual outcomes belong to the consumer's
versioned scoring policy.

Apply `TrackDungeonStatistics` before deployment. The start payload now
includes dungeon level, generator version and ruleset version. The `2-`
prefix identifies the current rules and the suffix fingerprints the gate
timer, encounter configuration and monster movement settings. When the
Player request supplies a full roster, the start also includes the origin,
matchmaking group when applicable and each hero's class, personal dungeon
level and XP level. Join roster entries to actors by hero ID. Legacy calls
omit that context. The first accepted start remains authoritative on retries.

The validated `Leaderboard.Contracts` end event carries a coverage ID,
start time, revision and one final state per original
hero. Use `evidence` to distinguish `standing`, `ko` and `left`. A departure
retains its persisted time even after the participant row disappears.
`LeaveDungeonRun` returns the same time to Player on a successful retry.
For a missing pre-migration departure, the state is `unknown` and
`complete=false`. The optional terminal combat ID links the last accepted
fight. Require complete evidence and zero departures before treating a sole
survivor as the last hero standing. Completeness here covers final states
only. It does not certify delivery of other streams.

After local commit Dungeon calls Reward's idempotent `OpenRunInventory`
or `CloseRunInventory` once per affected hero. The boundaries match D01,
the hero's effective departure or D02, including ghosts. Calls run in
parallel with a 500 ms deadline. Reward also consumes durable D01/D02
messages and individual presence times to recover on RPC failure. A late
snapshot requires historical inventory data to establish the original state.

### Combat XP and the fourth boss

Player supplies the party maximum in `CreateDungeonRun.dungeon_level`.
The migration `AddRunDungeonLevel` defaults existing rows to 1. The stored
level survives retries, floor changes and combat replays. Reusing the seed
for a new party reuses the map and takes that party's own level. Runs with
owner IDs require four floors and use Combat even when the sandbox is in
`Stub` mode. The REST boss shortcut is unavailable for those runs.

The first accepted combat report atomically settles the encounter and writes
one [CombatResolved](Dungeon.Contracts/Protos/combat_resolved_v1.proto) to the
outbox. Reward consumes `dungeon.combat-resolved.v1` on the separate
`dungeon.progression` topic exchange (`RabbitMq:ProgressionExchangeName`).
Before enabling publication, bind independent durable queues for Reward,
Combat and Leaderboard to the same exchange and routing key. The persisted
`message_id` identifies the acceptance across all three deliveries.
`encounter_id` and `resolution_seq` identify and order the encounter within
the run. Each reported hero has an explicit `state_known` flag. When Combat
supplies a time, `time_origin=combat` and `combat_ended_at` equals
`occurred_at`. A legacy report uses `time_origin=acceptance` and leaves
`combat_ended_at` unset. New reports supply the effective `combat_started_at`,
the simulation flag, final HP and mana. Only victories explicitly marked
`is_simulated=false` include the defeated pack after verification against
the encounter. Simulated victories and those without provenance carry no
loot entries. A legacy report may still qualify for the historical XP flow.
Identify a monster by run and element ID because a seed replay repeats map
IDs. The generator produces
enemies and bosses. Intermediate bosses do not imply mini-bosses.
The event includes all reported heroes, including fallen ones. Progression
checks presence at the original combat end time. The XP flow is independent
of monster count, loot and the later outcome of the run.

Acceptance and abandonment use the same per-run lock. A D04 accepted
before abandonment remains deliverable with its original message ID even
after the run ends. A first report arriving after abandonment returns
`abandoned` without changing the encounter, hero resources, turn or outbox,
even if Combat supplied an earlier end time. The unresolved encounter
prevents D14 from certifying the combat stream. A duplicate for the same
combat returns the current run status without publishing again. A different
combat ID for an already linked encounter is rejected. Delayed responses
to `CreateCombat` cannot change a closed run.

Defeating the fourth boss also writes `dungeon.dungeon-run-ended.v1` to the
same outbox for `dungeon.events`. For a victory, its participants are the
heroes still standing after that fight. Player checks who was present at
that instant before granting personal dungeon progress. A knocked-out hero
can explore as a ghost if the adventure continues. Both events use the
same combat end timestamp, with acceptance time as a fallback for older
versions of Combat. Anonymous runs lack the ownership data needed for
progression and continue to skip these publications.

### Exploration evidence

Deploy the `StoreExplorationEvidence` migration and bind Leaderboard's queue to
`dungeon.events` with `dungeon.evidence-batch.v1` before enabling the new
producer. Started runs include `floor_count` and `room_count`. Upgrade
consumers for typed evidence first. The projects use the official
Leaderboard, Reward, Combat and Player contracts. Dungeon owns only the
schemas under `Dungeon.Contracts`.

For parties with owners, each successful action appends observations to
`DungeonRunObservations` in the same transaction. The per-run lock orders
commands. The terminal transaction writes the run end and the evidence to
the existing outbox. The journal stays separate from the graph loaded for
every step. The closure streams journal rows in the order stored, grouping
them into batches of up to 256 KiB of records before saving to the outbox.

Each collection envelope carries a `TypedEvidenceBatch` with typed records and
the run ID. Its hero and player identify a member for indexing. Attribute
actions using the records themselves. Deduplicate deliveries by message ID
and records by run, event and `stream_seq`. A run may span several envelopes.
Reconcile D14 against the complete set of records before awarding a success
that requires the absence of an action. A missing stream or incomplete
closure leaves the affected calculation pending.

| Event | Interpretation |
| --- | --- |
| D03 | An applied floor change, including the gate timer. The frozen participants include ghosts. The start event supplies the initial floor. |
| D05 | An approved chest opening names the active opener, the chest, the Reward command and the generated loot. A grant requires separate Reward confirmation. Keep the existing chest integration message out of these counts. |
| D06 | At startup each floor records its room templates and chests. A reachability walk from the entrance uses legal neighbouring tiles and the chest interaction range. Exclude inaccessible targets from completion totals. |
| D07 | Physical room entry, including each initial spawn and gate arrival. Ghost visits never uncover rooms. A spawn before the first step has movement sequence zero. |
| D08 | Actual displacements grouped by hero and floor in blocks of up to 128 steps. Individual step sequences continue across floors. Contacts without displacement produce no step. Forced arrivals at a gate deadline produce no walk. |
| D09 | The initiator issued the move. The contact hero directly touched the target or uniquely occupied the tile attacked by a monster. Ambiguous contact identities stay absent. Join to Combat by encounter ID. The guardian role is `none`, `floor` or `final`. |
| D10 | Physical gate arrivals of living heroes by transition, in server order. |
| D11 | One before/after record per applied potion effect. Join to the Reward debit by run and `use_id` (the command ID). A potion may have multiple effects. `occurred_at` is the application and optional `debited_at` the original debit. Potions are currently the only source of resource changes outside combat. |
| D13 | Per-hero activity intervals, ordered by interval sequence and clipped to individual presence. |
| D14 | D02 coverage and message IDs, expected combat IDs, effect count, simulation flag when known and each stream's revision, count and bounds. The closure checks floors, transitions, chests, contacts, combat resolutions and applied effects against stored state. Missing historical counters and unresolved encounters prevent certification. |

Use one-based floor numbers. Room keys such as `f2/r0` identify a room within
one run. `f2/corridor` distinguishes a contact outside rooms from room zero.
The existing numeric Combat field is unchanged. Current gameplay only permits
descending. The evidence records the actual previous and next floors.

### Gate order and activity time

Apply the additive `RecordEncounterActivity` and `VerifyRunEvidence`
migrations. The encounter retains Combat's effective start and end times,
simulation provenance and the heroes knocked out. A result arriving before
the opening RPC response can certify the same timeline. Legacy runs
without `activity_policy_version` in D06 omit both new streams from D14.

D10 uses the order of accepted moves. It links each physical arrival to its
D03 through `run_id` and `transition_id`. The arrival's `occurred_at` is the
time of the step onto the gate. The one-based `floor_number` refers to the
floor the party is leaving. Only living heroes still present for that
transition can receive credit. Count `gate_seq=1` once per transition for
`gate_first` when `living_party_size>1` at arrival. The original `party_size`
also includes ghosts. A timer can move a hero to the
next floor without generating an arrival.

D13 uses half-open UTC intervals `[started_at, ended_at)` at database
microsecond precision. `interval_seq` starts at one per hero and run.
`stream_seq` orders the entire stream in a run. Policy 2 uses effective
combat starts. Policy 1 retains the legacy first confirmation time when
any encounter lacks that source. Only durations in state `active`
contribute to `active_run_time`.

| State | Reason | Bounds |
| --- | --- | --- |
| `active` | `exploration` | From spawn or return to exploration until the next state change |
| `waiting` | `gate` | From entry until descent, an encounter or departure |
| `waiting` | `combat_start` | From D09 until combat starts, including retries |
| `active` | `combat` | Confirmed combat, including a living hero who was waiting at a gate |
| `ghost` | `knocked_out` | From resolution of the knockout until leaving or the run's end |

Each hero's timeline ends at personal departure or D02. Idle exploration
counts as active. Player reserves a paused state without a pause command
today. Explicit pause and resume boundaries must reach Dungeon before
supporting that mechanic. Connection loss alone does not establish a pause.

Check D14's overall coverage and the target stream's `complete` flag,
count and sequence bounds before consuming the records. For example, an
unconfirmed combat start or reversed clock invalidates D13 independently of
D10. Never synthesize a zero from absent coverage.

## Branching flow

```text
feature/xxx --merge commit--> dev --merge commit--> main --> tag + CHANGELOG
                         ^                      |
                         +----- back-merge -----+
```

- `dev` is the default branch. Open every feature pull request against it and
  merge it with a **merge commit**: every commit keeps its author and its own
  line in the history.
- Promote by opening a pull request from `dev` to `main`, also merged with a
  **merge commit**. Never squash or rebase — release-please reads the individual
  commits ([ADR-0002](./docs/adr/0002-merge-strategy-depends-on-the-target-branch.md)).
- release-please then maintains independent release pull requests on `main` for
  the application and the Protocol Buffer contracts. Merging one writes its
  changelog, bumps only its version and tags it (`vX.Y.Z` for the application,
  `contracts-vN.0.0` for contracts).
- A back-merge from `main` to `dev` follows automatically
  ([ADR-0003](./docs/adr/0003-automatic-back-merge-from-main-to-dev.md)).

Commit messages follow [Conventional Commits](https://www.conventionalcommits.org):
`feat:` and `fix:` appear in the changelog and move the version, everything else
(`chore:`, `ci:`, `cd:`, `refactor:`, `test:`, `docs:`, `build:`, `style:`) is hidden and
moves nothing. Since every commit reaches `main`, every commit message is checked:
by a `commit-msg` hook locally and by the `Commitlint` job in CI. The full rules
are in [docs/GIT_RULES.md](./docs/GIT_RULES.md).

## Continuous integration

| Workflow | Runs on | Does |
| --- | --- | --- |
| `ci.yaml` | PR to `dev` / `main`, push to `main` | Calls the reusable lint, test and build workflows |
| `commitlint.yaml` | PR to `dev` / `main` | Checks every commit message of the pull request |
| `sonar.yaml` | PR and push to `dev`, except Dependabot | Builds and tests under the SonarScanner for .NET, uploads coverage |
| `security.yml` | PR to `dev` / `main`, push to `main` | Trivy filesystem scan, zizmor workflow audit |
| `release-please.yaml` | push to `main` | Maintains the release pull request |
| `back-merge.yaml` | after a release | Opens and merges `main` → `dev` |

Formatting is enforced by `dotnet csharpier check .`. CSharpier runs locally on
staged C# files through Husky.Net, alongside a `commit-msg` hook checking the
Conventional Commits format. Run `dotnet tool restore` then `dotnet husky install`
once per clone.

## Integration tests

`Dungeon.Test/Integration` contains runnable examples for both a REST controller
and a gRPC service. They use `WebApplicationFactory`, PostgreSQL and Respawn.
Start the database with `docker compose up -d postgres`, then run:

```powershell
dotnet test --solution Dungeon.Presentation.slnx --filter "FullyQualifiedName~Integration"
```

Each fixture creates and drops a unique database, then applies the service
migrations. Set
`DUNGEON_TEST_DATABASE_CONNECTION` to use another administrative PostgreSQL
connection; it is never reset itself.

## Setting up a new repository from this template

1. Create the repository **public** (SonarQube Cloud's free tier requires it).
2. Import the organisation into SonarQube Cloud and create the project, then:
   - **Branches**: delete the `dev` entry SonarQube Cloud created on its own,
     then rename the main branch from `main` to `dev` — the rename is refused
     while a branch of that name already exists. The free plan covers one
     long-lived branch, and `dev` is the one that matters (ADR-0005).
   - **Administration → Analysis method**: switch **Automatic Analysis off**.
     Left on, it competes with the scanner and every CI analysis fails.
   - **Administration → New code**: previous version (ADR-0005).
3. Add `SONAR_TOKEN` and `BOT_TOKEN` as secrets. `BOT_TOKEN`, not the default
   `GITHUB_TOKEN`: a pull request opened by the latter triggers no workflow, so
   the release pull request would never get a CI run.
4. Set `dev` as the default branch and protect both `dev` and `main`. Required
   checks: `Lint / CSharpier`, `Test / dotnet test`, `Build / dotnet build`,
   `Trivy Security Scan`, `GitHub Actions audit`, `Commitlint`,
   `SonarQube Cloud scan` (ADR-0037). The last one is skipped on Dependabot pull
   requests, which GitHub counts as a success. Keep "require linear history" **off**, or the merge
   commits this flow depends on become impossible.
5. Add one ruleset on `dev` and `main` allowing **merge commits** only, so the
   merge strategy is enforced rather than merely written down (ADR-0007). No
   bypass is needed. Disable squash and rebase merging in the repository
   settings too.
6. Enable auto-merge on the repository; the back-merge workflow uses it.
7. Update `/k:` and
   `/o:` in `.github/workflows/sonar.yaml`.
