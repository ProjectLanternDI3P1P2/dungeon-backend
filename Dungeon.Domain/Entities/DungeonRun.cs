using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.Services.Generation;
using Dungeon.Domain.ValueObjects;

namespace Dungeon.Domain.Entities;

/// <summary>
/// One exploration of a generated dungeon by a Player game session (ADR-GLOB-011).
/// Only what changes during play is stored; the dungeon itself is regenerated from the
/// seed, the settings and the generator version.
/// </summary>
public sealed class DungeonRun
{
    /// <summary>A solo run has one hero; a multiplayer party has at most four.</summary>
    public const int MaximumPartySize = 4;

    private readonly List<RunMob> _mobs = [];
    private readonly List<RunParticipant> _participants = [];
    private readonly List<RunDeparture> _departures = [];
    public IReadOnlyList<RunDeparture> Departures => _departures;

    /// <summary>Counts applied effects independently of the D11 journal. Null on legacy runs.</summary>
    public int? ExpectedExplorationEffects { get; private set; }

    private readonly List<RunEncounter> _encounters = [];
    private List<int> _discoveredRoomIds = [];
    private List<Guid> _heroIds = [];
    private byte[] _visitedTiles = [];

    // Required by EF Core.
    private DungeonRun() { }

    public Guid Id { get; private set; }

    public Guid GameSessionId { get; private set; }

    /// <summary>
    /// The original heroes, up to <see cref="MaximumPartySize"/> in multiplayer.
    /// This list survives departures. Use <see cref="Participants"/> for current members.
    /// Empty for a run started without a roster, such as the REST sandbox.
    /// </summary>
    public IReadOnlyList<Guid> HeroIds => _heroIds;

    /// <summary>
    /// Whether the run was started with a locked party of players; the REST sandbox starts runs
    /// without one, even when it names the heroes that fight.
    /// </summary>
    public bool HasRoster => _heroIds.Count > 0;

    /// <summary>
    /// Whether the player is still present. Nobody joins a run after it starts.
    /// </summary>
    public bool IsParticipant(Guid playerId) =>
        HasRoster && _participants.Exists(member => member.PlayerId == playerId);

    /// <summary>Maximum personal dungeon level of the party when Player started this run.</summary>
    public int DungeonLevel { get; private set; }

    public Seed Seed { get; private set; }

    public int GeneratorVersion { get; private set; }

    public int RoomCount { get; private set; }

    public int FloorCount { get; private set; }

    public DungeonRunStatus Status { get; private set; }

    public int CurrentFloor { get; private set; }

    // The place of a run that has no hero to carry one (see Participants): kept, and kept up to
    // date at every floor, for them only. A hero has its own place, in RunParticipant.
    public int HeroX { get; private set; }

    public int HeroY { get; private set; }

    /// <summary>
    /// How long the others have to reach the gate once the first hero stands in it (ADR-GLOB-013).
    /// </summary>
    public static readonly TimeSpan GateWait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// When the gate takes every hero down, those who did not reach it included; null while no
    /// hero stands in it. Stored, so that a restart does not forget it.
    /// </summary>
    public DateTimeOffset? GateDeadline { get; private set; }

    /// <summary>Incremented by every accepted action: the game is turn-based.</summary>
    public int Turn { get; private set; }

    /// <summary>
    /// Whether the boss of the current floor is defeated, which opens the gate down to the
    /// next floor. Reset on arrival at a new floor.
    /// </summary>
    public bool IsFloorBossDefeated { get; private set; }

    /// <summary>
    /// Chests that this run has already opened. Their position and content remain deterministic
    /// in the generated map; this collection is the mutable per-run overlay.
    /// </summary>
    public List<OpenedChest> OpenedChests { get; private set; } = [];

    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>
    /// The mobs of the current floor, dead ones included, in no particular order: the database
    /// returns its rows as it likes. <see cref="MobsInOrder"/> gives the order they act in.
    /// </summary>
    public IReadOnlyList<RunMob> Mobs => _mobs;

    /// <summary>A sorted copy of <see cref="Mobs"/>, in element order: the order they act in.</summary>
    public IReadOnlyList<RunMob> MobsInOrder() => [.. _mobs.OrderBy(mob => mob.ElementId)];

    /// <summary>The rooms of the current floor a hero of the party has set foot in.</summary>
    public IReadOnlyList<int> DiscoveredRoomIds => _discoveredRoomIds;

    /// <summary>
    /// The tiles of the current floor a hero of the party has stood on, one bit per tile in
    /// row order: tile <c>i = y * width + x</c> is bit <c>i % 8</c> of byte <c>i / 8</c>. The
    /// client rebuilds its fog of war from them. Reset on arrival at a new floor.
    /// </summary>
    public ReadOnlyMemory<byte> VisitedTiles => _visitedTiles;

    /// <summary>
    /// Where the first hero still standing is (the first hero when all are ghosts; the place of
    /// the run when it has no hero): what a single-hero client reads. Every hero's own place is
    /// in <see cref="Participants"/>.
    /// </summary>
    public Position HeroPosition => LeadHero?.Position ?? new Position(HeroX, HeroY);

    // Owned rows may come back from PostgreSQL in a different order after every step.
    // The original roster fixes the legacy camera for the lifetime of the run.
    private RunParticipant? LeadHero
    {
        get
        {
            foreach (Guid heroId in _heroIds)
            {
                if (
                    _participants.Find(member => member.HeroId == heroId && !member.IsGhost) is
                    { } hero
                )
                    return hero;
            }

            return _participants.Find(member => !member.IsGhost)
                ?? _participants.Find(member => member.HeroId == _heroIds.FirstOrDefault())
                ?? _participants.FirstOrDefault();
        }
    }

    /// <summary>Where the mobs look for someone: every hero not knocked out.</summary>
    internal IReadOnlyList<Position> LivingHeroPositions() =>
        _participants.Count == 0
            ? [new Position(HeroX, HeroY)]
            : [.. _participants.Where(member => !member.IsGhost).Select(member => member.Position)];

    /// <summary>
    /// The heroes exploring the run and the hit points and mana they have left: those of the
    /// locked party, or those the development launcher named for a run without a roster.
    /// </summary>
    public IReadOnlyList<RunParticipant> Participants => _participants;

    /// <summary>Every encounter of the run, settled ones included.</summary>
    public IReadOnlyList<RunEncounter> Encounters => _encounters;

    /// <summary>The fight in progress, if any: the party is blocked and the mobs wait.</summary>
    public RunEncounter? OpenEncounter =>
        _encounters.SingleOrDefault(encounter => encounter.IsOpen);

    /// <summary>
    /// The encounter to show: the open one, or the one settled on this very turn (shown once,
    /// so that the client sees the outcome), otherwise none.
    /// </summary>
    public RunEncounter? VisibleEncounter =>
        OpenEncounter ?? _encounters.SingleOrDefault(encounter => encounter.ResolvedOnTurn == Turn);

    public DungeonSettings Settings => new(RoomCount, FloorCount);

    /// <param name="party">The locked party, each player with their hero; none without a roster.</param>
    /// <param name="sandboxHeroIds">
    /// Heroes of a run without a roster (development launcher): they fight, but no player is
    /// tied to them and they are not locked in the run. Ignored when there is a party.
    /// </param>
    /// <param name="dungeonLevel">The party maximum when Player started the run.</param>
    public static DungeonRun Start(
        Guid runId,
        Guid gameSessionId,
        GeneratedDungeon dungeon,
        DateTimeOffset startedAt,
        IEnumerable<PartyMember>? party = null,
        IEnumerable<Guid>? sandboxHeroIds = null,
        int dungeonLevel = 1
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dungeonLevel);
        Position entrance = dungeon.Floors[0].Entrance;
        List<PartyMember> members = party is null ? [] : [.. party];

        DungeonRun run = new()
        {
            Id = runId,
            GameSessionId = gameSessionId,
            DungeonLevel = dungeonLevel,
            Seed = dungeon.Seed,
            GeneratorVersion = dungeon.GeneratorVersion,
            ExpectedExplorationEffects = 0,
            RoomCount = dungeon.Settings.RoomCount,
            FloorCount = dungeon.Settings.FloorCount,
            Status = DungeonRunStatus.Active,
            CurrentFloor = 0,
            HeroX = entrance.X,
            HeroY = entrance.Y,
            Turn = 0,
            StartedAt = startedAt,
            _heroIds = [.. members.Select(member => member.HeroId)],
        };
        run.ArriveOn(dungeon.Floors[0]);
        if (run.HasRoster)
        {
            foreach (PartyMember member in members.DistinctBy(member => member.HeroId))
            {
                run._participants.Add(
                    RunParticipant.Join(member.HeroId, member.PlayerId, entrance)
                );
            }
        }
        else
        {
            foreach (Guid heroId in (sandboxHeroIds ?? []).Distinct())
            {
                run._participants.Add(RunParticipant.Join(heroId, at: entrance));
            }
        }

        return run;
    }

    /// <summary>
    /// The stub is for untracked exploration only. An attributed party always fights
    /// in Combat so its bosses cannot be cleared with the stand-in REST action.
    /// </summary>
    public EncounterRules? CombatRules(EncounterRules? rules)
    {
        if (rules is null || _participants.Count == 0)
            return null;
        if (rules.Mode == EncounterMode.Combat)
            return rules;

        return _participants.Exists(member => member.PlayerId.HasValue)
            ? rules with
            {
                Mode = EncounterMode.Combat,
            }
            : null;
    }

    /// <summary>
    /// Moves a hero exactly one tile; each hero walks on its own (ADR-GLOB-013). Walls,
    /// obstacles, the void, anything outside the floor and the gate of a boss still standing are
    /// rejected; the run is left unchanged when a move is refused. Once a living hero has moved,
    /// the mobs of the floor take their turn. A ghost walks too, but touches nothing, wakes no mob
    /// and shows the party nothing new. Nobody walks during a fight: a ghost watches it. Walking
    /// into the open gate holds the hero there: the floor changes for everybody when all the
    /// living heroes stand in the gate or <see cref="GateWait"/> has passed.
    /// </summary>
    /// <returns>Where the hero stands after the move, on the current floor.</returns>
    /// <param name="encounterRules">
    /// How contacts become fights; Stub (contact kills the mob) when omitted, and for a run
    /// without participants: Combat needs a hero.
    /// </param>
    /// <param name="playerId">
    /// The player who moves; their hero walks. Omitted: the first hero standing, which is the
    /// only one of a solo run.
    /// </param>
    /// <param name="now">The instant of the move, for the gate countdown.</param>
    /// <exception cref="NotRunParticipantException">The player has no hero in this run.</exception>
    public Position MoveHero(
        Direction direction,
        GeneratedDungeon dungeon,
        MobRules mobRules,
        EncounterRules? encounterRules = null,
        Guid? playerId = null,
        DateTimeOffset? now = null
    )
    {
        DungeonFloor floor = GetCurrentFloor(dungeon);
        RunParticipant? hero = ActingHero(playerId);
        if (OpenEncounter is RunEncounter fight)
        {
            throw new EncounterInProgressException(Id, fight.Id);
        }

        Position from = hero?.Position ?? new Position(HeroX, HeroY);
        if (hero?.AtGate == true)
        {
            throw new InvalidMoveException(from, "the hero waits in the gate for the others");
        }

        EncounterRules? combat = CombatRules(encounterRules);
        Position target = from.Step(direction);

        if (!floor.Contains(target))
        {
            throw new InvalidMoveException(target, "the tile is outside the dungeon");
        }

        CellType cell = floor.GetCell(target);
        if (hero?.IsGhost == true)
        {
            return MoveGhost(hero, target, cell);
        }

        if (cell == CellType.Gate)
        {
            return EnterGate(hero, target, floor, dungeon, now ?? DateTimeOffset.UtcNow);
        }

        if (!cell.IsWalkable())
        {
            throw new InvalidMoveException(target, $"a {cell} tile is not walkable");
        }

        if (
            combat is not null
            && !IsFloorBossDefeated
            && floor
                .GetElementsAt(target)
                .FirstOrDefault(element => element.Type == ElementType.Boss)
                is DungeonElement boss
        )
        {
            // Walking into the boss starts its fight; the hero stays where it stands.
            List<RunMob> escort =
            [
                .. _mobs.Where(mob =>
                    mob.IsActive && mob.Position.DistanceTo(from) <= combat.EngageRadius
                ),
            ];
            StartEncounter(
                EncounterTrigger.Boss,
                escort,
                boss.Id,
                floor,
                combat,
                Turn + 1,
                from,
                hero?.HeroId
            );
            Turn++;
            return from;
        }

        if (_mobs.FirstOrDefault(mob => mob.IsActive && mob.Position == target) is RunMob blocker)
        {
            if (combat is null)
            {
                throw new InvalidMoveException(target, "a mob stands there");
            }

            // A step into a mob is a contact: the hero stays, the mob and those in reach fight.
            List<RunMob> pack =
            [
                blocker,
                .. _mobs.Where(mob =>
                    mob.IsActive
                    && mob != blocker
                    && mob.Position.DistanceTo(from) <= combat.EngageRadius
                ),
            ];
            StartEncounter(
                EncounterTrigger.Collision,
                pack,
                null,
                floor,
                combat,
                Turn + 1,
                from,
                hero?.HeroId
            );
            Turn++;
            return from;
        }

        Place(hero, target);
        Visit(target, floor);
        MobTurn.Play(this, floor, mobRules, combat);
        Turn++;

        return target;
    }

    /// <summary>Use the exact roster order and fallback used by the legacy solo controls.</summary>
    public RunParticipant? ActingHero(Guid? playerId) =>
        playerId is { } player ? ParticipantOf(player) : LeadHero;

    private RunParticipant ParticipantOf(Guid playerId) =>
        _participants.Find(member => member.PlayerId == playerId)
        ?? throw new NotRunParticipantException(Id);

    private void Place(RunParticipant? hero, Position tile)
    {
        if (hero is null)
        {
            HeroX = tile.X;
            HeroY = tile.Y;
            return;
        }

        hero.MoveTo(tile);
    }

    /// <summary>
    /// A ghost walks the floor; nothing reacts to it, no mob plays, and the fog of the party stays
    /// as the living heroes left it.
    /// </summary>
    private Position MoveGhost(RunParticipant ghost, Position target, CellType cell)
    {
        if (!cell.IsWalkable())
        {
            throw new InvalidMoveException(target, $"a ghost cannot cross a {cell} tile");
        }

        ghost.MoveTo(target);
        Turn++;
        return target;
    }

    /// <summary>
    /// The hero stands in the gate and waits. The first one starts the countdown; when every
    /// living hero is in the gate the floor changes at once.
    /// </summary>
    private Position EnterGate(
        RunParticipant? hero,
        Position gate,
        DungeonFloor floor,
        GeneratedDungeon dungeon,
        DateTimeOffset now
    )
    {
        if (!IsFloorBossDefeated)
        {
            throw new InvalidMoveException(
                gate,
                "the gate stays locked until the boss of this floor is defeated"
            );
        }

        if (floor.IsFinalFloor)
        {
            throw new InvalidMoveException(gate, "there is no floor below the last one");
        }

        if (hero is not null)
        {
            hero.MoveTo(gate);
            hero.EnterGate();
            GateDeadline ??= now + GateWait;
            if (_participants.Any(member => !member.IsGhost && !member.AtGate))
            {
                Turn++;
                return gate;
            }
        }

        return Descend(dungeon);
    }

    /// <summary>
    /// The countdown of the gate ran out: every hero goes down, those who did not reach the gate
    /// and the ghosts too. Nothing happens before the deadline. A command or the gate timer calls it.
    /// </summary>
    /// <returns>Whether the party went down.</returns>
    public bool ApplyGateDeadline(DateTimeOffset now, GeneratedDungeon dungeon)
    {
        if (
            Status != DungeonRunStatus.Active
            || OpenEncounter is not null
            || GateDeadline is not { } deadline
            || deadline > now
        )
        {
            return false;
        }

        Descend(dungeon);
        return true;
    }

    /// <summary>Refuses what cannot be done once the run is over or while a fight is unresolved.</summary>
    public void RequireExploring()
    {
        RequireActive();
        if (OpenEncounter is RunEncounter fight)
        {
            throw new EncounterInProgressException(Id, fight.Id);
        }
    }

    /// <summary>
    /// Gives the effects of a potion to one hero of the run. It costs no turn: the mobs do not
    /// play.
    /// </summary>
    public void DrinkPotion(
        Guid heroId,
        IReadOnlyCollection<PotionEffect> effects,
        HeroMaximums maximums
    )
    {
        RequireExploring();
        RunParticipant hero = _participants.Single(member => member.HeroId == heroId);
        foreach (PotionEffect effect in effects)
        {
            hero.Drink(effect, maximums);
            ExpectedExplorationEffects++;
        }
    }

    /// <summary>
    /// Freezes the pack of a contact into one encounter: the nearest mobs first, then by
    /// element id, at most <see cref="EncounterRules.MaxPackSize"/>. The mobs left out stay
    /// active; nobody dies until Combat reports the outcome.
    /// </summary>
    internal void StartEncounter(
        EncounterTrigger trigger,
        IReadOnlyCollection<RunMob> engaged,
        Guid? bossElementId,
        DungeonFloor floor,
        EncounterRules rules,
        int turn,
        Position origin,
        Guid? contactHeroId = null
    )
    {
        Position hero = origin;
        int room = bossElementId is null ? rules.MaxPackSize : Math.Max(0, rules.MaxPackSize - 1);
        List<RunMob> pack =
        [
            .. engaged
                .Distinct()
                .OrderBy(mob => mob.Position.DistanceTo(hero))
                .ThenBy(mob => mob.ElementId)
                .Take(room),
        ];
        foreach (RunMob mob in pack)
        {
            mob.Engage();
        }

        // A mob can engage a different hero from the one issuing the command. Do
        // not arbitrarily choose between two occupants of the same origin tile.
        if (contactHeroId is null)
        {
            var occupants = _participants.Where(p => !p.IsGhost && p.Position == origin).ToArray();
            if (occupants.Length == 1)
                contactHeroId = occupants[0].HeroId;
        }
        _encounters.Add(
            RunEncounter.Start(
                trigger,
                CurrentFloor,
                floor.GetRoomId(hero),
                [.. pack.Select(mob => mob.ElementId)],
                bossElementId,
                turn,
                contactHeroId
            )
        );
    }

    /// <summary>Combat opened the fight of the encounter. Idempotent.</summary>
    public void MarkEncounterCombatStarted(
        Guid encounterId,
        Guid combatId,
        DateTimeOffset? startedAt = null,
        bool verified = false,
        bool? simulated = null
    )
    {
        if (Status == DungeonRunStatus.Active)
            RequireEncounter(encounterId).CombatStarted(combatId, startedAt, verified, simulated);
    }

    /// <summary>Combat could not be reached: the encounter waits for a retry, the party stays blocked.</summary>
    public void MarkEncounterCombatUnavailable(Guid encounterId)
    {
        if (Status == DungeonRunStatus.Active)
            RequireEncounter(encounterId).CombatUnavailable();
    }

    /// <summary>
    /// Applies the outcome Combat reported. Won: the pack dies (the boss is defeated for a
    /// boss fight). Lost: the run is lost. Fled: the defeated mobs die, the others survive
    /// and rest on their next turn. The heroes keep the hit points and mana they ended with.
    /// Reporting the same fight twice changes nothing.
    /// </summary>
    /// <returns>The newly settled encounter, or null for a duplicate or closed run.</returns>
    public RunEncounter? ResolveEncounter(
        Guid encounterId,
        Guid combatId,
        EncounterOutcome outcome,
        IReadOnlyCollection<HeroFinalState> heroes,
        IReadOnlyCollection<Guid> defeatedElementIds,
        GeneratedDungeon dungeon,
        DateTimeOffset? resolvedAt = null,
        DateTimeOffset? startedAt = null,
        bool? simulated = null
    )
    {
        RunEncounter encounter = RequireEncounter(encounterId);
        if (encounter.CombatId is Guid known && known != combatId)
        {
            throw new EncounterNotFoundException(
                Id,
                encounterId,
                $"its fight is combat '{known}', not '{combatId}'"
            );
        }

        // The run lock orders acceptance and abandonment. Previously accepted D04
        // messages remain in the outbox, but a closed run cannot admit a new one.
        if (encounter.Status == EncounterStatus.Resolved || Status != DungeonRunStatus.Active)
            return null;

        if (startedAt.HasValue || simulated.HasValue || encounter.IsSimulated.HasValue)
        {
            var living = _participants.Where(p => !p.IsGhost).Select(p => p.HeroId).ToHashSet();
            var pack = encounter.MobElementIds.ToHashSet();
            if (encounter.BossElementId is { } boss)
                pack.Add(boss);
            if (
                living.Count != heroes.Count
                || !living.SetEquals(heroes.Select(h => h.HeroId))
                || !pack.IsSupersetOf(defeatedElementIds)
                || (outcome == EncounterOutcome.Won && !pack.SetEquals(defeatedElementIds))
            )
                throw new EncounterNotFoundException(
                    Id,
                    encounterId,
                    "combatants or defeated elements do not match the encounter"
                );
        }

        if (heroes.Any(hero => !_participants.Exists(member => member.HeroId == hero.HeroId)))
        {
            throw new EncounterNotFoundException(
                Id,
                encounterId,
                "a reported hero is not part of this run"
            );
        }

        Turn++;
        SettlePack(encounter, outcome, defeatedElementIds);
        ApplyEncounterOutcome(encounter, outcome, dungeon);
        foreach (HeroFinalState hero in heroes)
        {
            RunParticipant participant = _participants.Single(p => p.HeroId == hero.HeroId);
            // A hero knocked out stays out: it walks on as a ghost (ADR-GLOB-013), nobody revives.
            participant.Keep(hero.IsStanding ? hero.CurrentHp : 0, hero.CurrentMana);
        }

        encounter.Resolve(
            combatId,
            outcome,
            Turn,
            resolvedAt,
            [.. heroes.Where(h => !h.IsStanding).Select(h => h.HeroId)],
            startedAt,
            simulated
        );
        return encounter;
    }

    private void SettlePack(
        RunEncounter encounter,
        EncounterOutcome outcome,
        IReadOnlyCollection<Guid> defeatedElementIds
    )
    {
        HashSet<Guid> defeated = [.. defeatedElementIds];
        foreach (RunMob mob in _mobs.Where(mob => encounter.MobElementIds.Contains(mob.ElementId)))
        {
            bool dies =
                outcome == EncounterOutcome.Won
                || (outcome == EncounterOutcome.Fled && defeated.Contains(mob.ElementId));
            if (dies && mob.IsActive)
            {
                mob.Kill(Turn);
            }
            else
            {
                mob.Release(skipNextTurn: outcome == EncounterOutcome.Fled);
            }
        }
    }

    private void ApplyEncounterOutcome(
        RunEncounter encounter,
        EncounterOutcome outcome,
        GeneratedDungeon dungeon
    )
    {
        if (outcome == EncounterOutcome.Lost && Status == DungeonRunStatus.Active)
        {
            Status = DungeonRunStatus.Lost;
        }
        else if (
            outcome == EncounterOutcome.Won
            && encounter.Trigger == EncounterTrigger.Boss
            && Status == DungeonRunStatus.Active
            && encounter.Floor == CurrentFloor
        )
        {
            IsFloorBossDefeated = true;
            if (dungeon.Floors[CurrentFloor].IsFinalFloor)
            {
                Status = DungeonRunStatus.Won;
            }
        }
    }

    public void Abandon()
    {
        if (Status != DungeonRunStatus.Active)
            return;

        Status = DungeonRunStatus.Abandoned;
        Turn++;
    }

    /// <summary>
    /// The heroes of a player leave the run, which goes on for the others. <see cref="HeroIds"/>
    /// keeps them: the party the run started with sets the group experience (ADR-GLOB-015).
    /// </summary>
    /// <returns>False when the run is already over.</returns>
    public bool Leave(Guid playerId, DateTimeOffset now)
    {
        if (Status != DungeonRunStatus.Active)
        {
            return false;
        }

        if (!_participants.Exists(member => member.PlayerId == playerId))
        {
            return true;
        }

        RequireExploring();
        foreach (var member in _participants.Where(member => member.PlayerId == playerId))
            _departures.Add(new RunDeparture(member.HeroId, playerId, now));
        _participants.RemoveAll(member => member.PlayerId == playerId);

        if (_participants.Count == 0)
        {
            Status = DungeonRunStatus.Abandoned;
        }
        // Ghosts remaining after the last living hero leaves can neither fight nor open the gate.
        else if (_participants.TrueForAll(member => member.IsGhost))
        {
            Status = DungeonRunStatus.Lost;
        }
        else if (!_participants.Exists(member => member.AtGate))
        {
            GateDeadline = null;
        }
        else if (_participants.TrueForAll(member => member.IsGhost || member.AtGate))
        {
            GateDeadline = now;
        }

        Turn++;
        return true;
    }

    private RunEncounter RequireEncounter(Guid encounterId) =>
        _encounters.SingleOrDefault(encounter => encounter.Id == encounterId)
        ?? throw new EncounterNotFoundException(Id, encounterId, "no such encounter in this run");

    /// <summary>
    /// Debug only: puts a new mob on a free floor tile of the sandbox (<see cref="SandboxDungeon"/>).
    /// It counts as an action, but the mobs do not play: they move when the hero does.
    /// </summary>
    public void SpawnMob(EnemyKind kind, Position at, GeneratedDungeon dungeon)
    {
        DungeonFloor floor = GetCurrentFloor(dungeon);

        if (!dungeon.IsSandbox)
        {
            throw new InvalidSpawnException(at, "mobs are only spawned by hand in the sandbox");
        }

        if (!floor.IsWalkable(at) || floor.GetRoomId(at) is not int roomId)
        {
            throw new InvalidSpawnException(at, "the tile is not the floor of a room");
        }

        if (
            LivingHeroPositions().Contains(at)
            || _mobs.Any(mob => mob.IsActive && mob.Position == at)
        )
        {
            throw new InvalidSpawnException(at, "the tile is taken");
        }

        Guid id = Guid.NewGuid();
        _mobs.Add(RunMob.Spawn(new DungeonElement(id, ElementType.Enemy, at, roomId, kind)));
        Turn++;
    }

    /// <summary>Every hero arrives at the entrance of the next floor, wherever it stood.</summary>
    private Position Descend(GeneratedDungeon dungeon)
    {
        CurrentFloor++;
        ArriveOn(dungeon.Floors[CurrentFloor]);
        Position entrance = dungeon.Floors[CurrentFloor].Entrance;
        HeroX = entrance.X;
        HeroY = entrance.Y;
        foreach (RunParticipant member in _participants)
        {
            member.MoveTo(entrance);
            member.LeaveGate();
        }

        GateDeadline = null;
        IsFloorBossDefeated = false;
        Turn++;

        return entrance;
    }

    /// <summary>
    /// Records the victory over the boss of the current floor: the gate down opens, and
    /// defeating the boss of the last floor wins the run. The fight itself belongs to
    /// Combat; the hero must be in the boss room. Recording it twice changes nothing.
    /// </summary>
    public void DefeatFloorBoss(GeneratedDungeon dungeon)
    {
        DungeonFloor floor = GetCurrentFloor(dungeon);
        if (IsFloorBossDefeated)
        {
            return;
        }

        Room bossRoom = floor.Rooms.Single(room => room.Type == RoomType.Boss);
        if (floor.GetRoomId(HeroPosition) != bossRoom.Id)
        {
            throw new BossNotInReachException(Id, CurrentFloor);
        }

        IsFloorBossDefeated = true;
        Turn++;

        if (floor.IsFinalFloor)
        {
            Status = DungeonRunStatus.Won;
        }
    }

    /// <summary>
    /// Opens the chest represented by an <see cref="ElementType.Item"/> on the current floor.
    /// Refused while an encounter is open: the party fights before it loots.
    /// The party must stand on the chest tile or one of its eight neighbouring tiles. A chest opens
    /// once: opening it again is refused (<see cref="ChestAlreadyOpenedException"/>).
    /// </summary>
    public void OpenChest(
        Guid elementId,
        GeneratedDungeon dungeon,
        DateTimeOffset openedAt,
        Guid? playerId = null
    )
    {
        DungeonFloor floor = GetCurrentFloor(dungeon);
        if (OpenEncounter is RunEncounter fight)
        {
            throw new EncounterInProgressException(Id, fight.Id);
        }

        DungeonElement? chest = floor.Elements.SingleOrDefault(element =>
            element.Id == elementId && element.Type == ElementType.Item
        );

        if (chest is null)
        {
            throw new ChestNotFoundException(Id, CurrentFloor, elementId);
        }

        RunParticipant? opener = ActingHero(playerId);
        if (opener is { IsGhost: true })
        {
            throw new GhostCannotInteractException(Id, opener.HeroId);
        }

        Position reach = opener?.Position ?? HeroPosition;
        if (reach.DistanceTo(chest.Position) > 1)
        {
            throw new ChestNotInReachException(Id, CurrentFloor, elementId);
        }

        if (
            OpenedChests.Any(opened =>
                opened.Floor == CurrentFloor && opened.ElementId == elementId
            )
        )
        {
            throw new ChestAlreadyOpenedException(Id, CurrentFloor, elementId);
        }

        OpenedChests.Add(new OpenedChest(Id, CurrentFloor, elementId, openedAt));
        Turn++;
    }

    private void RequireActive()
    {
        if (Status != DungeonRunStatus.Active)
        {
            throw new DungeonRunNotActiveException(Id, Status);
        }
    }

    private DungeonFloor GetCurrentFloor(GeneratedDungeon dungeon)
    {
        RequireActive();

        if (dungeon.Seed != Seed || dungeon.GeneratorVersion != GeneratorVersion)
        {
            throw new ArgumentException(
                $"Dungeon {dungeon.Seed} v{dungeon.GeneratorVersion} is not the dungeon of run '{Id}'.",
                nameof(dungeon)
            );
        }

        return dungeon.Floors[CurrentFloor];
    }

    /// <summary>Whether a hero of the party has stood on this tile of the current floor.</summary>
    public bool HasVisited(Position tile, DungeonFloor floor)
    {
        int index = tile.Y * floor.Width + tile.X;
        return floor.Contains(tile)
            && index / 8 < _visitedTiles.Length
            && (_visitedTiles[index / 8] & (1 << (index % 8))) != 0;
    }

    private void Visit(Position tile, DungeonFloor floor)
    {
        if (HasVisited(tile, floor))
        {
            return;
        }

        // A new array rather than a bit flipped in place, so that EF Core sees the change.
        // A run started before the tiles were recorded has none yet.
        int size = (floor.Width * floor.Height + 7) / 8;
        byte[] tiles = _visitedTiles.Length == size ? [.. _visitedTiles] : new byte[size];
        int index = tile.Y * floor.Width + tile.X;
        tiles[index / 8] |= (byte)(1 << (index % 8));
        _visitedTiles = tiles;
    }

    internal void Discover(int roomId)
    {
        if (!_discoveredRoomIds.Contains(roomId))
        {
            _discoveredRoomIds.Add(roomId);
        }
    }

    /// <summary>
    /// The mobs of the floor the party arrives on take over from those of the floor above:
    /// one per enemy element, on its spawn tile. Only the arrival room is discovered, and only
    /// the entrance visited.
    /// </summary>
    private void ArriveOn(DungeonFloor floor)
    {
        _mobs.Clear();
        _mobs.AddRange(
            floor.Elements.Where(element => element.Type == ElementType.Enemy).Select(RunMob.Spawn)
        );
        _discoveredRoomIds = floor.GetRoomId(floor.Entrance) is int room ? [room] : [];
        _visitedTiles = [];
        Visit(floor.Entrance, floor);
    }
}
