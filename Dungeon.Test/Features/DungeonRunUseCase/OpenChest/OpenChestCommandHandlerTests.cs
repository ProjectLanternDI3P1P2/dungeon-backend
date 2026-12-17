using Dungeon.Application.Features.DungeonRunUseCase.OpenChest;
using Dungeon.Application.Messaging;
using Dungeon.Application.Models;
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
using Moq;

namespace Dungeon.Test.Features.DungeonRunUseCase.OpenChest;

public sealed class OpenChestCommandHandlerTests
{
    private readonly Mock<IDungeonRunRepository> _dungeonRunRepositoryMock = new();
    private readonly Mock<IMessagePublisher> _messagePublisherMock = new();
    private readonly Mock<IRewardClient> _rewardClientMock = new();
    private readonly Mock<IPlayerIdentityClient> _identity = new();
    private readonly Mock<IClock> _clockMock = new();
    private readonly GeneratedDungeon _dungeon = DungeonTestData.Generate(
        DungeonTestData.ReferenceSeed
    );
    private readonly DungeonRun _run;
    private readonly DungeonElement _chest;
    private readonly OpenChestCommandHandler _handler;

    public OpenChestCommandHandlerTests()
    {
        _run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), _dungeon, DateTimeOffset.UtcNow);
        _chest = _dungeon.Floors[0].Elements.Single(element => element.Type == ElementType.Item);
        _dungeonRunRepositoryMock
            .Setup(repository => repository.GetByIdAsync(_run.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_run);
        _dungeonRunRepositoryMock
            .Setup(repository =>
                repository.TryRegisterCommandAsync(
                    It.IsAny<DungeonCommandReceipt>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(true);
        _clockMock
            .SetupGet(clock => clock.UtcNow)
            .Returns(DateTimeOffset.Parse("2026-10-19T12:00:00Z"));
        _messagePublisherMock
            .Setup(publisher =>
                publisher.PublishAsync(It.IsAny<MessageEnvelope>(), It.IsAny<CancellationToken>())
            )
            .Returns(Task.CompletedTask);
        _rewardClientMock
            .Setup(client =>
                client.GenerateChestLootAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<Guid>(),
                    It.IsAny<Guid>(),
                    It.IsAny<int>(),
                    It.IsAny<string>(),
                    It.IsAny<Guid?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(
                new ChestLoot(
                    Guid.NewGuid(),
                    _run.Id,
                    Guid.NewGuid(),
                    1,
                    "NORMAL",
                    false,
                    [new ChestLootItem(Guid.NewGuid(), "Key", "COMMON", 1)]
                )
            );

        _handler = new OpenChestCommandHandler(
            _dungeonRunRepositoryMock.Object,
            new GeneratingDungeonProvider(),
            _clockMock.Object,
            _messagePublisherMock.Object,
            _rewardClientMock.Object,
            _identity.Object
        );
    }

    [Fact]
    public async Task Handle_HeroStandingOnChest_OpensItAndEmitsOneRewardCause()
    {
        WalkTo(_chest.Position);
        int turn = _run.Turn;

        ChestLoot result = await _handler.Handle(
            new OpenChestCommand(_run.Id, _chest.Id),
            TestContext.Current.CancellationToken
        );

        _run.OpenedChests.Should()
            .ContainSingle(opened => opened.Floor == 0 && opened.ElementId == _chest.Id);
        _run.Turn.Should().Be(turn + 1);
        result.Items.Should().ContainSingle();
        _rewardClientMock.Verify(
            client =>
                client.GenerateChestLootAsync(
                    ChestRewardCause.For(_run.Id, 0, _chest.Id),
                    _run.Id,
                    _chest.Id,
                    1,
                    "NORMAL",
                    null,
                    It.IsAny<CancellationToken>()
                ),
            Times.Once
        );
        _messagePublisherMock.Verify(
            publisher =>
                publisher.PublishAsync(
                    It.Is<MessageEnvelope>(message => message.Type == "dungeon.chest.opened"),
                    It.IsAny<CancellationToken>()
                ),
            Times.Once
        );
    }

    [Fact]
    public async Task Handle_HeroNotOnChest_RefusesAndDoesNotEmit()
    {
        Func<Task> act = () =>
            _handler.Handle(
                new OpenChestCommand(_run.Id, _chest.Id),
                TestContext.Current.CancellationToken
            );

        await act.Should().ThrowAsync<ChestNotInReachException>();
        _run.OpenedChests.Should().BeEmpty();
        _rewardClientMock.Verify(
            client =>
                client.GenerateChestLootAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<Guid>(),
                    It.IsAny<Guid>(),
                    It.IsAny<int>(),
                    It.IsAny<string>(),
                    It.IsAny<Guid?>(),
                    It.IsAny<CancellationToken>()
                ),
            Times.Never
        );
        _messagePublisherMock.Verify(
            publisher =>
                publisher.PublishAsync(It.IsAny<MessageEnvelope>(), It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    [Fact]
    public async Task Handle_HeroNextToChest_OpensIt()
    {
        Position adjacent = _chest.Position.Step(Direction.West);
        if (!_dungeon.Floors[0].IsWalkable(adjacent))
        {
            adjacent = _chest.Position.Step(Direction.East);
        }

        WalkTo(adjacent);

        await _handler.Handle(
            new OpenChestCommand(_run.Id, _chest.Id),
            TestContext.Current.CancellationToken
        );

        _run.OpenedChests.Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_HeroDiagonallyNextToChest_OpensIt()
    {
        Position diagonal = new(_chest.Position.X - 1, _chest.Position.Y - 1);
        Position[] candidates =
        [
            diagonal,
            diagonal with
            {
                X = _chest.Position.X + 1,
            },
            diagonal with
            {
                Y = _chest.Position.Y + 1,
            },
            new(_chest.Position.X + 1, _chest.Position.Y + 1),
        ];
        Position reachable = candidates.First(position =>
            _dungeon.Floors[0].IsWalkable(position)
            && DungeonTestData.FindPath(_dungeon.Floors[0], _run.HeroPosition, position) is not null
        );
        WalkTo(reachable);

        await _handler.Handle(
            new OpenChestCommand(_run.Id, _chest.Id),
            TestContext.Current.CancellationToken
        );

        _run.OpenedChests.Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_ChestAlreadyOpened_IsRefusedWithoutAskingRewardsAgain()
    {
        // Arrange (AC-5.3)
        WalkTo(_chest.Position);
        await _handler.Handle(
            new OpenChestCommand(_run.Id, _chest.Id),
            TestContext.Current.CancellationToken
        );
        int turn = _run.Turn;

        // Act
        Func<Task> act = () =>
            _handler.Handle(
                new OpenChestCommand(_run.Id, _chest.Id, Guid.NewGuid()),
                TestContext.Current.CancellationToken
            );

        // Assert
        await act.Should().ThrowAsync<ChestAlreadyOpenedException>();
        _run.OpenedChests.Should().ContainSingle();
        _run.Turn.Should().Be(turn);
        VerifyRewardsCalled(Times.Once());
        _messagePublisherMock.Verify(
            publisher =>
                publisher.PublishAsync(It.IsAny<MessageEnvelope>(), It.IsAny<CancellationToken>()),
            Times.Once
        );
    }

    [Fact]
    public async Task Handle_TwoOpenings_AreSerializedOnTheRunBeforeItIsRead()
    {
        // Arrange (AC-5.2): the lock comes before the read, so the second opener sees the first.
        WalkTo(_chest.Position);
        List<string> calls = [];
        _dungeonRunRepositoryMock
            .Setup(repository => repository.LockRunAsync(_run.Id, It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("lock"))
            .Returns(Task.CompletedTask);
        _dungeonRunRepositoryMock
            .Setup(repository => repository.GetByIdAsync(_run.Id, It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("read"))
            .ReturnsAsync(_run);

        // Act
        await _handler.Handle(
            new OpenChestCommand(_run.Id, _chest.Id),
            TestContext.Current.CancellationToken
        );

        // Assert
        calls.Should().Equal("lock", "read");
    }

    [Fact]
    public async Task Handle_RewardsUnavailable_FailsAndARetrySendsTheSameCauseKey()
    {
        // Arrange (AC-5.4)
        WalkTo(_chest.Position);
        List<Guid> causes = [];
        _rewardClientMock
            .Setup(client =>
                client.GenerateChestLootAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<Guid>(),
                    It.IsAny<Guid>(),
                    It.IsAny<int>(),
                    It.IsAny<string>(),
                    It.IsAny<Guid?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Callback(
                (Guid cause, Guid _, Guid _, int _, string _, Guid? _, CancellationToken _) =>
                    causes.Add(cause)
            )
            .ThrowsAsync(new RewardsUnavailableException("Rewards is down."));

        // Act: the transaction rolls the attempt back, the retry runs on a fresh run.
        Func<Task> attempt = () =>
            _handler.Handle(
                new OpenChestCommand(_run.Id, _chest.Id, Guid.NewGuid()),
                TestContext.Current.CancellationToken
            );
        await attempt.Should().ThrowAsync<RewardsUnavailableException>();
        DungeonRun fresh = DungeonRun.Start(
            _run.Id,
            _run.GameSessionId,
            _dungeon,
            DateTimeOffset.UtcNow
        );
        WalkTo(fresh, _chest.Position);
        _dungeonRunRepositoryMock
            .Setup(repository => repository.GetByIdAsync(_run.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(fresh);
        await attempt.Should().ThrowAsync<RewardsUnavailableException>();

        // Assert: same key each time, distinct from another run on the same seed, no event.
        causes.Should().HaveCount(2);
        causes.Distinct().Should().ContainSingle();
        causes[0].Should().NotBe(ChestRewardCause.For(Guid.NewGuid(), 0, _chest.Id));
        _messagePublisherMock.Verify(
            publisher =>
                publisher.PublishAsync(It.IsAny<MessageEnvelope>(), It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    [Fact]
    public async Task Handle_ReplayOfAnAcceptedCommand_ReturnsTheLootWithoutOpeningAgain()
    {
        // Arrange: the first answer was lost, the client sends the same command again.
        WalkTo(_chest.Position);
        Guid commandId = Guid.NewGuid();
        _dungeonRunRepositoryMock
            .SetupSequence(repository =>
                repository.TryRegisterCommandAsync(
                    It.IsAny<DungeonCommandReceipt>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(true)
            .ReturnsAsync(false);
        OpenChestCommand command = new(_run.Id, _chest.Id, commandId);
        await _handler.Handle(command, TestContext.Current.CancellationToken);
        int turn = _run.Turn;

        // Act
        ChestLoot replayed = await _handler.Handle(command, TestContext.Current.CancellationToken);

        // Assert
        replayed.Items.Should().ContainSingle();
        _run.Turn.Should().Be(turn);
        _rewardClientMock.Verify(
            client =>
                client.GenerateChestLootAsync(
                    ChestRewardCause.For(_run.Id, 0, _chest.Id),
                    _run.Id,
                    _chest.Id,
                    1,
                    "NORMAL",
                    null,
                    It.IsAny<CancellationToken>()
                ),
            Times.Exactly(2)
        );
        _messagePublisherMock.Verify(
            publisher =>
                publisher.PublishAsync(It.IsAny<MessageEnvelope>(), It.IsAny<CancellationToken>()),
            Times.Once
        );
    }

    [Fact]
    public void ChestRewardCause_IsAStableVersion5Uuid()
    {
        Guid runId = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        Guid chestId = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7");

        Guid cause = ChestRewardCause.For(runId, 2, chestId);

        cause.Should().Be(ChestRewardCause.For(runId, 2, chestId));
        cause.Should().NotBe(ChestRewardCause.For(runId, 3, chestId));
        cause.Version.Should().Be(5);
    }

    [Fact]
    public async Task Handle_SecondParticipant_OpensForTheirHeroAndCannotTakeAnotherPlayersLoot()
    {
        Guid player = Guid.NewGuid();
        Guid hero = Guid.NewGuid();
        Guid leaderHero = Guid.NewGuid();
        DungeonRun party = PartyRun(player, hero, leaderHero);
        WalkTo(party, _chest.Position);
        _identity
            .Setup(x => x.ResolvePlayerIdAsync("second", It.IsAny<CancellationToken>()))
            .ReturnsAsync(player);
        _dungeonRunRepositoryMock
            .SetupSequence(repository =>
                repository.TryRegisterCommandAsync(
                    It.IsAny<DungeonCommandReceipt>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(true)
            .ReturnsAsync(false);
        var command = new OpenChestCommand(party.Id, _chest.Id, Guid.NewGuid(), "second");
        var generate = _rewardClientMock.Setup(x =>
            x.GenerateChestLootAsync(
                ChestRewardCause.For(party.Id, 0, _chest.Id),
                party.Id,
                _chest.Id,
                1,
                "NORMAL",
                hero,
                It.IsAny<CancellationToken>()
            )
        );
        var loot = new ChestLoot(Guid.NewGuid(), party.Id, _chest.Id, 1, "NORMAL", false, [], hero);
        generate.ReturnsAsync(loot);

        var own = await _handler.Handle(command, TestContext.Current.CancellationToken);
        own.OpenerHeroId.Should().Be(hero);

        // The replay of the same command: Rewards says the loot went to another hero.
        generate.ReturnsAsync(loot with { OpenerHeroId = leaderHero, AlreadyGenerated = true });
        var reserved = await _handler.Handle(command, TestContext.Current.CancellationToken);
        reserved.OpenerHeroId.Should().BeNull();
        reserved.ReservedForAnotherHero.Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("outsider")]
    public async Task Handle_NonParticipant_CannotOpenAChest(string? subject)
    {
        DungeonRun party = PartyRun(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        _identity
            .Setup(x => x.ResolvePlayerIdAsync("outsider", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        Func<Task> open = () =>
            _handler.Handle(
                new OpenChestCommand(party.Id, _chest.Id, ExternalUserId: subject),
                TestContext.Current.CancellationToken
            );
        await open.Should().ThrowAsync<NotRunParticipantException>();
        party.OpenedChests.Should().BeEmpty();
        _rewardClientMock.VerifyNoOtherCalls();
    }

    private DungeonRun PartyRun(Guid player, Guid hero, Guid leaderHero)
    {
        var party = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            _dungeon,
            DateTimeOffset.UtcNow,
            [new PartyMember(Guid.NewGuid(), leaderHero), new PartyMember(player, hero)]
        );
        _dungeonRunRepositoryMock
            .Setup(x => x.GetByIdAsync(party.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(party);
        return party;
    }

    private void VerifyRewardsCalled(Times times) =>
        _rewardClientMock.Verify(
            client =>
                client.GenerateChestLootAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<Guid>(),
                    It.IsAny<Guid>(),
                    It.IsAny<int>(),
                    It.IsAny<string>(),
                    It.IsAny<Guid?>(),
                    It.IsAny<CancellationToken>()
                ),
            times
        );

    private void WalkTo(Position target) => WalkTo(_run, target);

    private void WalkTo(DungeonRun run, Position target)
    {
        DungeonFloor floor = _dungeon.Floors[run.CurrentFloor];
        foreach (Direction direction in DungeonTestData.FindPath(floor, run.HeroPosition, target)!)
        {
            run.MoveHero(direction, _dungeon, MobRules.Default);
        }
    }
}
