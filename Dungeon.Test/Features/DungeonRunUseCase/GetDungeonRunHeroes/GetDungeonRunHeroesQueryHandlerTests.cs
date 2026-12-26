using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunHeroes;
using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Moq;

namespace Dungeon.Test.Features.DungeonRunUseCase.GetDungeonRunHeroes;

public class GetDungeonRunHeroesQueryHandlerTests
{
    private readonly Mock<IDungeonRunRepository> _repositoryMock = new();
    private readonly Mock<IHeroAppearanceClient> _appearanceClientMock = new();
    private readonly GetDungeonRunHeroesQueryHandler _handler;

    public GetDungeonRunHeroesQueryHandlerTests()
    {
        _handler = new GetDungeonRunHeroesQueryHandler(
            _repositoryMock.Object,
            _appearanceClientMock.Object
        );
    }

    [Fact]
    public async Task Handle_HeroWithAChosenAppearance_ReturnsThatAppearance()
    {
        // Arrange
        Guid heroId = Guid.NewGuid();
        DungeonRun run = StoredRun(heroId);
        HeroAppearance chosen = new(4, "dap1", 7);
        _appearanceClientMock
            .Setup(client => client.GetAppearanceAsync(heroId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(chosen);

        // Act
        GetDungeonRunHeroesResult result = await _handler.Handle(
            new GetDungeonRunHeroesQuery(run.Id),
            TestContext.Current.CancellationToken
        );

        // Assert
        result.RunId.Should().Be(run.Id);
        result.Heroes.Should().Equal(new RunHeroResult(heroId, chosen, false));
    }

    [Fact]
    public async Task Handle_Party_ReturnsEachHeroesOwnEquipment()
    {
        Guid equipped = Guid.NewGuid();
        Guid empty = Guid.NewGuid();
        DungeonRun run = StoredRun([equipped, empty]);
        var sword = new HeroEquipmentItem("SWORD", "Moonblade", "RARE");
        var equipment = new Mock<IHeroEquipmentClient>();
        equipment
            .Setup(client => client.GetEquipmentAsync(equipped, It.IsAny<CancellationToken>()))
            .ReturnsAsync([sword]);
        equipment
            .Setup(client => client.GetEquipmentAsync(empty, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var handler = new GetDungeonRunHeroesQueryHandler(
            _repositoryMock.Object,
            _appearanceClientMock.Object,
            equipment.Object
        );
        var result = await handler.Handle(
            new GetDungeonRunHeroesQuery(run.Id),
            TestContext.Current.CancellationToken
        );

        result.Heroes.Single(hero => hero.HeroId == equipped).Equipment.Should().Equal(sword);
        result.Heroes.Single(hero => hero.HeroId == empty).Equipment.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_PlayerCannotDescribeTheHero_FallsBackToTheDefaultAppearance()
    {
        // Arrange: unknown hero, Player unreachable or malformed answer all end up as null.
        Guid heroId = Guid.NewGuid();
        DungeonRun run = StoredRun(heroId);
        _appearanceClientMock
            .Setup(client => client.GetAppearanceAsync(heroId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((HeroAppearance?)null);

        // Act
        GetDungeonRunHeroesResult result = await _handler.Handle(
            new GetDungeonRunHeroesQuery(run.Id),
            TestContext.Current.CancellationToken
        );

        // Assert
        result.Heroes.Should().Equal(new RunHeroResult(heroId, HeroAppearance.Default, true));
    }

    [Fact]
    public async Task Handle_Party_SortsTheHeroesByIdAndFallsBackHeroByHero()
    {
        // Arrange
        Guid described = Guid.NewGuid();
        Guid unknown = Guid.NewGuid();
        // Held in descending id order, so that the handler has to sort them.
        DungeonRun run = StoredRun([
            .. new[] { described, unknown }.OrderByDescending(heroId => heroId),
        ]);
        HeroAppearance bald = new(2, "bald", null);
        _appearanceClientMock
            .Setup(client => client.GetAppearanceAsync(described, It.IsAny<CancellationToken>()))
            .ReturnsAsync(bald);
        _appearanceClientMock
            .Setup(client => client.GetAppearanceAsync(unknown, It.IsAny<CancellationToken>()))
            .ReturnsAsync((HeroAppearance?)null);

        // Act
        GetDungeonRunHeroesResult result = await _handler.Handle(
            new GetDungeonRunHeroesQuery(run.Id),
            TestContext.Current.CancellationToken
        );

        // Assert: whatever order the run holds them in, the same sorted list every time.
        RunHeroResult[] expected =
        [
            new(unknown, HeroAppearance.Default, true),
            new(described, bald, false),
        ];
        result.Heroes.Should().Equal(expected.OrderBy(hero => hero.HeroId));
    }

    [Fact]
    public async Task Handle_RunWithoutHeroes_ReturnsNoHeroAndDoesNotCallPlayer()
    {
        // Arrange: a run created before the heroes were kept, or without Player.
        DungeonRun run = StoredRun();

        // Act
        GetDungeonRunHeroesResult result = await _handler.Handle(
            new GetDungeonRunHeroesQuery(run.Id),
            TestContext.Current.CancellationToken
        );

        // Assert
        result.Heroes.Should().BeEmpty();
        _appearanceClientMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Handle_UnknownRun_ThrowsNotFound()
    {
        // Arrange
        Guid runId = Guid.NewGuid();
        _repositoryMock
            .Setup(repository => repository.GetByIdAsync(runId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((DungeonRun?)null);

        // Act
        Func<Task> act = () =>
            _handler.Handle(
                new GetDungeonRunHeroesQuery(runId),
                TestContext.Current.CancellationToken
            );

        // Assert
        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    private DungeonRun StoredRun(params Guid[] heroIds)
    {
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            DungeonTestData.Generate(DungeonTestData.ReferenceSeed),
            DateTimeOffset.UtcNow,
            [.. heroIds.Select(heroId => new PartyMember(Guid.NewGuid(), heroId))]
        );
        _repositoryMock
            .Setup(repository => repository.GetByIdAsync(run.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(run);
        return run;
    }
}
