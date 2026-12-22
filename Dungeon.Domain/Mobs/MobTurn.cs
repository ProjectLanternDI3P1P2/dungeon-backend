using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Services.Randomness;
using Dungeon.Domain.ValueObjects;

namespace Dungeon.Domain.Mobs;

/// <summary>
/// What the mobs of the current floor do once a hero has moved (DEPLACEMENT_MOBS.fr.md,
/// section 3): the party discovers the rooms its living heroes stand in, mobs in range turn to
/// aggro, every active mob acts on its cadence, in element order, and those then next to a hero
/// die. Mobs hunt the nearest living hero; a ghost is nobody's prey (ADR-GLOB-013).
/// </summary>
internal static class MobTurn
{
    /// <param name="encounters">
    /// Combat mode: contacts gather the pack into an encounter instead of killing the mobs.
    /// </param>
    public static void Play(
        DungeonRun run,
        DungeonFloor floor,
        MobRules rules,
        EncounterRules? encounters = null
    )
    {
        bool engage = encounters is { Mode: EncounterMode.Combat };
        IReadOnlyList<Position> heroes = run.LivingHeroPositions();

        // The run ends this turn once the mobs have played: deaths are dated with it.
        int turn = run.Turn + 1;
        foreach (Position hero in heroes)
        {
            Discover(run, floor, hero);
        }

        DistanceFields fields = new(floor, heroes);
        List<RunMob> active = [.. run.MobsInOrder().Where(mob => mob.IsActive)];
        AggroMobsInRange(run, active, fields.Walking, rules);

        // Walking into the glow a mage announced is a contact too: the fight starts before the
        // mage can pick another tile.
        List<RunMob> mages =
        [
            .. active.Where(mob => mob.Teleport is Position landing && heroes.Contains(landing)),
        ];
        if (!engage)
        {
            foreach (RunMob mage in mages)
            {
                mage.Kill(turn);
            }
        }

        bool IsFree(Position tile) =>
            !heroes.Contains(tile)
            && !active.Any(other => other.IsActive && other.Position == tile);

        foreach (RunMob mob in active.Where(mob => mob.IsActive && !mages.Contains(mob)))
        {
            if (mob.ConsumeRest())
            {
                // The party fled from it last fight: it gives the hero one step.
                continue;
            }

            Act(mob, run, floor, rules, fields, IsFree);
            mob.NextTick();
        }

        if (engage)
        {
            Engage(run, floor, encounters!, active, mages, heroes, turn);
            return;
        }

        // Stub mode: a contact kills the mob in place of a fight.
        foreach (RunMob mob in active.Where(mob => NearestHeroDistance(mob.Position, heroes) <= 1))
        {
            mob.Kill(turn);
        }
    }

    /// <summary>Combat mode: every mob in reach joins one fight, the mages announced on the hero too.</summary>
    private static void Engage(
        DungeonRun run,
        DungeonFloor floor,
        EncounterRules encounters,
        List<RunMob> active,
        List<RunMob> mages,
        IReadOnlyList<Position> heroes,
        int turn
    )
    {
        List<RunMob> engaged =
        [
            .. active
                .Where(mob =>
                    mob.IsActive
                    && NearestHeroDistance(mob.Position, heroes) <= encounters.EngageRadius
                )
                .Union(mages),
        ];
        if (engaged.Count > 0)
        {
            // The fight is told from where the hero closest to it stands.
            Position origin = heroes
                .OrderBy(hero => engaged.Min(mob => mob.Position.DistanceTo(hero)))
                .First();
            run.StartEncounter(
                EncounterTrigger.Collision,
                engaged,
                null,
                floor,
                encounters,
                turn,
                origin
            );
        }
    }

    private static int NearestHeroDistance(Position tile, IReadOnlyList<Position> heroes) =>
        heroes.Min(hero => tile.DistanceTo(hero));

    /// <summary>
    /// Mobs in range turn to aggro: within their aggro range in steps, or, with no range,
    /// when the party has discovered their room.
    /// </summary>
    private static void AggroMobsInRange(
        DungeonRun run,
        List<RunMob> active,
        DistanceField walking,
        MobRules rules
    )
    {
        foreach (RunMob mob in active.Where(mob => !mob.IsAggro))
        {
            int? range = rules.For(mob.Kind).AggroRange;
            bool inRange = range is int steps
                ? walking.To(mob.Position) <= steps
                : run.DiscoveredRoomIds.Contains(mob.HomeRoomId);
            if (inRange)
            {
                mob.Aggro();
            }
        }
    }

    /// <summary>What one mob does this turn, on its cadence: a mage jumps, an aggro mob chases, the others idle.</summary>
    private static void Act(
        RunMob mob,
        DungeonRun run,
        DungeonFloor floor,
        MobRules rules,
        DistanceFields fields,
        Func<Position, bool> isFree
    )
    {
        MobBehaviour behaviour = rules.For(mob.Kind);
        bool diagonal = behaviour.Step == MobStep.Diagonal;
        if (mob.IsAggro && behaviour.Step == MobStep.Teleport)
        {
            // Announces on the turn before its action, so it acts off-cadence too.
            Teleport(mob, floor, fields.Walking, behaviour, fields.Heroes, isFree);
            return;
        }

        if (!behaviour.ActsOn(mob.Tick))
        {
            // Its cadence lets it rest this turn.
            return;
        }

        if (mob.IsAggro)
        {
            Chase(mob, floor, fields.For(diagonal), diagonal, isFree);
            return;
        }

        Idle(mob, run, floor, rules, behaviour, diagonal, isFree);
    }

    /// <summary>Before its aggro: wandering in its room, or holding the nearest door of it.</summary>
    private static void Idle(
        RunMob mob,
        DungeonRun run,
        DungeonFloor floor,
        MobRules rules,
        MobBehaviour behaviour,
        bool diagonal,
        Func<Position, bool> isFree
    )
    {
        if (behaviour.Idle == MobIdle.Wander)
        {
            Wander(mob, run, floor, rules.WanderRadius, diagonal, isFree);
        }
        else if (
            behaviour.Idle == MobIdle.NearestDoor
            && run.DiscoveredRoomIds.Contains(mob.HomeRoomId)
        )
        {
            HoldTheNearestDoor(mob, floor, isFree);
        }
    }

    /// <summary>
    /// The distances to the hero over the tiles of the floor: on foot from the start of the turn,
    /// and as the crow flies (diagonals included) for the mobs that fly, worked out only when
    /// one of them needs it.
    /// </summary>
    private sealed class DistanceFields(DungeonFloor floor, IReadOnlyList<Position> heroes)
    {
        private DistanceField? _flying;

        public IReadOnlyList<Position> Heroes => heroes;

        public DistanceField Walking { get; } = DistanceField.From(floor, heroes, diagonal: false);

        public DistanceField For(bool diagonal) =>
            diagonal ? _flying ??= DistanceField.From(floor, heroes, diagonal: true) : Walking;
    }

    /// <summary>A room is discovered when a hero stands in it or on one of its doors.</summary>
    private static void Discover(DungeonRun run, DungeonFloor floor, Position hero)
    {
        if (floor.GetRoomId(hero) is int room)
        {
            run.Discover(room);
            return;
        }

        if (floor.GetCell(hero) != CellType.Door)
        {
            return;
        }

        foreach (Position side in DistanceField.Neighbours(floor, hero, diagonal: false))
        {
            if (floor.GetRoomId(side) is int doorRoom)
            {
                run.Discover(doorRoom);
            }
        }
    }

    /// <summary>
    /// On the turn before it acts, a mage announces the tile it will jump to; when it acts, it
    /// lands there if the tile is free, otherwise it stays and announces another one.
    /// </summary>
    private static void Teleport(
        RunMob mob,
        DungeonFloor floor,
        DistanceField field,
        MobBehaviour behaviour,
        IReadOnlyList<Position> heroes,
        Func<Position, bool> isFree
    )
    {
        if (behaviour.ActsOn(mob.Tick))
        {
            if (mob.Teleport is Position landing && isFree(landing))
            {
                mob.MoveTo(landing);
                mob.Announce(null);
            }
            else
            {
                mob.Announce(
                    JumpTarget(mob, floor, field, behaviour.TeleportDistance, heroes, isFree)
                );
            }
        }
        else if (behaviour.ActsOn(mob.Tick + 1))
        {
            mob.Announce(JumpTarget(mob, floor, field, behaviour.TeleportDistance, heroes, isFree));
        }
    }

    /// <summary>
    /// The best tile within <paramref name="distance"/> steps of the mage, diagonals included:
    /// the free one closest to the hero along the path, then as the crow flies, then in reading
    /// order. Steps never cross nor cut a wall, and never end on the hero. Null when no tile
    /// brings the mage closer.
    /// </summary>
    private static Position? JumpTarget(
        RunMob mob,
        DungeonFloor floor,
        DistanceField towardHero,
        int distance,
        IReadOnlyList<Position> heroes,
        Func<Position, bool> isFree
    )
    {
        DistanceField reach = DistanceField.From(floor, mob.Position, diagonal: true);
        Position? best = null;
        (int Steps, int Crow) bestScore = (towardHero.To(mob.Position) ?? int.MaxValue, 0);
        for (int y = mob.Y - distance; y <= mob.Y + distance; y++)
        {
            for (int x = mob.X - distance; x <= mob.X + distance; x++)
            {
                Position tile = new(x, y);
                if (
                    reach.To(tile) is >= 1 and int jump
                    && jump <= distance
                    && !heroes.Contains(tile)
                    && isFree(tile)
                    && towardHero.To(tile) is int steps
                )
                {
                    (int, int) score = (steps, NearestHeroDistance(tile, heroes));
                    if (score.CompareTo(bestScore) < 0)
                    {
                        best = tile;
                        bestScore = score;
                    }
                }
            }
        }

        return best;
    }

    /// <summary>
    /// Back toward the centre of its room while farther than the wander radius, otherwise a
    /// random step, or none, without leaving the room.
    /// </summary>
    private static void Wander(
        RunMob mob,
        DungeonRun run,
        DungeonFloor floor,
        int radius,
        bool diagonal,
        Func<Position, bool> isFree
    )
    {
        bool InItsRoom(Position tile) => floor.GetRoomId(tile) == mob.HomeRoomId;
        Position centre = floor.Rooms[mob.HomeRoomId].Center;

        if (mob.Position.DistanceTo(centre) > radius)
        {
            DistanceField towardCentre = DistanceField.From(floor, centre, diagonal, InItsRoom);
            Chase(mob, floor, towardCentre, diagonal, isFree);
            return;
        }

        List<Position?> choices =
        [
            null,
            .. DistanceField
                .Neighbours(floor, mob.Position, diagonal, InItsRoom)
                .Where(isFree)
                .Select(tile => (Position?)tile),
        ];
        DeterministicRandom random = DeterministicRandom.ForMobTurn(
            run.Seed,
            run.CurrentFloor,
            run.Turn,
            mob.ElementId
        );
        if (random.Pick(choices) is Position step)
        {
            mob.MoveTo(step);
        }
    }

    /// <summary>
    /// Heads for the door of its room nearest to it (ties: reading order) and stands on it.
    /// </summary>
    private static void HoldTheNearestDoor(
        RunMob mob,
        DungeonFloor floor,
        Func<Position, bool> isFree
    )
    {
        bool InItsRoomOrDoor(Position tile) =>
            floor.GetRoomId(tile) == mob.HomeRoomId || floor.GetCell(tile) == CellType.Door;

        if (mob.Door is not Position door)
        {
            RoomBounds inside = floor.Rooms[mob.HomeRoomId].Interior;
            DistanceField fromMob = DistanceField.From(
                floor,
                mob.Position,
                diagonal: false,
                InItsRoomOrDoor
            );
            Position? nearest = null;
            int nearestSteps = int.MaxValue;
            for (int y = inside.Y - 1; y <= inside.Bottom + 1; y++)
            {
                for (int x = inside.X - 1; x <= inside.Right + 1; x++)
                {
                    Position tile = new(x, y);
                    if (
                        floor.Contains(tile)
                        && floor.GetCell(tile) == CellType.Door
                        && fromMob.To(tile) is int steps
                        && steps < nearestSteps
                    )
                    {
                        nearest = tile;
                        nearestSteps = steps;
                    }
                }
            }

            if (nearest is not Position found)
            {
                return;
            }

            mob.TargetDoor(found);
            door = found;
        }

        if (mob.Position != door)
        {
            DistanceField towardDoor = DistanceField.From(
                floor,
                door,
                diagonal: false,
                InItsRoomOrDoor
            );
            Chase(mob, floor, towardDoor, diagonal: false, isFree);
        }
    }

    /// <summary>One step down the field, to the first closer free tile; none, it waits.</summary>
    private static void Chase(
        RunMob mob,
        DungeonFloor floor,
        DistanceField field,
        bool diagonal,
        Func<Position, bool> isFree
    )
    {
        if (field.To(mob.Position) is not int here)
        {
            return;
        }

        Position? best = null;
        int bestSteps = here;
        foreach (Position next in DistanceField.Neighbours(floor, mob.Position, diagonal))
        {
            if (field.To(next) is int steps && steps < bestSteps && isFree(next))
            {
                best = next;
                bestSteps = steps;
            }
        }

        if (best is Position step)
        {
            mob.MoveTo(step);
        }
    }
}
