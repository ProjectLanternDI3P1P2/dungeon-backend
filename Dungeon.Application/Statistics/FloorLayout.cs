using Dungeon.Application.Models;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.ValueObjects;

namespace Dungeon.Application.Statistics;

internal static class FloorLayout
{
    private static readonly Direction[] Directions = Enum.GetValues<Direction>();

    public static object Describe(DungeonFloor floor, int generatorVersion)
    {
        int number = floor.Index + 1;
        HashSet<Position> reachable = ReachableFromEntrance(floor);
        var rooms = reachable.Select(floor.GetRoomId).OfType<int>().ToHashSet();
        return new
        {
            FloorNumber = number,
            ActivityPolicyVersion = RunActivity.Policy,
            GeneratorVersion = generatorVersion,
            Rooms = floor.Rooms.Select(room => new
            {
                RoomKey = ExplorationJournal.RoomKey(number, room.Id),
                Type = DungeonContract.Name(room.Type),
                room.TemplateId,
                Accessible = rooms.Contains(room.Id),
            }),
            Chests = floor
                .Elements.Where(e => e.Type == ElementType.Item)
                .Select(chest => new
                {
                    ChestId = chest.Id,
                    RoomKey = ExplorationJournal.RoomKey(number, chest.RoomId),
                    // The opener can be on the chest or any of its eight neighbours.
                    Accessible = reachable.Any(tile => tile.DistanceTo(chest.Position) <= 1),
                }),
        };
    }

    private static HashSet<Position> ReachableFromEntrance(DungeonFloor floor)
    {
        HashSet<Position> visited = [floor.Entrance];
        Queue<Position> next = new();
        next.Enqueue(floor.Entrance);
        while (next.TryDequeue(out Position current))
        {
            foreach (Direction direction in Directions)
            {
                Position tile = current.Step(direction);
                if (floor.IsWalkable(tile) && visited.Add(tile))
                    next.Enqueue(tile);
            }
        }
        return visited;
    }
}
