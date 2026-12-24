using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Dungeon.Application.Features.DungeonRunUseCase.MoveHero;
using Dungeon.Application.Features.DungeonRunUseCase.OpenChest;
using Dungeon.Application.Models;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.ValueObjects;

namespace Dungeon.Application.Statistics;

/// <summary>Append in the locked command transaction. Only the terminal command reads the history.</summary>
internal sealed class ExplorationJournal(
    IDungeonRunRepository repository,
    DungeonRun run,
    DateTimeOffset at
)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static string RoomKey(int floorNumber, int? roomId) =>
        roomId is { } id
            ? FormattableString.Invariant($"f{floorNumber}/r{id}")
            : FormattableString.Invariant($"f{floorNumber}/corridor");

    private void Append<T>(string kind, T fields)
    {
        if (!run.HasRoster)
            return;

        JsonObject data = JsonSerializer.SerializeToNode(fields, Options)!.AsObject();
        data["event"] = kind;
        data["occurred_at"] = at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        repository.Record(new RunObservation(run.Id, data.ToJsonString()));
    }

    public void Start(GeneratedDungeon dungeon)
    {
        foreach (DungeonFloor floor in dungeon.Floors)
            Append("D06", FloorLayout.Describe(floor, run.GeneratorVersion));
        Arrive(dungeon.Floors[run.CurrentFloor], "spawn");
    }

    public void Transition(int previous, DungeonFloor floor)
    {
        Append(
            "D03",
            new
            {
                TransitionId = Guid.NewGuid(),
                FromFloorNumber = previous + 1,
                ToFloorNumber = floor.Index + 1,
                run.GameSessionId,
                Participants = run.Participants.Select(p => new
                {
                    p.HeroId,
                    p.PlayerId,
                    p.IsGhost,
                }),
            }
        );
        Arrive(floor, "gate");
    }

    private void Arrive(DungeonFloor floor, string kind)
    {
        foreach (RunParticipant hero in run.Participants)
            if (floor.GetRoomId(hero.Position) is { } roomId)
                Visit(hero, floor, roomId, kind);
    }

    private void Visit(RunParticipant hero, DungeonFloor floor, int roomId, string entryKind) =>
        Append(
            "D07",
            new
            {
                hero.HeroId,
                FloorNumber = floor.Index + 1,
                RoomKey = RoomKey(floor.Index + 1, roomId),
                hero.IsGhost,
                EntryKind = entryKind,
            }
        );

    public void Move(
        MoveHeroCommand command,
        DungeonFloor floor,
        RunParticipant hero,
        Position from,
        Position target
    )
    {
        // A collision starts a combat without displacing the hero. An immediate descent
        // still includes the final step onto the previous floor's gate.
        var position = run.CurrentFloor == floor.Index ? hero.Position : target;
        if (from != position)
        {
            string kind = hero.IsGhost ? "ghost" : "walk";
            if (floor.GetCell(position) == CellType.Gate)
                kind = "gate";
            Append(
                "D08",
                new
                {
                    hero.HeroId,
                    FloorNumber = floor.Index + 1,
                    FromX = from.X,
                    FromY = from.Y,
                    position.X,
                    position.Y,
                    Kind = kind,
                    PartySize = kind == "gate" ? run.Participants.Count : (int?)null,
                    LivingPartySize = kind == "gate"
                        ? run.Participants.Count(p => !p.IsGhost)
                        : (int?)null,
                    hero.IsGhost,
                    command.CommandId,
                }
            );
            if (floor.GetRoomId(position) is int room && floor.GetRoomId(from) != room)
                Visit(hero, floor, room, "walk");
        }
        if (run.OpenEncounter is { } encounter)
            Encounter(encounter, hero.HeroId, floor);
    }

    private void Encounter(RunEncounter encounter, Guid heroId, DungeonFloor floor)
    {
        var mobs = run.Mobs.ToDictionary(m => m.ElementId);
        var pack = encounter
            .MobElementIds.Select(id => new
            {
                ElementId = id,
                Kind = DungeonContract.Name(mobs[id].Kind),
            })
            .ToList();
        string guardian = "none";
        if (encounter.BossElementId is { } boss)
        {
            pack.Add(new { ElementId = boss, Kind = "boss" });
            guardian = floor.IsFinalFloor ? "final" : "floor";
        }
        Append(
            "D09",
            new
            {
                EncounterId = encounter.Id,
                FloorNumber = floor.Index + 1,
                RoomKey = RoomKey(floor.Index + 1, encounter.RoomId),
                HeroId = heroId,
                InitiatorHeroId = heroId,
                encounter.ContactHeroId,
                Trigger = DungeonContract.Name(encounter.Trigger),
                GuardianRole = guardian,
                Mobs = pack,
            }
        );
    }

    public void Chest(
        OpenChestCommand command,
        RunParticipant opener,
        DungeonElement chest,
        ChestLoot loot
    )
    {
        Append(
            "D05",
            new
            {
                opener.HeroId,
                OpenerHeroId = opener.HeroId,
                OpenerPlayerId = opener.PlayerId,
                FloorNumber = run.CurrentFloor + 1,
                RoomKey = RoomKey(run.CurrentFloor + 1, chest.RoomId),
                command.CommandId,
                ChestId = chest.Id,
                loot.RewardId,
                RewardCommandId = ChestRewardCause.For(run.Id, run.CurrentFloor, chest.Id),
            }
        );
    }

    public void Effect(
        RunParticipant hero,
        Guid useId,
        HeroMaximums maximums,
        int hpBefore,
        int manaBefore,
        DateTimeOffset? debitedAt
    ) =>
        Append(
            "D11",
            new
            {
                EffectId = Guid.NewGuid(),
                hero.HeroId,
                FloorNumber = run.CurrentFloor + 1,
                SourceKind = "consumable",
                UseId = useId,
                DebitedAt = debitedAt?.UtcDateTime,
                HpBefore = hpBefore,
                HpAfter = hero.CurrentHp ?? maximums.Hp,
                ManaBefore = manaBefore,
                ManaAfter = hero.CurrentMana ?? maximums.Mana,
            }
        );
}
