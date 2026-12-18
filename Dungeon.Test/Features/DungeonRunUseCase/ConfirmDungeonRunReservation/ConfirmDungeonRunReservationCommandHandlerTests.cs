using Dungeon.Application.Features.DungeonRunUseCase.ConfirmDungeonRunReservation;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Moq;
using Serilog.Core;

namespace Dungeon.Test.Features.DungeonRunUseCase.ConfirmDungeonRunReservation;

public class ConfirmDungeonRunReservationCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IDungeonRunRepository> _repositoryMock = new();
    private readonly Mock<IClock> _clockMock = new();
    private readonly List<OutboxMessage> _outbox = [];
    private readonly ConfirmDungeonRunReservationCommandHandler _handler;

    public ConfirmDungeonRunReservationCommandHandlerTests()
    {
        _clockMock.SetupGet(clock => clock.UtcNow).Returns(Now.AddMinutes(1));
        _repositoryMock
            .Setup(repository => repository.AddOutboxMessage(It.IsAny<OutboxMessage>()))
            .Callback<OutboxMessage>(_outbox.Add);
        _handler = new ConfirmDungeonRunReservationCommandHandler(
            _repositoryMock.Object,
            _clockMock.Object,
            Logger.None
        );
    }

    [Fact]
    public async Task Handle_FirstJoinOfAReservedRun_ConfirmsItAndAnnouncesItOnce()
    {
        // Arrange
        DungeonRun run = Stored(reserved: true);

        // Act: the whole party joins, one member after the other.
        await _handler.Handle(
            new ConfirmDungeonRunReservationCommand(run.Id),
            TestContext.Current.CancellationToken
        );
        await _handler.Handle(
            new ConfirmDungeonRunReservationCommand(run.Id),
            TestContext.Current.CancellationToken
        );

        // Assert: the other services learn of the run once, when it is confirmed.
        run.ConfirmedAt.Should().Be(Now.AddMinutes(1));
        _outbox
            .Should()
            .ContainSingle()
            .Which.RoutingKey.Should()
            .Be("dungeon.dungeon-run-started.v1");
    }

    [Fact]
    public async Task Handle_RunNeverReserved_AnnouncesNothing()
    {
        // Arrange: announced at its start already (saga off, or a sandbox run).
        DungeonRun run = Stored(reserved: false);

        // Act
        await _handler.Handle(
            new ConfirmDungeonRunReservationCommand(run.Id),
            TestContext.Current.CancellationToken
        );

        // Assert
        _outbox.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_UnknownRun_IsNotFound()
    {
        // Act
        Func<Task> act = () =>
            _handler.Handle(
                new ConfirmDungeonRunReservationCommand(Guid.NewGuid()),
                TestContext.Current.CancellationToken
            );

        // Assert
        await act.Should().ThrowAsync<KeyNotFoundException>();
        _outbox.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ExpiredReservation_IsRefusedWithoutAnnouncement()
    {
        // Arrange
        DungeonRun run = Stored(reserved: true);
        typeof(DungeonRun)
            .GetProperty(nameof(DungeonRun.Status))!
            .SetValue(run, Dungeon.Domain.Enums.DungeonRunStatus.Abandoned);

        // Act
        Func<Task> act = () =>
            _handler.Handle(
                new ConfirmDungeonRunReservationCommand(run.Id),
                TestContext.Current.CancellationToken
            );

        // Assert
        await act.Should().ThrowAsync<DungeonRunReservationExpiredException>();
        _outbox.Should().BeEmpty();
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
