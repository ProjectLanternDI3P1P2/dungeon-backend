using Dungeon.Application.Features.EncounterUseCase.ResolveEncounter;
using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Leaderboard.Contracts.Collection.V1;
using Moq;
using Progression.Combat.V1;
using Serilog.Core;

namespace Dungeon.Test.Features.EncounterUseCase;

/// <summary>What Combat reports becomes the state of the run; the same report twice changes nothing.</summary>
public sealed class ResolveEncounterCommandHandlerTests
{
    private static readonly Guid HeroId = Guid.Parse("00000000-0000-0000-0000-00000000aaaa");
    private static readonly Guid PlayerId = Guid.Parse("00000000-0000-0000-0000-00000000bbbb");
    private readonly List<OutboxMessage> _published = [];
    private readonly Mock<IDungeonRunRepository> _repository = new();
    private readonly Mock<IDungeonProvider> _provider = new();
    private readonly ResolveEncounterCommandHandler _handler;
    private readonly GeneratedDungeon _dungeon = DungeonTestData.Arena(
        ["#######", "#Hzz..#", "#######"],
        new RoomBounds(1, 1, 5, 1)
    );

    public ResolveEncounterCommandHandlerTests()
    {
        _repository
            .Setup(r => r.ReadObservationsAsync(It.IsAny<Guid>()))
            .Returns(AsyncEnumerable.Empty<string>());
        _provider
            .Setup(provider =>
                provider.Get(It.IsAny<Seed>(), It.IsAny<DungeonSettings>(), It.IsAny<int>())
            )
            .Returns(_dungeon);
        _repository
            .Setup(repository => repository.AddOutboxMessage(It.IsAny<OutboxMessage>()))
            .Callback<OutboxMessage>(_published.Add);
        _handler = new ResolveEncounterCommandHandler(
            _repository.Object,
            _provider.Object,
            Mock.Of<IClock>(clock => clock.UtcNow == DateTimeOffset.UnixEpoch),
            Logger.None
        );
    }

    [Fact]
    public async Task VerifiedGuardian_UsesOnlyTheDefinitionOfTheFrozenBoss()
    {
        var arena = DungeonTestData.Arena(
            ["#######", "#H.X..#", "#######"],
            new RoomBounds(1, 1, 5, 1)
        );
        _provider
            .Setup(p => p.Get(It.IsAny<Seed>(), It.IsAny<DungeonSettings>(), It.IsAny<int>()))
            .Returns(arena);
        var run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            arena,
            DateTimeOffset.UtcNow,
            [new PartyMember(PlayerId, HeroId)],
            null
        );
        for (int i = 0; i < 2; i++)
            run.MoveHero(
                Direction.East,
                arena,
                MobRules.Default,
                new EncounterRules(EncounterMode.Combat, 2, 6)
            );
        _repository
            .Setup(r => r.GetByIdAsync(run.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(run);
        var encounter = run.OpenEncounter!;
        var boss = encounter.BossElementId!.Value;
        var definition = Guid.NewGuid();
        var report = Command(run, encounter, Guid.NewGuid(), EncounterOutcome.Won) with
        {
            StartedAt = run.StartedAt.AddSeconds(5),
            EndedAt = run.StartedAt.AddSeconds(8),
            IsSimulated = false,
            DefeatedElementIds = [boss],
            DefeatedDefinitions = new Dictionary<Guid, Guid> { { boss, definition } },
        };
        await _handler.Handle(report, TestContext.Current.CancellationToken);
        var resolved = CombatResolved.Parser.ParseFrom(
            _published.Single(x => x.RoutingKey == CombatResolvedMessage.RoutingKey).Body
        );
        var guardian = Assert.Single(resolved.DefeatedMonsters);
        Assert.True(guardian.IsBoss);
        Assert.Equal(definition.ToString(), guardian.MonsterDefinitionId);
    }

    [Fact]
    public async Task Handle_Won_KeepsTheRunActiveAndKillsThePack()
    {
        DungeonRun run = RunInContact();
        RunEncounter encounter = run.OpenEncounter!;

        string status = await _handler.Handle(
            Command(run, encounter, Guid.NewGuid(), EncounterOutcome.Won),
            TestContext.Current.CancellationToken
        );

        status.Should().Be("active");
        run.MobsInOrder().Should().HaveCount(2).And.OnlyContain(mob => !mob.IsActive);
        run.OpenEncounter.Should().BeNull();
        run.Participants.Single().CurrentHp.Should().Be(80);
    }

    [Fact]
    public async Task VerifiedReport_RecordsTheFrozenPackAndFinalResourcesOnce()
    {
        var run = RunInContact(new Dictionary<Guid, Guid> { [HeroId] = PlayerId });
        var encounter = run.OpenEncounter!;
        var report = Command(run, encounter, Guid.NewGuid(), EncounterOutcome.Won) with
        {
            StartedAt = run.StartedAt.AddSeconds(5),
            EndedAt = run.StartedAt.AddSeconds(8),
            IsSimulated = false,
        };
        var token = TestContext.Current.CancellationToken;
        await _handler.Handle(report, token);
        await _handler.Handle(report, token);
        var result = CombatResolved.Parser.ParseFrom(_published.Single().Body);
        result.CombatStartedAt.ToDateTimeOffset().Should().Be(report.StartedAt!.Value);
        result.HasIsSimulated.Should().BeTrue();
        result.IsSimulated.Should().BeFalse();
        result
            .DefeatedMonsters.Select(m => Guid.Parse(m.ElementId))
            .Should()
            .BeEquivalentTo(encounter.MobElementIds);
        result
            .DefeatedMonsters.Should()
            .OnlyContain(m => !m.IsBoss && !m.IsMiniBoss && !m.IsFinalGuardian);
        result.Participants.Single().HpEnd.Should().Be(80);
        result.Participants.Single().ManaEnd.Should().Be(10);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public async Task Won_SimulatedOrUnmarkedReport_DoesNotOfferLoot(bool? simulated)
    {
        var run = RunInContact(new Dictionary<Guid, Guid> { [HeroId] = PlayerId });
        var report = Command(run, run.OpenEncounter!, Guid.NewGuid(), EncounterOutcome.Won) with
        {
            StartedAt = run.StartedAt.AddSeconds(5),
            EndedAt = run.StartedAt.AddSeconds(8),
            IsSimulated = simulated,
        };
        var token = TestContext.Current.CancellationToken;
        await _handler.Handle(report, token);
        await _handler.Handle(report, token);
        var result = CombatResolved.Parser.ParseFrom(_published.Single().Body);
        result.Won.Should().BeTrue();
        result.HasIsSimulated.Should().Be(simulated.HasValue);
        result.IsSimulated.Should().Be(simulated == true);
        result.DefeatedMonsters.Should().BeEmpty();
    }

    [Fact]
    public async Task Won_RealOpeningCannotBypassPackValidationThroughALegacyReport()
    {
        var run = RunInContact(new Dictionary<Guid, Guid> { [HeroId] = PlayerId });
        var encounter = run.OpenEncounter!;
        var report = Command(run, encounter, Guid.NewGuid(), EncounterOutcome.Won) with
        {
            DefeatedElementIds = [],
        };
        run.MarkEncounterCombatStarted(encounter.Id, report.CombatId, run.StartedAt, true, false);
        Func<Task> act = () => _handler.Handle(report, TestContext.Current.CancellationToken);
        await act.Should().ThrowAsync<EncounterNotFoundException>();
        _published.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VerifiedReport_WithMissingHeroOrUnknownElement_LeavesTheEncounterOpen(
        bool missingHero
    )
    {
        var run = RunInContact(new Dictionary<Guid, Guid> { [HeroId] = PlayerId });
        var encounter = run.OpenEncounter!;
        var report = Command(run, encounter, Guid.NewGuid(), EncounterOutcome.Won) with
        {
            IsSimulated = false,
        };
        report = missingHero
            ? report with
            {
                Heroes = [],
            }
            : report with
            {
                DefeatedElementIds = [Guid.NewGuid()],
            };
        Func<Task> act = () => _handler.Handle(report, TestContext.Current.CancellationToken);
        await act.Should().ThrowAsync<EncounterNotFoundException>();
        run.OpenEncounter.Should().BeSameAs(encounter);
        run.MobsInOrder().Should().OnlyContain(m => m.IsActive);
        _published.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_Lost_LosesTheRun()
    {
        DungeonRun run = RunInContact();

        string status = await _handler.Handle(
            Command(run, run.OpenEncounter!, Guid.NewGuid(), EncounterOutcome.Lost),
            TestContext.Current.CancellationToken
        );

        status.Should().Be("lost");
        run.Status.Should().Be(DungeonRunStatus.Lost);
    }

    [Fact]
    public async Task Handle_Lost_PublishesTheEndOfTheRunForPlayer()
    {
        DungeonRun run = RunInContact(new Dictionary<Guid, Guid> { [HeroId] = PlayerId });

        await _handler.Handle(
            Command(run, run.OpenEncounter!, Guid.NewGuid(), EncounterOutcome.Lost),
            TestContext.Current.CancellationToken
        );

        var published = _published.Single(message =>
            message.RoutingKey == "dungeon.dungeon-run-ended.v1"
        );
        DungeonRunEnded ended = GameEventEnvelope.Parser.ParseFrom(published.Body).DungeonRunEnded;
        ended.GameSessionId.Should().Be(run.GameSessionId.ToString("D"));
        ended.Outcome.Should().Be(RunOutcome.Lost);
        ended
            .Participants.Should()
            .ContainSingle(actor =>
                actor.HeroId == HeroId.ToString("D") && actor.PlayerId == PlayerId.ToString("D")
            );
    }

    [Theory]
    [InlineData(EncounterOutcome.Won)]
    [InlineData(EncounterOutcome.Lost)]
    [InlineData(EncounterOutcome.Fled)]
    public async Task Handle_ReplayedCombat_PublishesOncePerFightIncludingNonVictories(
        EncounterOutcome outcome
    )
    {
        DungeonRun run = RunInContact(new Dictionary<Guid, Guid> { [HeroId] = PlayerId });
        ResolveEncounterCommand command = Command(run, run.OpenEncounter!, Guid.NewGuid(), outcome);

        await _handler.Handle(command, TestContext.Current.CancellationToken);
        await _handler.Handle(command, TestContext.Current.CancellationToken);

        _published.Should().HaveCount(outcome == EncounterOutcome.Lost ? 2 : 1);
        var published = _published.Single(message =>
            message.RoutingKey == "dungeon.combat-resolved.v1"
        );
        var combat = CombatResolved.Parser.ParseFrom(published.Body);
        combat.MessageId.Should().Be(published.MessageId.ToString());
        combat.CombatId.Should().Be(command.CombatId.ToString());
        combat.EncounterId.Should().Be(command.EncounterId.ToString());
        combat.ResolutionSeq.Should().Be(1);
        combat.TimeOrigin.Should().Be("acceptance");
        combat.CombatEndedAt.Should().BeNull();
        combat.Participants.Single().StateKnown.Should().BeTrue();
        combat.RunId.Should().Be(run.Id.ToString());
        combat.GameSessionId.Should().Be(run.GameSessionId.ToString());
        combat.Floor.Should().Be(1);
        combat.DungeonLevel.Should().Be(1);
        combat.OccurredAt.ToDateTimeOffset().Should().Be(DateTimeOffset.UnixEpoch);
        combat.HasWon.Should().BeTrue();
        combat.Won.Should().Be(outcome == EncounterOutcome.Won);
        combat
            .Participants.Should()
            .ContainSingle(hero =>
                hero.PlayerId == PlayerId.ToString()
                && hero.HeroId == HeroId.ToString()
                && hero.KnockedOut == (outcome == EncounterOutcome.Lost)
            );
        combat.PartySize.Should().Be(1);
    }

    [Fact]
    public async Task Handle_OtherHeroInReport_RejectsBeforeResolvingOrPublishing()
    {
        DungeonRun run = RunInContact(new Dictionary<Guid, Guid> { [HeroId] = PlayerId });
        var command = Command(run, run.OpenEncounter!, Guid.NewGuid(), EncounterOutcome.Won) with
        {
            Heroes = [new HeroFinalState(Guid.NewGuid(), 30, 0, false)],
        };

        Func<Task> act = () => _handler.Handle(command, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<EncounterNotFoundException>();
        run.OpenEncounter.Should().NotBeNull();
        _published.Should().BeEmpty();
    }

    [Theory]
    [InlineData(EncounterOutcome.Won)]
    [InlineData(EncounterOutcome.Lost)]
    public async Task Handle_OwnersUnknown_PublishesNothing(EncounterOutcome outcome)
    {
        DungeonRun run = RunInContact();

        await _handler.Handle(
            Command(run, run.OpenEncounter!, Guid.NewGuid(), outcome),
            TestContext.Current.CancellationToken
        );

        _published.Should().BeEmpty();
    }

    [Theory]
    [InlineData(EncounterOutcome.Won, "active")]
    [InlineData(EncounterOutcome.Lost, "lost")]
    public async Task Handle_SameCombatReportedAgain_ReturnsTheSameStatusAndChangesNothing(
        EncounterOutcome outcome,
        string expectedStatus
    )
    {
        DungeonRun run = RunInContact();
        ResolveEncounterCommand command = Command(run, run.OpenEncounter!, Guid.NewGuid(), outcome);
        await _handler.Handle(command, TestContext.Current.CancellationToken);
        int turn = run.Turn;

        string replayed = await _handler.Handle(command, TestContext.Current.CancellationToken);

        replayed.Should().Be(expectedStatus);
        run.Turn.Should().Be(turn);
    }

    [Fact]
    public void Validate_ReportRequiresDistinctFightersAndASurvivorForVictory()
    {
        DungeonRun run = RunInContact();
        var validator = new ResolveEncounterValidator();
        var command = Command(run, run.OpenEncounter!, Guid.NewGuid(), EncounterOutcome.Won);
        var hero = command.Heroes[0];
        validator.Validate(command with { Heroes = [] }).IsValid.Should().BeFalse();
        validator.Validate(command with { Heroes = [hero, hero] }).IsValid.Should().BeFalse();
        validator
            .Validate(command with { Heroes = [hero with { CurrentHp = 0 }] })
            .IsValid.Should()
            .BeFalse();
        validator
            .Validate(command with { Heroes = [hero with { KnockedOut = true }] })
            .IsValid.Should()
            .BeFalse();
    }

    [Fact]
    public async Task Handle_UnknownRun_IsNotFound()
    {
        Guid runId = Guid.NewGuid();
        _repository
            .Setup(repository => repository.GetByIdAsync(runId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((DungeonRun?)null);

        Func<Task> act = () =>
            _handler.Handle(
                new ResolveEncounterCommand(
                    runId,
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    EncounterOutcome.Won,
                    [],
                    []
                ),
                TestContext.Current.CancellationToken
            );

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    private static ResolveEncounterCommand Command(
        DungeonRun run,
        RunEncounter encounter,
        Guid combatId,
        EncounterOutcome outcome
    ) =>
        new(
            run.Id,
            encounter.Id,
            combatId,
            outcome,
            [new HeroFinalState(HeroId, 80, 10, outcome == EncounterOutcome.Lost)],
            outcome == EncounterOutcome.Won ? [.. encounter.MobElementIds] : []
        );

    private DungeonRun RunInContact(IReadOnlyDictionary<Guid, Guid>? playerIdsByHero = null)
    {
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            _dungeon,
            DateTimeOffset.UtcNow,
            playerIdsByHero?.Select(owner => new PartyMember(owner.Value, owner.Key)),
            playerIdsByHero is null ? [HeroId] : null
        );
        run.MoveHero(
            Direction.East,
            _dungeon,
            MobRules.Default,
            new EncounterRules(EncounterMode.Combat, 2, 6)
        );
        _repository
            .Setup(repository => repository.GetByIdAsync(run.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(run);
        return run;
    }
}
