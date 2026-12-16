using Dungeon.Application.Features.DungeonRunUseCase.ExpireDungeonRunReservations;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using FluentAssertions;
using Moq;
using Serilog.Core;

namespace Dungeon.Test.Features.DungeonRunUseCase.ExpireDungeonRunReservations;

public class ExpireDungeonRunReservationsCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IDungeonRunRepository> _repositoryMock = new();
    private readonly Mock<IClock> _clockMock = new();
    private readonly ExpireDungeonRunReservationsCommandHandler _handler;

    public ExpireDungeonRunReservationsCommandHandlerTests()
    {
        _clockMock.SetupGet(clock => clock.UtcNow).Returns(Now);
        _handler = new ExpireDungeonRunReservationsCommandHandler(
            _repositoryMock.Object,
            _clockMock.Object,
            Logger.None
        );
    }

    [Fact]
    public async Task Handle_ExpiredReservations_AbandonsThemAsOfNowInBatches()
    {
        // Arrange
        Guid[] expired = [Guid.NewGuid(), Guid.NewGuid()];
        _repositoryMock
            .Setup(repository =>
                repository.ExpireReservationsAsync(Now, 50, It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(expired);

        // Act
        IReadOnlyList<Guid> result = await _handler.Handle(
            new ExpireDungeonRunReservationsCommand(50),
            TestContext.Current.CancellationToken
        );

        // Assert
        result.Should().Equal(expired);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Handle_BatchWithoutRoom_IsRejectedBeforeTouchingTheRuns(int batchSize)
    {
        // Act
        Func<Task> act = () =>
            _handler.Handle(
                new ExpireDungeonRunReservationsCommand(batchSize),
                TestContext.Current.CancellationToken
            );

        // Assert
        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
        _repositoryMock.VerifyNoOtherCalls();
    }
}
