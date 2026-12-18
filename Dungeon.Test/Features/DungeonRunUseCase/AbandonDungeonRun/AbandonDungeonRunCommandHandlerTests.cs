using Dungeon.Application.Features.DungeonRunUseCase.AbandonDungeonRun;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Moq;

namespace Dungeon.Test.Features.DungeonRunUseCase.AbandonDungeonRun;

public class AbandonDungeonRunCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IDungeonRunRepository> _repositoryMock = new();
    private readonly Mock<IClock> _clockMock = new();
    private readonly List<OutboxMessage> _outbox = [];
    private readonly AbandonDungeonRunCommandHandler _handler;

    public AbandonDungeonRunCommandHandlerTests()
    {
        _clockMock.SetupGet(clock => clock.UtcNow).Returns(Now.AddMinutes(1));
        _repositoryMock
            .Setup(repository => repository.AddOutboxMessage(It.IsAny<OutboxMessage>()))
            .Callback<OutboxMessage>(_outbox.Add);
        _handler = new AbandonDungeonRunCommandHandler(_repositoryMock.Object, _clockMock.Object);
    }

    [Fact]
    public async Task Handle_AnnouncedRun_AbandonsItAndAnnouncesItsEnd()
    {
        // Arrange
        DungeonRun run = Stored(reserved: false);

        // Act
        bool abandoned = await _handler.Handle(
            new AbandonDungeonRunCommand(run.GameSessionId, run.Id),
            TestContext.Current.CancellationToken
        );

        // Assert
        abandoned.Should().BeTrue();
        run.Status.Should().Be(DungeonRunStatus.Abandoned);
        _outbox
            .Should()
            .ContainSingle()
            .Which.RoutingKey.Should()
            .Be("dungeon.dungeon-run-ended.v1");
    }

    [Fact]
    public async Task Handle_ReservedRunNeverConfirmed_AbandonsItWithoutAnnouncingItsEnd()
    {
        // Arrange: run-started never left, so the other services do not know this run.
        DungeonRun run = Stored(reserved: true);

        // Act
        bool abandoned = await _handler.Handle(
            new AbandonDungeonRunCommand(run.GameSessionId, run.Id),
            TestContext.Current.CancellationToken
        );

        // Assert
        abandoned.Should().BeTrue();
        run.Status.Should().Be(DungeonRunStatus.Abandoned);
        _outbox.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ConfirmedReservedRun_AnnouncesItsEnd()
    {
        // Arrange: the party joined, so run-started was announced.
        DungeonRun run = Stored(reserved: true);
        run.ConfirmReservation(Now.AddSeconds(30));

        // Act
        await _handler.Handle(
            new AbandonDungeonRunCommand(run.GameSessionId, run.Id),
            TestContext.Current.CancellationToken
        );

        // Assert
        _outbox
            .Should()
            .ContainSingle()
            .Which.RoutingKey.Should()
            .Be("dungeon.dungeon-run-ended.v1");
    }

    private DungeonRun Stored(bool reserved)
    {
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            DungeonTestData.Generate(DungeonTestData.ReferenceSeed),
            Now,
            [
                new PartyMember(Guid.NewGuid(), Guid.NewGuid()),
                new PartyMember(Guid.NewGuid(), Guid.NewGuid()),
            ]
        );
        if (reserved)
        {
            run.Reserve(Now.AddMinutes(5));
        }

        _repositoryMock
            .Setup(repository => repository.GetByIdAsync(run.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(run);
        return run;
    }
}
