using Dungeon.Application.Features.DungeonRunUseCase.CreateDungeonRun;
using Dungeon.Application.Models;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Moq;

namespace Dungeon.Test.Features.DungeonRunUseCase.CreateDungeonRun;

public class CreateDungeonRunCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 28, 12, 0, 0, TimeSpan.Zero);
    private static readonly RunReservationPolicy Reservation = new(true, TimeSpan.FromMinutes(5));

    private readonly Mock<IDungeonRunRepository> _dungeonRunRepositoryMock = new();
    private readonly Mock<ISeedGenerator> _seedGeneratorMock = new();
    private readonly Mock<IClock> _clockMock = new();
    private readonly CreateDungeonRunCommandHandler _handler;
    private DungeonRun? _storedRun;

    public CreateDungeonRunCommandHandlerTests()
    {
        _clockMock.Setup(clock => clock.UtcNow).Returns(Now);
        _dungeonRunRepositoryMock
            .Setup(repository =>
                repository.AddAsync(It.IsAny<DungeonRun>(), It.IsAny<CancellationToken>())
            )
            .Callback<DungeonRun, CancellationToken>((run, _) => _storedRun = run)
            .Returns(Task.CompletedTask);
        // No hero is in an active run unless a test says otherwise.
        _dungeonRunRepositoryMock
            .Setup(repository =>
                repository.FindHeroesInActiveRunAsync(
                    It.IsAny<IReadOnlyCollection<Guid>>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync([]);

        _seedGeneratorMock
            .Setup(generator => generator.NewSeed())
            .Returns(DungeonTestData.ReferenceSeed);
        _handler = Handler(RunReservationPolicy.Disabled);
    }

    private CreateDungeonRunCommandHandler Handler(RunReservationPolicy policy) =>
        new(
            _dungeonRunRepositoryMock.Object,
            new GeneratingDungeonProvider(),
            _seedGeneratorMock.Object,
            DungeonSettings.Default,
            policy,
            _clockMock.Object
        );

    [Fact]
    public async Task Handle_PartyWithReservation_ReservesTheRunAndAnnouncesItNotYet()
    {
        // Arrange: the saga is on; Player has not committed its session yet.
        CreateDungeonRunCommand command = PartyCommand([Guid.NewGuid(), Guid.NewGuid()]);

        // Act
        await Handler(Reservation).Handle(command, TestContext.Current.CancellationToken);

        // Assert: heroes locked until the deadline, nothing told to the other services.
        _storedRun!.ReservedUntil.Should().Be(Now.AddMinutes(5));
        _storedRun.IsAwaitingConfirmation.Should().BeTrue();
        _dungeonRunRepositoryMock.Verify(
            repository => repository.AddOutboxMessage(It.IsAny<OutboxMessage>()),
            Times.Never
        );
    }

    [Fact]
    public async Task Handle_PartyWithoutReservation_AnnouncesTheRunAtOnce()
    {
        // Act: the rollback switch restores the behaviour before the saga.
        await _handler.Handle(
            PartyCommand([Guid.NewGuid()]),
            TestContext.Current.CancellationToken
        );

        // Assert
        _storedRun!.ReservedUntil.Should().BeNull();
        _dungeonRunRepositoryMock.Verify(
            repository =>
                repository.AddOutboxMessage(
                    It.Is<OutboxMessage>(message =>
                        message.RoutingKey == "dungeon.dungeon-run-started.v1"
                    )
                ),
            Times.Once
        );
    }

    [Fact]
    public async Task Handle_SandboxRunWithReservation_IsNeverReserved()
    {
        // Act: no party joins a sandbox run, so nothing would ever confirm it.
        await Handler(Reservation)
            .Handle(
                new CreateDungeonRunCommand(Guid.NewGuid(), Guid.NewGuid(), null),
                TestContext.Current.CancellationToken
            );

        // Assert
        _storedRun!.ReservedUntil.Should().BeNull();
        _storedRun.IsAwaitingConfirmation.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_RetryOfAnExpiredReservation_IsRefusedSoPlayerCommitsNothing()
    {
        // Arrange: Player retries with the same key after the party was released.
        DungeonRun expired = ExpiredReservation();
        _dungeonRunRepositoryMock
            .Setup(repository => repository.GetByIdAsync(expired.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expired);

        // Act
        Func<Task> act = () =>
            Handler(Reservation)
                .Handle(
                    PartyCommand([Guid.NewGuid()], expired.Id, expired.GameSessionId),
                    TestContext.Current.CancellationToken
                );

        // Assert
        await act.Should().ThrowAsync<DungeonRunReservationExpiredException>();
        _storedRun.Should().BeNull();
    }

    [Fact]
    public async Task Handle_SessionWhoseReservationExpired_GetsANewRun()
    {
        // Arrange: the lobby is started again, under a new key, once the first run expired.
        DungeonRun expired = ExpiredReservation();
        _dungeonRunRepositoryMock
            .Setup(repository =>
                repository.FindByGameSessionIdAsync(
                    expired.GameSessionId,
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(expired);
        CreateDungeonRunCommand command = PartyCommand(
            [Guid.NewGuid()],
            gameSessionId: expired.GameSessionId
        );

        // Act
        await Handler(Reservation).Handle(command, TestContext.Current.CancellationToken);

        // Assert
        _storedRun!.Id.Should().Be(command.RunId);
        _storedRun.IsAwaitingConfirmation.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_NewExploration_StoresARunOnAFreshSeed()
    {
        // Arrange
        Seed freshSeed = DungeonTestData.ReferenceSeed;
        _seedGeneratorMock.Setup(generator => generator.NewSeed()).Returns(freshSeed);
        var command = new CreateDungeonRunCommand(Guid.NewGuid(), Guid.NewGuid(), null);

        // Act
        await _handler.Handle(command, TestContext.Current.CancellationToken);

        // Assert
        _storedRun.Should().NotBeNull();
        _storedRun!.Id.Should().Be(command.RunId);
        _storedRun.GameSessionId.Should().Be(command.GameSessionId);
        _storedRun.Seed.Should().Be(freshSeed);
        _storedRun.RoomCount.Should().Be(40);
        _storedRun.StartedAt.Should().Be(Now);
        _storedRun.HeroPosition.Should().Be(DungeonTestData.Generate(freshSeed).Floors[0].Entrance);
    }

    [Fact]
    public async Task Handle_DrawnSeedAlreadyUsed_DrawsAnotherOne()
    {
        // Arrange
        Seed usedSeed = new(1);
        Seed freshSeed = new(2);
        _seedGeneratorMock
            .SetupSequence(generator => generator.NewSeed())
            .Returns(usedSeed)
            .Returns(freshSeed);
        _dungeonRunRepositoryMock
            .Setup(repository =>
                repository.FindLatestBySeedAsync(usedSeed, It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(StartRun(usedSeed, DungeonSettings.Default));

        // Act
        await _handler.Handle(
            new CreateDungeonRunCommand(Guid.NewGuid(), Guid.NewGuid(), null),
            TestContext.Current.CancellationToken
        );

        // Assert
        _storedRun!.Seed.Should().Be(freshSeed);
    }

    [Fact]
    public async Task Handle_ReplayedSeed_ReusesTheSettingsOfTheOriginalRun()
    {
        // Arrange
        DungeonSettings originalSettings = new(40, 2);
        _dungeonRunRepositoryMock
            .Setup(repository =>
                repository.FindLatestBySeedAsync(
                    DungeonTestData.ReferenceSeed,
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(StartRun(DungeonTestData.ReferenceSeed, originalSettings));
        var command = new CreateDungeonRunCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            DungeonTestData.ReferenceSeed.ToString()
        );

        // Act
        await _handler.Handle(command, TestContext.Current.CancellationToken);

        // Assert
        _storedRun!.Seed.Should().Be(DungeonTestData.ReferenceSeed);
        _storedRun.Settings.Should().Be(originalSettings);
        _seedGeneratorMock.Verify(generator => generator.NewSeed(), Times.Never);
    }

    [Fact]
    public async Task Handle_AttributedRun_CannotReplayAShortenedDungeon()
    {
        Guid hero = Guid.NewGuid();
        _dungeonRunRepositoryMock
            .Setup(repository =>
                repository.FindLatestBySeedAsync(
                    DungeonTestData.ReferenceSeed,
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(StartRun(DungeonTestData.ReferenceSeed, new DungeonSettings(40, 2)));
        var command = new CreateDungeonRunCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            DungeonTestData.ReferenceSeed.ToString(),
            [new PartyMember(Guid.NewGuid(), hero)],
            DungeonLevel: 5
        );

        Func<Task> act = () => _handler.Handle(command, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<FluentValidation.ValidationException>();
        _storedRun.Should().BeNull();
    }

    [Fact]
    public async Task Handle_SameRequestRetried_IsIdempotent()
    {
        // Arrange
        DungeonRun existing = StartRun(DungeonTestData.ReferenceSeed, DungeonSettings.Default);
        _dungeonRunRepositoryMock
            .Setup(repository =>
                repository.GetByIdAsync(existing.Id, It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(existing);

        // Act
        await _handler.Handle(
            new CreateDungeonRunCommand(existing.Id, existing.GameSessionId, null),
            TestContext.Current.CancellationToken
        );

        // Assert
        _dungeonRunRepositoryMock.Verify(
            repository =>
                repository.AddAsync(It.IsAny<DungeonRun>(), It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    [Fact]
    public async Task Handle_SessionAlreadyHasARun_StartsNoOtherRun()
    {
        // Arrange: Player starts the session again under another idempotency key.
        DungeonRun existing = StartRun(DungeonTestData.ReferenceSeed, DungeonSettings.Default);
        _dungeonRunRepositoryMock
            .Setup(repository =>
                repository.FindByGameSessionIdAsync(
                    existing.GameSessionId,
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(existing);

        // Act
        await _handler.Handle(
            new CreateDungeonRunCommand(Guid.NewGuid(), existing.GameSessionId, null),
            TestContext.Current.CancellationToken
        );

        // Assert
        _dungeonRunRepositoryMock.Verify(
            repository =>
                repository.AddAsync(It.IsAny<DungeonRun>(), It.IsAny<CancellationToken>()),
            Times.Never
        );
        _seedGeneratorMock.Verify(generator => generator.NewSeed(), Times.Never);
    }

    [Fact]
    public async Task Handle_RunIdTakenByAnotherSession_ThrowsConflict()
    {
        // Arrange
        DungeonRun existing = StartRun(DungeonTestData.ReferenceSeed, DungeonSettings.Default);
        _dungeonRunRepositoryMock
            .Setup(repository =>
                repository.GetByIdAsync(existing.Id, It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(existing);

        // Act
        Func<Task> act = async () =>
            await _handler.Handle(
                new CreateDungeonRunCommand(existing.Id, Guid.NewGuid(), null),
                TestContext.Current.CancellationToken
            );

        // Assert
        await act.Should().ThrowAsync<DungeonRunAlreadyExistsException>();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task Handle_PartyOfTheCreator_StoresOneRunWithTheWholeParty(int partySize)
    {
        // Arrange (AC-1.1): solo or a multiplayer party.
        _seedGeneratorMock
            .Setup(generator => generator.NewSeed())
            .Returns(DungeonTestData.ReferenceSeed);
        List<Guid> party = [.. Enumerable.Range(0, partySize).Select(_ => Guid.NewGuid())];
        CreateDungeonRunCommand command = PartyCommand(party);

        // Act
        await _handler.Handle(command, TestContext.Current.CancellationToken);

        // Assert
        _storedRun!.Id.Should().Be(command.RunId);
        _storedRun.HeroIds.Should().Equal(party);
        _storedRun.Participants.Select(participant => participant.HeroId).Should().Equal(party);
        _dungeonRunRepositoryMock.Verify(
            repository =>
                repository.AddAsync(It.IsAny<DungeonRun>(), It.IsAny<CancellationToken>()),
            Times.Once
        );
    }

    [Fact]
    public async Task Handle_CommandReplayedWithAnotherParty_KeepsTheLockedRoster()
    {
        // Arrange (AC-1.2, AC-1.4): the run exists; the replay tries to change its heroes.
        List<Guid> party = [Guid.NewGuid(), Guid.NewGuid()];
        DungeonRun existing = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            DungeonTestData.Generate(DungeonTestData.ReferenceSeed),
            Now,
            party.Select(heroId => new PartyMember(Guid.NewGuid(), heroId))
        );
        _dungeonRunRepositoryMock
            .Setup(repository =>
                repository.GetByIdAsync(existing.Id, It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(existing);

        // Act
        await _handler.Handle(
            PartyCommand([Guid.NewGuid()], existing.Id, existing.GameSessionId),
            TestContext.Current.CancellationToken
        );

        // Assert
        existing.HeroIds.Should().Equal(party);
        _dungeonRunRepositoryMock.Verify(
            repository =>
                repository.AddAsync(It.IsAny<DungeonRun>(), It.IsAny<CancellationToken>()),
            Times.Never
        );
        _dungeonRunRepositoryMock.Verify(
            repository =>
                repository.FindHeroesInActiveRunAsync(
                    It.IsAny<IReadOnlyCollection<Guid>>(),
                    It.IsAny<CancellationToken>()
                ),
            Times.Never
        );
    }

    [Fact]
    public async Task Handle_HeroAlreadyInAnActiveRun_IsRejectedWithoutARun()
    {
        // Arrange (AC-1.5)
        Guid busyHero = Guid.NewGuid();
        _dungeonRunRepositoryMock
            .Setup(repository =>
                repository.FindHeroesInActiveRunAsync(
                    It.IsAny<IReadOnlyCollection<Guid>>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync([busyHero]);

        // Act
        Func<Task> act = () =>
            _handler.Handle(
                PartyCommand([busyHero, Guid.NewGuid()]),
                TestContext.Current.CancellationToken
            );

        // Assert
        (await act.Should().ThrowAsync<HeroAlreadyInActiveRunException>())
            .Which.Message.Should()
            .Contain(busyHero.ToString());
        _storedRun.Should().BeNull();
    }

    [Fact]
    public async Task Handle_RequestNotFromTheSessionCreator_IsRejectedWithoutARun()
    {
        // Arrange (AC-1.6)
        CreateDungeonRunCommand command = PartyCommand([Guid.NewGuid(), Guid.NewGuid()]) with
        {
            RequestedByPlayerId = Guid.NewGuid(),
        };

        // Act
        Func<Task> act = () => _handler.Handle(command, TestContext.Current.CancellationToken);

        // Assert
        await act.Should().ThrowAsync<NotSessionCreatorException>();
        _storedRun.Should().BeNull();
        _dungeonRunRepositoryMock.Verify(
            repository => repository.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    [Fact]
    public async Task Handle_SandboxHeroes_FightWithoutBeingLockedInTheRun()
    {
        // Arrange: the development launcher names heroes but no player.
        _seedGeneratorMock
            .Setup(generator => generator.NewSeed())
            .Returns(DungeonTestData.ReferenceSeed);
        Guid heroId = Guid.NewGuid();

        // Act
        await _handler.Handle(
            new CreateDungeonRunCommand(
                Guid.NewGuid(),
                Guid.NewGuid(),
                null,
                SandboxHeroIds: [heroId]
            ),
            TestContext.Current.CancellationToken
        );

        // Assert
        _storedRun!.Participants.Select(participant => participant.HeroId).Should().Equal(heroId);
        _storedRun.HasRoster.Should().BeFalse();
        _dungeonRunRepositoryMock.Verify(
            repository =>
                repository.FindHeroesInActiveRunAsync(
                    It.IsAny<IReadOnlyCollection<Guid>>(),
                    It.IsAny<CancellationToken>()
                ),
            Times.Never
        );
    }

    private static CreateDungeonRunCommand PartyCommand(
        IReadOnlyList<Guid> heroIds,
        Guid? runId = null,
        Guid? gameSessionId = null
    )
    {
        Guid creator = Guid.NewGuid();
        return new CreateDungeonRunCommand(
            runId ?? Guid.NewGuid(),
            gameSessionId ?? Guid.NewGuid(),
            null,
            [.. heroIds.Select(heroId => new PartyMember(Guid.NewGuid(), heroId))],
            creator,
            creator
        );
    }

    /// <summary>A reserved run the sweep abandoned, as PostgreSQL leaves it.</summary>
    private static DungeonRun ExpiredReservation()
    {
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            DungeonTestData.Generate(DungeonTestData.ReferenceSeed),
            Now.AddMinutes(-10),
            [new PartyMember(Guid.NewGuid(), Guid.NewGuid())],
            reservedUntil: Now.AddMinutes(-5)
        );
        typeof(DungeonRun)
            .GetProperty(nameof(DungeonRun.Status))!
            .SetValue(run, DungeonRunStatus.Abandoned);
        return run;
    }

    private static DungeonRun StartRun(Seed seed, DungeonSettings settings)
    {
        return DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            DungeonTestData.Generate(seed, settings),
            Now
        );
    }
}
