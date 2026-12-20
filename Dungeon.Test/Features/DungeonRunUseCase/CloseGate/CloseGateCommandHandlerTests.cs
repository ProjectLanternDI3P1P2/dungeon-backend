using Dungeon.Application.Features.DungeonRunUseCase.CloseGate;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Moq;

namespace Dungeon.Test.Features.DungeonRunUseCase.CloseGate;

public sealed class CloseGateCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;
    private readonly Mock<IDungeonRunRepository> _repository = new();
    private readonly Mock<IClock> _clock = new();
    private readonly GeneratedDungeon _dungeon = DungeonTestData.Generate(
        DungeonTestData.ReferenceSeed
    );
    private readonly DungeonRun _run;

    public CloseGateCommandHandlerTests()
    {
        var first = new PartyMember(Guid.NewGuid(), Guid.NewGuid());
        var second = new PartyMember(Guid.NewGuid(), Guid.NewGuid());
        _run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            _dungeon,
            Now,
            party: [first, second]
        );
        DungeonFloor floor = _dungeon.Floors[0];
        DungeonTestData.WalkTo(
            _run,
            _dungeon,
            floor.Elements.Single(element => element.Type == ElementType.Boss).Position
        );
        _run.DefeatFloorBoss(_dungeon);
        DungeonTestData.WalkTo(
            _run,
            _dungeon,
            DungeonTestData.PositionsOf(floor, CellType.Gate).Single().Step(Direction.South)
        );
        _run.MoveHero(
            Direction.North,
            _dungeon,
            MobRules.Default,
            playerId: first.PlayerId,
            now: Now
        );
        _repository
            .Setup(repository => repository.GetByIdAsync(_run.Id, _token))
            .ReturnsAsync(_run);
    }

    [Fact]
    public async Task Handle_CountdownOver_TakesThePartyDown()
    {
        _clock.SetupGet(clock => clock.UtcNow).Returns(Now.AddSeconds(10));

        bool closed = await Handler().Handle(new CloseGateCommand(_run.Id), _token);

        closed.Should().BeTrue();
        _run.CurrentFloor.Should().Be(1);
    }

    [Fact]
    public async Task Handle_CountdownStillRunning_ChangesNothing()
    {
        _clock.SetupGet(clock => clock.UtcNow).Returns(Now.AddSeconds(9));

        bool closed = await Handler().Handle(new CloseGateCommand(_run.Id), _token);

        closed.Should().BeFalse();
        _run.CurrentFloor.Should().Be(0);
    }

    [Fact]
    public async Task Handle_TwiceAtTheSameMoment_GoesDownOnce()
    {
        _clock.SetupGet(clock => clock.UtcNow).Returns(Now.AddSeconds(11));
        CloseGateCommandHandler handler = Handler();

        bool first = await handler.Handle(new CloseGateCommand(_run.Id), _token);
        bool second = await handler.Handle(new CloseGateCommand(_run.Id), _token);

        first.Should().BeTrue();
        second.Should().BeFalse();
        _run.CurrentFloor.Should().Be(1);
    }

    private CloseGateCommandHandler Handler() =>
        new(_repository.Object, new GeneratingDungeonProvider(), _clock.Object);
}
