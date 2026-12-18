using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.Services.Generation;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;

namespace Dungeon.Test.Domain.Entities;

/// <summary>
/// The party shares one position, so it changes room as one (US-DUNGEON-15.3). The sandbox
/// dungeon has no mob: nothing stands between the start room and the room north of it.
/// </summary>
public class DungeonRunPartyMoveTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static readonly GeneratedDungeon Sandbox = new DungeonGenerator(
        sandboxEnabled: true
    ).Generate(SandboxDungeon.Seed, DungeonSettings.Default);

    private static DungeonFloor Floor => Sandbox.Floors[0];

    private static DungeonRun StartParty() =>
        DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Sandbox,
            Now,
            [
                new PartyMember(Guid.NewGuid(), Guid.NewGuid()),
                new PartyMember(Guid.NewGuid(), Guid.NewGuid()),
            ]
        );

    [Fact]
    public void MoveHero_ThroughTheDoorOfTheNextRoom_TakesTheWholePartyIntoIt()
    {
        // Arrange (AC-3.1, AC-3.2)
        DungeonRun run = StartParty();
        List<Direction> path = DungeonTestData.FindPath(
            Floor,
            run.HeroPosition,
            Floor.Rooms[1].Center
        )!;
        List<Position> crossed = [];

        // Act
        foreach (Direction step in path)
        {
            run.MoveHero(step, Sandbox, MobRules.Default);
            crossed.Add(run.HeroPosition);
        }

        // Assert: one position, so one room for every member of the party.
        Floor.GetRoomId(run.HeroPosition).Should().Be(1);
        crossed.Should().Contain(tile => Floor.GetCell(tile) == CellType.Door);
        run.DiscoveredRoomIds.Should().Contain([0, 1]);
        run.Turn.Should().Be(path.Count);
    }

    [Fact]
    public void MoveHero_IntoAWallBesideTheDoor_IsRefusedAndTheRoomIsUnchanged()
    {
        // Arrange (AC-3.4): stop on the first door, where walls stand on either side.
        DungeonRun run = StartParty();
        List<Direction> path = DungeonTestData.FindPath(
            Floor,
            run.HeroPosition,
            Floor.Rooms[1].Center
        )!;
        foreach (Direction step in path)
        {
            run.MoveHero(step, Sandbox, MobRules.Default);
            if (Floor.GetCell(run.HeroPosition) == CellType.Door)
            {
                break;
            }
        }

        Direction intoTheWall = Enum.GetValues<Direction>()
            .First(direction => Floor.GetCell(run.HeroPosition.Step(direction)) == CellType.Wall);
        Position position = run.HeroPosition;
        int turn = run.Turn;
        int[] rooms = [.. run.DiscoveredRoomIds];

        // Act
        Action move = () => run.MoveHero(intoTheWall, Sandbox, MobRules.Default);

        // Assert
        move.Should().Throw<InvalidMoveException>();
        run.HeroPosition.Should().Be(position);
        run.Turn.Should().Be(turn);
        run.DiscoveredRoomIds.Should().Equal(rooms);
    }
}
