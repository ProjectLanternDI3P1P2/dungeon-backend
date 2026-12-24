using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Services.Randomness;
using Dungeon.Domain.ValueObjects;

namespace Dungeon.Domain.Services.Generation;

/// <summary>
/// Stages 2 to 4: gives every room a hand-drawn template, lays the rooms out, digs the
/// corridors, then places the elements on the spots the templates provide.
/// <para>
/// Each column of the room grid is as wide as its widest room plus a margin, and each row
/// as tall as its tallest room plus a margin. A room is centred in its cell, so every room of
/// a grid row shares the same centre row, and every room of a grid column the same centre
/// column: the corridor between two neighbouring rooms is a straight line that arrives in
/// the middle of a side, where every template has a walkable tile. The margins leave room
/// for the walls, the top of the north wall face and the outer face of the south wall.
/// </para>
/// </summary>
internal static class FloorBuilder
{
    /// <summary>Free tiles on each side of the largest room of a grid column or row.</summary>
    private const int Margin = 3;

    private const int MaximumEnemiesPerRoom = 4;
    private const int ExtraEnemyChancePercent = 35;

    /// <summary>A mob stands farther than this from every door: entering never starts a fight.</summary>
    private const int DoorClearance = 2;

    /// <summary>The fewest tiles between two mobs of a room, so each pack is its own silhouette.</summary>
    private const int MobSpacing = 3;

    private static readonly EnemyKind[] EnemyKinds = Enum.GetValues<EnemyKind>();

    public static DungeonFloor Build(
        Seed seed,
        int floorIndex,
        bool isFinalFloor,
        List<RoomDraft> rooms,
        int easterEggOneIn = EasterEggs.DefaultOneIn
    )
    {
        EasterEggs.Roll(
            DeterministicRandom.ForStream(seed, RandomStream.EasterEggs, floorIndex),
            rooms,
            easterEggOneIn
        );
        ChooseTemplates(
            DeterministicRandom.ForStream(seed, RandomStream.RoomTemplates, floorIndex),
            rooms
        );

        int minGridX = rooms.Min(room => room.GridCell.X);
        int minGridY = rooms.Min(room => room.GridCell.Y);
        (int width, int height) = PlaceRooms(rooms, minGridX, minGridY);

        TileGrid grid = new(width, height);
        StampRooms(grid, rooms);
        CarveCorridors(grid, rooms);
        RaiseWalls(grid);
        if (!isFinalFloor)
        {
            OpenGateDown(grid, rooms.Single(room => room.Type == RoomType.Boss));
        }

        List<DungeonElement> elements = PlaceElements(
            grid,
            DeterministicRandom.ForStream(seed, RandomStream.Mobs, floorIndex),
            DeterministicRandom.ForStream(seed, RandomStream.ElementIds, floorIndex),
            rooms
        );

        List<Room> frozenRooms = rooms
            .Select(room => new Room(
                room.Id,
                room.Type,
                new RoomLayout(
                    new Position(room.GridCell.X - minGridX, room.GridCell.Y - minGridY),
                    room.Interior,
                    room.Center
                ),
                room.Depth,
                room.Connections.Order().ToArray(),
                room.Template.EasterEgg,
                room.Template.Name
            ))
            .ToList();

        return new DungeonFloor(
            floorIndex,
            isFinalFloor,
            new GridSize(width, height),
            grid.Cells,
            frozenRooms,
            elements,
            // The party climbs down a ladder in the middle of the start room, whose
            // template keeps its centre walkable.
            rooms[0].Center
        );
    }

    /// <summary>
    /// A template per room, mirrored or not, drawn by rarity: a rare room comes up far less
    /// often than a common one. A template is not used twice on a floor while another one of
    /// the same kind is still available.
    /// </summary>
    private static void ChooseTemplates(DeterministicRandom random, List<RoomDraft> rooms)
    {
        HashSet<string> used = [];

        foreach (RoomDraft room in rooms)
        {
            List<RoomTemplate> candidates = RoomTemplates
                .All.Where(template => template.RoomTypes.Contains(room.Type))
                .ToList();
            List<RoomTemplate> fresh = candidates
                .Where(template => !used.Contains(template.Name))
                .ToList();

            room.Template = PickByRarity(random, fresh.Count > 0 ? fresh : candidates);
            room.IsMirrored = random.Chance(50);
            used.Add(room.Template.Name);
        }
    }

    private static RoomTemplate PickByRarity(
        DeterministicRandom random,
        List<RoomTemplate> templates
    )
    {
        // Legendary templates weigh 0 among the others; among themselves, they weigh the same.
        static int Weight(RoomTemplate template) => Math.Max(1, (int)template.Rarity);

        int roll = random.NextInt(templates.Sum(Weight));
        foreach (RoomTemplate template in templates)
        {
            roll -= Weight(template);
            if (roll < 0)
            {
                return template;
            }
        }

        throw new InvalidOperationException("The rarities add up to the roll.");
    }

    /// <summary>Sizes the grid columns and rows, then centres each room in its cell.</summary>
    private static (int Width, int Height) PlaceRooms(
        List<RoomDraft> rooms,
        int minGridX,
        int minGridY
    )
    {
        int columns = rooms.Max(room => room.GridCell.X) - minGridX + 1;
        int rows = rooms.Max(room => room.GridCell.Y) - minGridY + 1;
        int[] columnWidths = new int[columns];
        int[] rowHeights = new int[rows];

        foreach (RoomDraft room in rooms)
        {
            int column = room.GridCell.X - minGridX;
            int row = room.GridCell.Y - minGridY;
            columnWidths[column] = Math.Max(columnWidths[column], room.Template.Width + 2 * Margin);
            rowHeights[row] = Math.Max(rowHeights[row], room.Template.Height + 2 * Margin);
        }

        int[] columnStarts = StartsOf(columnWidths);
        int[] rowStarts = StartsOf(rowHeights);

        foreach (RoomDraft room in rooms)
        {
            int column = room.GridCell.X - minGridX;
            int row = room.GridCell.Y - minGridY;

            // Template sizes and cell sizes are odd: the centres line up exactly.
            room.Center = new Position(
                columnStarts[column] + columnWidths[column] / 2,
                rowStarts[row] + rowHeights[row] / 2
            );
            room.Interior = new RoomBounds(
                room.Center.X - room.Template.Width / 2,
                room.Center.Y - room.Template.Height / 2,
                room.Template.Width,
                room.Template.Height
            );
        }

        return (columnWidths.Sum(), rowHeights.Sum());
    }

    private static int[] StartsOf(int[] sizes)
    {
        int[] starts = new int[sizes.Length];
        for (int index = 1; index < sizes.Length; index++)
        {
            starts[index] = starts[index - 1] + sizes[index - 1];
        }

        return starts;
    }

    private static void StampRooms(TileGrid grid, List<RoomDraft> rooms)
    {
        foreach (RoomDraft room in rooms)
        {
            StampRoom(grid, room);
        }
    }

    /// <summary>Draws the template of a room on the grid, and notes where its spots are.</summary>
    private static void StampRoom(TileGrid grid, RoomDraft room)
    {
        RoomTemplate template = room.Template;
        for (int y = 0; y < template.Height; y++)
        {
            for (int x = 0; x < template.Width; x++)
            {
                char tile = template.At(x, y, room.IsMirrored);
                Position position = new(room.Interior.X + x, room.Interior.Y + y);
                grid[position.X, position.Y] = RoomTemplate.CellTypeOf(tile);

                if (tile is not (RoomTemplate.FloorTile or RoomTemplate.VoidTile))
                {
                    NoteSpot(room, tile, position);
                }
            }
        }
    }

    private static void NoteSpot(RoomDraft room, char tile, Position position)
    {
        if (!room.Spots.TryGetValue(tile, out List<Position>? spots))
        {
            spots = [];
            room.Spots[tile] = spots;
        }

        spots.Add(position);
    }

    private static void CarveCorridors(TileGrid grid, List<RoomDraft> rooms)
    {
        foreach (RoomDraft room in rooms)
        {
            foreach (
                RoomDraft other in room
                    .Connections.Where(id => id > room.Id)
                    .Select(id => rooms[id])
            )
            {
                CarveCorridor(grid, room, other);
            }
        }
    }

    /// <summary>
    /// A straight corridor between two neighbouring rooms, door to door: along a row when they
    /// stand side by side on the room grid, along a column otherwise.
    /// </summary>
    private static void CarveCorridor(TileGrid grid, RoomDraft room, RoomDraft other)
    {
        bool horizontal = room.GridCell.Y == other.GridCell.Y;
        (RoomDraft first, RoomDraft second) = Ordered(room, other, horizontal);

        if (horizontal)
        {
            CarveAlongARow(grid, first, second);
        }
        else
        {
            CarveAlongAColumn(grid, first, second);
        }
    }

    /// <summary>The two rooms of a corridor, the western one first, or the northern one.</summary>
    private static (RoomDraft First, RoomDraft Second) Ordered(
        RoomDraft room,
        RoomDraft other,
        bool horizontal
    )
    {
        int roomPlace = horizontal ? room.GridCell.X : room.GridCell.Y;
        int otherPlace = horizontal ? other.GridCell.X : other.GridCell.Y;
        return roomPlace < otherPlace ? (room, other) : (other, room);
    }

    private static void CarveAlongARow(TileGrid grid, RoomDraft first, RoomDraft second)
    {
        int y = first.Center.Y;
        int firstDoor = first.Interior.Right + 1;
        int secondDoor = second.Interior.X - 1;
        for (int x = firstDoor + 1; x < secondDoor; x++)
        {
            grid[x, y] = CellType.Floor;
        }

        grid[firstDoor, y] = CellType.Door;
        grid[secondDoor, y] = CellType.Door;
    }

    private static void CarveAlongAColumn(TileGrid grid, RoomDraft first, RoomDraft second)
    {
        int x = first.Center.X;
        int firstDoor = first.Interior.Bottom + 1;
        int secondDoor = second.Interior.Y - 1;
        for (int y = firstDoor + 1; y < secondDoor; y++)
        {
            grid[x, y] = CellType.Floor;
        }

        grid[x, firstDoor] = CellType.Door;
        grid[x, secondDoor] = CellType.Door;
    }

    /// <summary>
    /// Every void tile touching the inside of a room or corridor, diagonals included, becomes
    /// a wall: the railing of a balcony, say, stands in front of the wall that closes the room.
    /// </summary>
    private static void RaiseWalls(TileGrid grid)
    {
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid[x, y] == CellType.Void && TouchesInside(grid, x, y))
                {
                    grid[x, y] = CellType.Wall;
                }
            }
        }
    }

    /// <summary>
    /// The way down, in the middle of the north wall of the boss room: no corridor ever
    /// arrives there, since no room stands north of the boss room.
    /// </summary>
    private static void OpenGateDown(TileGrid grid, RoomDraft boss)
    {
        grid[boss.Center.X, boss.Interior.Y - 1] = CellType.Gate;
    }

    private static List<DungeonElement> PlaceElements(
        TileGrid grid,
        DeterministicRandom mobs,
        DeterministicRandom elementIds,
        List<RoomDraft> rooms
    )
    {
        ElementPlacement placement = new(mobs, elementIds);
        int maxDepth = Math.Max(1, rooms.Max(room => room.Depth));

        foreach (RoomDraft room in rooms.Where(room => room.Type != RoomType.Start))
        {
            // Spike traps are part of the design of a room: all of them are armed.
            foreach (Position trap in room.SpotsOf(RoomTemplate.TrapSpot))
            {
                placement.Add(ElementType.Trap, trap, room);
            }

            switch (room.Type)
            {
                case RoomType.Boss:
                    // The boss stands alone: defeating it is the fight that opens the gate.
                    placement.Add(ElementType.Boss, room.SpotsOf(RoomTemplate.BossSpot)[0], room);
                    break;

                case RoomType.Treasure:
                    foreach (Position treasure in room.SpotsOf(RoomTemplate.TreasureSpot))
                    {
                        placement.Add(ElementType.Item, treasure, room);
                    }

                    break;

                case RoomType.Combat:
                    PlaceEnemies(grid, placement, room, maxDepth);
                    break;

                case RoomType.Secret:
                    PlaceDecorations(placement, room);
                    break;

                default:
                    // Empty rooms only hold their traps.
                    break;
            }
        }

        return placement.Elements;
    }

    /// <summary>The enemy silhouettes of a combat room: more of them the deeper the room.</summary>
    private static void PlaceEnemies(
        TileGrid grid,
        ElementPlacement placement,
        RoomDraft room,
        int maxDepth
    )
    {
        // In a labyrinth every floor tile touches a wall: there, and only there,
        // a mob may stand against one.
        List<Position> spots = MobSpots(grid, room, awayFromWalls: true);
        // TODO(tech-debt): a labyrinth is inferred (no tile clear of walls), not
        // declared — add an AllowsMobsAgainstWalls flag to the templates if another
        // kind of room ever falls back here.
        if (spots.Count == 0)
        {
            spots = MobSpots(grid, room, awayFromWalls: false);
        }

        placement.Mobs.Shuffle(spots);

        // Difficulty grows with the distance from the start room.
        int enemyCount = Math.Min(
            MaximumEnemiesPerRoom,
            1 + room.Depth * 2 / maxDepth + (placement.Mobs.Chance(ExtraEnemyChancePercent) ? 1 : 0)
        );

        List<Position> placed = [];
        foreach (Position spot in spots)
        {
            if (placed.Count == enemyCount)
            {
                break;
            }

            if (placed.All(other => other.DistanceTo(spot) >= MobSpacing))
            {
                placed.Add(spot);
                placement.Add(ElementType.Enemy, spot, room);
            }
        }
    }

    /// <summary>One element per decoration of an easter-egg room, on the first tile of its footprint.</summary>
    private static void PlaceDecorations(ElementPlacement placement, RoomDraft room)
    {
        foreach (char spot in RoomTemplate.DecorationSpots)
        {
            List<Position> footprint = room.SpotsOf(spot);
            if (footprint.Count > 0)
            {
                placement.Add(
                    ElementType.Decoration,
                    footprint[0],
                    room,
                    RoomTemplate.DecorationOf(spot)
                );
            }
        }
    }

    /// <summary>
    /// The elements of a floor as they are placed, with the two random streams that decide them:
    /// the kind of each enemy comes from <see cref="Mobs"/>, the id of each element from the
    /// stream of identifiers. The order of the draws is part of the dungeon of a seed.
    /// </summary>
    private sealed class ElementPlacement(DeterministicRandom mobs, DeterministicRandom elementIds)
    {
        public List<DungeonElement> Elements { get; } = [];

        /// <summary>Also decides where the enemies of a room stand.</summary>
        public DeterministicRandom Mobs => mobs;

        public void Add(
            ElementType type,
            Position position,
            RoomDraft room,
            DecorationKind? decoration = null
        )
        {
            Elements.Add(
                new DungeonElement(
                    elementIds.NextGuid(),
                    type,
                    position,
                    room.Id,
                    type == ElementType.Enemy ? mobs.Pick(EnemyKinds) : null,
                    decoration
                )
            );
        }
    }

    /// <summary>
    /// Where a mob may stand in a room, in reading order: a plain floor tile without a trap,
    /// more than <see cref="DoorClearance"/> tiles from every door of the room and, when
    /// <paramref name="awayFromWalls"/>, with no wall among its eight neighbours. The
    /// generator picks them, not the templates.
    /// </summary>
    private static List<Position> MobSpots(TileGrid grid, RoomDraft room, bool awayFromWalls)
    {
        RoomBounds inside = room.Interior;
        List<Position> doors = [];
        for (int y = inside.Y - 1; y <= inside.Bottom + 1; y++)
        {
            for (int x = inside.X - 1; x <= inside.Right + 1; x++)
            {
                if (grid.Contains(x, y) && grid[x, y] == CellType.Door)
                {
                    doors.Add(new Position(x, y));
                }
            }
        }

        List<Position> traps = room.SpotsOf(RoomTemplate.TrapSpot);
        List<Position> spots = [];
        for (int y = inside.Y; y <= inside.Bottom; y++)
        {
            for (int x = inside.X; x <= inside.Right; x++)
            {
                Position tile = new(x, y);
                if (
                    grid[x, y] == CellType.Floor
                    && !traps.Contains(tile)
                    && !(awayFromWalls && NextToAWall(grid, tile))
                    && doors.All(door => door.DistanceTo(tile) > DoorClearance)
                )
                {
                    spots.Add(tile);
                }
            }
        }

        return spots;
    }

    private static bool NextToAWall(TileGrid grid, Position tile)
    {
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = tile.X + dx;
                int y = tile.Y + dy;
                if (grid.Contains(x, y) && grid[x, y] == CellType.Wall)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TouchesInside(TileGrid grid, int x, int y)
    {
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx;
                int ny = y + dy;
                if (grid.Contains(nx, ny) && grid[nx, ny] is not (CellType.Void or CellType.Wall))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
