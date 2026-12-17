using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.Services.Randomness;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;

namespace Dungeon.Test.Domain.Entities;

/// <summary>Hero move command and walkable-tile validation.</summary>
public class DungeonRunTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Start_PlacesTheHeroOnTheEntranceOfTheFirstFloor()
    {
        // Arrange
        GeneratedDungeon dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);

        // Act
        DungeonRun run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now);

        // Assert
        run.Status.Should().Be(DungeonRunStatus.Active);
        run.Seed.Should().Be(DungeonTestData.ReferenceSeed);
        run.CurrentFloor.Should().Be(0);
        run.HeroPosition.Should().Be(dungeon.Floors[0].Entrance);
        run.Turn.Should().Be(0);
        run.Settings.Should().Be(DungeonSettings.Default);
    }

    [Fact]
    public void Start_SandboxHeroes_KeepsEachHeroOnceInTheOrderGiven()
    {
        // Arrange
        GeneratedDungeon dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();

        // Act
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            dungeon,
            Now,
            sandboxHeroIds: [first, second, first]
        );

        // Assert
        run.Participants.Select(participant => participant.HeroId).Should().Equal(first, second);
    }

    [Fact]
    public void Start_WithoutAParty_HasNoHero()
    {
        // Arrange
        GeneratedDungeon dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);

        // Act
        DungeonRun run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now);

        // Assert
        run.Participants.Should().BeEmpty();
    }

    [Theory]
    [InlineData(CellType.Floor)]
    [InlineData(CellType.Door)]
    [InlineData(CellType.Grate)]
    public void MoveHero_OntoAWalkableTile_MovesOneTileAndEndsTheTurn(CellType target)
    {
        // Arrange
        GeneratedDungeon dungeon = DungeonTestData.SingleRowDungeon(CellType.Floor, target);
        DungeonRun run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now);

        // Act
        Position reached = run.MoveHero(Direction.East, dungeon, MobRules.Default);

        // Assert
        reached.Should().Be(new Position(1, 0));
        run.HeroPosition.Should().Be(new Position(1, 0));
        run.Turn.Should().Be(1);
    }

    [Theory]
    [InlineData(CellType.Wall)]
    [InlineData(CellType.Obstacle)]
    [InlineData(CellType.Pillar)]
    [InlineData(CellType.Fence)]
    [InlineData(CellType.Void)]
    public void MoveHero_OntoABlockingTile_IsRejectedAndChangesNothing(CellType target)
    {
        // Arrange
        GeneratedDungeon dungeon = DungeonTestData.SingleRowDungeon(CellType.Floor, target);
        DungeonRun run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now);

        // Act
        Action act = () => run.MoveHero(Direction.East, dungeon, MobRules.Default);

        // Assert
        act.Should().Throw<InvalidMoveException>().Which.Target.Should().Be(new Position(1, 0));
        run.HeroPosition.Should().Be(new Position(0, 0));
        run.Turn.Should().Be(0);
        run.HasVisited(new Position(1, 0), dungeon.Floors[0]).Should().BeFalse();
    }

    [Fact]
    public void Start_VisitsOnlyTheEntrance()
    {
        // Arrange
        GeneratedDungeon dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);
        DungeonFloor floor = dungeon.Floors[0];

        // Act
        DungeonRun run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now);

        // Assert
        run.VisitedTiles.Length.Should().Be((floor.Width * floor.Height + 7) / 8);
        run.HasVisited(floor.Entrance, floor).Should().BeTrue();
        VisitedCount(run).Should().Be(1);
    }

    [Fact]
    public void MoveHero_RecordsEveryTileTheHeroStoodOn()
    {
        // Arrange
        GeneratedDungeon dungeon = DungeonTestData.SingleRowDungeon(
            CellType.Floor,
            CellType.Floor,
            CellType.Floor,
            CellType.Floor
        );
        DungeonFloor floor = dungeon.Floors[0];
        DungeonRun run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now);

        // Act: there and back, the tiles are only counted once.
        run.MoveHero(Direction.East, dungeon, MobRules.Default);
        run.MoveHero(Direction.East, dungeon, MobRules.Default);
        run.MoveHero(Direction.West, dungeon, MobRules.Default);

        // Assert
        run.HasVisited(new Position(0, 0), floor).Should().BeTrue();
        run.HasVisited(new Position(1, 0), floor).Should().BeTrue();
        run.HasVisited(new Position(2, 0), floor).Should().BeTrue();
        run.HasVisited(new Position(3, 0), floor).Should().BeFalse();
        run.VisitedTiles.ToArray().Should().Equal(0b0111);
    }

    [Theory]
    [InlineData(Direction.North)]
    [InlineData(Direction.South)]
    [InlineData(Direction.West)]
    public void MoveHero_OutOfTheFloor_IsRejected(Direction direction)
    {
        // Arrange
        GeneratedDungeon dungeon = DungeonTestData.SingleRowDungeon(CellType.Floor, CellType.Floor);
        DungeonRun run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now);

        // Act
        Action act = () => run.MoveHero(direction, dungeon, MobRules.Default);

        // Assert
        act.Should().Throw<InvalidMoveException>().WithMessage("*outside the dungeon*");
        run.HeroPosition.Should().Be(new Position(0, 0));
    }

    [Fact]
    public void MoveHero_TowardsTheWallOfTheStartRoom_StopsAtTheFirstBlockingTile()
    {
        // Arrange
        GeneratedDungeon dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);
        DungeonRun run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now);

        // One row below the ladder, off the centre row, where the side doors sit.
        run.MoveHero(Direction.South, dungeon, MobRules.Default);

        // Act
        int steps = 0;
        Action walkWest = () =>
        {
            while (true)
            {
                run.MoveHero(Direction.West, dungeon, MobRules.Default);
                steps++;
            }
        };

        // Assert
        walkWest.Should().Throw<InvalidMoveException>();
        Room start = dungeon.Floors[0].Rooms[0];
        start.Interior.Contains(run.HeroPosition).Should().BeTrue();
        dungeon.Floors[0].IsWalkable(run.HeroPosition.Step(Direction.West)).Should().BeFalse();
        run.Turn.Should().Be(1 + steps);
    }

    [Fact]
    public void MoveHero_RandomWalk_OnlyEverStandsOnWalkableTiles()
    {
        // Arrange
        GeneratedDungeon dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);
        DungeonFloor floor = dungeon.Floors[0];
        DungeonRun run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now);
        var random = new DeterministicRandom(99);

        for (int attempt = 0; attempt < 5_000; attempt++)
        {
            // Arrange
            var direction = (Direction)random.NextInt(4);
            Position before = run.HeroPosition;
            int turn = run.Turn;
            // The boss still stands: its gate stays locked.
            bool expectedToSucceed =
                floor.IsWalkable(before.Step(direction))
                && floor.GetCell(before.Step(direction)) != CellType.Gate;

            // Act
            Action act = () => run.MoveHero(direction, dungeon, MobRules.Default);

            // Assert
            if (expectedToSucceed)
            {
                act.Should().NotThrow();
                run.HeroPosition.Should().Be(before.Step(direction));
                run.Turn.Should().Be(turn + 1);
            }
            else
            {
                act.Should().Throw<InvalidMoveException>();
                run.HeroPosition.Should().Be(before);
                run.Turn.Should().Be(turn);
            }
        }
    }

    [Fact]
    public void MoveHero_WithTheDungeonOfAnotherSeed_Throws()
    {
        // Arrange
        GeneratedDungeon dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);
        GeneratedDungeon otherDungeon = DungeonTestData.Generate(new Seed(1));
        DungeonRun run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now);

        // Act
        Action act = () => run.MoveHero(Direction.East, otherDungeon, MobRules.Default);

        // Assert
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void MoveHero_ThroughTheGateWhileTheBossStands_IsRejected()
    {
        // Arrange
        GeneratedDungeon dungeon = DungeonTestData.SingleRowDungeon(CellType.Floor, CellType.Gate);
        DungeonRun run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now);

        // Act
        Action act = () => run.MoveHero(Direction.East, dungeon, MobRules.Default);

        // Assert
        act.Should().Throw<InvalidMoveException>().WithMessage("*boss*");
        run.HeroPosition.Should().Be(new Position(0, 0));
    }

    [Fact]
    public void MoveHero_IntoTheGateOnceTheBossIsDefeated_GoesDownToTheNextFloor()
    {
        // Arrange
        GeneratedDungeon dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);
        DungeonFloor floor = dungeon.Floors[0];
        DungeonRun run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now);
        WalkTo(run, dungeon, BossOf(floor));
        Position gate = DungeonTestData.PositionsOf(floor, CellType.Gate).Single();
        run.DefeatFloorBoss(dungeon);
        WalkTo(run, dungeon, gate.Step(Direction.South));
        int turn = run.Turn;

        // Act
        Position reached = run.MoveHero(Direction.North, dungeon, MobRules.Default);

        // Assert: through the entrance door of the next floor, whose boss still stands.
        run.CurrentFloor.Should().Be(1);
        reached.Should().Be(dungeon.Floors[1].Entrance);
        run.HeroPosition.Should().Be(dungeon.Floors[1].Entrance);
        run.IsFloorBossDefeated.Should().BeFalse();
        run.Turn.Should().Be(turn + 1);
        run.Status.Should().Be(DungeonRunStatus.Active);
        // The tiles of the floor above are forgotten: only the arrival is visited.
        run.HasVisited(dungeon.Floors[1].Entrance, dungeon.Floors[1]).Should().BeTrue();
        VisitedCount(run).Should().Be(1);
    }

    [Fact]
    public void DefeatFloorBoss_OutsideTheBossRoom_IsRejected()
    {
        // Arrange
        GeneratedDungeon dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);
        DungeonRun run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now);

        // Act
        Action act = () => run.DefeatFloorBoss(dungeon);

        // Assert
        act.Should().Throw<BossNotInReachException>();
        run.IsFloorBossDefeated.Should().BeFalse();
        run.Turn.Should().Be(0);
    }

    [Fact]
    public void DefeatFloorBoss_OnTheLastFloor_WinsTheRun()
    {
        // Arrange: a single floor, so its boss is the final boss.
        GeneratedDungeon dungeon = DungeonTestData.Generate(
            DungeonTestData.ReferenceSeed,
            new DungeonSettings(10, 1)
        );
        DungeonRun run = DungeonRun.Start(Guid.NewGuid(), Guid.NewGuid(), dungeon, Now);
        WalkTo(run, dungeon, BossOf(dungeon.Floors[0]));

        // Act
        run.DefeatFloorBoss(dungeon);

        // Assert
        run.Status.Should().Be(DungeonRunStatus.Won);
        Action move = () => run.MoveHero(Direction.North, dungeon, MobRules.Default);
        move.Should().Throw<DungeonRunNotActiveException>();
    }

    private static Position BossOf(DungeonFloor floor) =>
        floor.Elements.Single(element => element.Type == ElementType.Boss).Position;

    private static void WalkTo(DungeonRun run, GeneratedDungeon dungeon, Position target) =>
        DungeonTestData.WalkTo(run, dungeon, target);

    private static int VisitedCount(DungeonRun run) =>
        run.VisitedTiles.ToArray().Sum(tiles => System.Numerics.BitOperations.PopCount(tiles));
}
