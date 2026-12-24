using Dungeon.Application.Features.DungeonRunUseCase.RefillRunFlasks;
using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using Moq;

namespace Dungeon.Test.Features.DungeonRunUseCase.RefillRunFlasks;

public sealed class RefillRunFlasksCommandHandlerTests
{
    private static readonly Guid PlayerId = Guid.NewGuid();
    private static readonly Guid HeroId = Guid.NewGuid();

    private readonly Mock<IDungeonRunRepository> _repository = new();
    private readonly Mock<IHeroAppearanceClient> _appearances = new();
    private readonly Mock<IRewardClient> _rewards = new();
    private readonly RefillRunFlasksCommandHandler _handler;

    public RefillRunFlasksCommandHandlerTests()
    {
        _appearances
            .Setup(x => x.GetAppearanceAsync(HeroId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HeroAppearance(1, "short", null, "mage"));
        _handler = new RefillRunFlasksCommandHandler(
            _repository.Object,
            _appearances.Object,
            _rewards.Object
        );
    }

    [Fact]
    public async Task Handle_PlayerEntersItsRun_RefillsTheFlasksOfItsHeroByClass()
    {
        // Arrange
        DungeonRun run = PartyRun();

        // Act
        await _handler.Handle(
            new RefillRunFlasksCommand(run.Id, PlayerId),
            TestContext.Current.CancellationToken
        );

        // Assert
        _rewards.Verify(
            x =>
                x.RefillRunFlasksAsync(
                    HeroId,
                    run.Id,
                    "mage",
                    PlayerId,
                    It.IsAny<CancellationToken>()
                ),
            Times.Once
        );
    }

    [Fact]
    public async Task Handle_NoHeroOfThePlayer_RunOverOrUnknownClass_RefillsNothing()
    {
        // Arrange
        DungeonRun other = PartyRun();
        DungeonRun over = PartyRun();
        over.Abandon();
        DungeonRun unknownClass = PartyRun();
        _appearances
            .Setup(x => x.GetAppearanceAsync(HeroId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((HeroAppearance?)null);

        // Act
        await _handler.Handle(
            new RefillRunFlasksCommand(other.Id, Guid.NewGuid()),
            TestContext.Current.CancellationToken
        );
        await _handler.Handle(
            new RefillRunFlasksCommand(over.Id, PlayerId),
            TestContext.Current.CancellationToken
        );
        await _handler.Handle(
            new RefillRunFlasksCommand(unknownClass.Id, PlayerId),
            TestContext.Current.CancellationToken
        );
        await _handler.Handle(
            new RefillRunFlasksCommand(Guid.NewGuid(), PlayerId),
            TestContext.Current.CancellationToken
        );

        // Assert
        _rewards.VerifyNoOtherCalls();
    }

    private DungeonRun PartyRun()
    {
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            DungeonTestData.Arena(["####", "#H.#", "####"], new RoomBounds(1, 1, 2, 1)),
            DateTimeOffset.UtcNow,
            [new PartyMember(PlayerId, HeroId)]
        );
        _repository
            .Setup(x => x.GetByIdAsync(run.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(run);
        return run;
    }
}
