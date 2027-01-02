using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Progression.Combat.V1;

namespace Dungeon.Application.Features.EncounterUseCase.ResolveEncounter;

/// <summary>One Reward input per accepted combat, independent of kills and loot eligibility.</summary>
public static class CombatResolvedMessage
{
    public const string RoutingKey = "dungeon.combat-resolved.v1";

    public static OutboxMessage? Create(
        DungeonRun run,
        RunEncounter encounter,
        ResolveEncounterCommand report,
        DateTimeOffset resolvedAt
    )
    {
        // Combat reports the fighters it recorded when the fight began, including knocked-out
        // heroes. Use the run solely to resolve their owners. Older clients may lack owners.
        var owners = run.Participants.ToDictionary(hero => hero.HeroId, hero => hero.PlayerId);
        if (report.Heroes.Any(hero => owners[hero.HeroId] is null))
            return null;

        Guid messageId = Guid.NewGuid();
        var result = new CombatResolved
        {
            MessageId = messageId.ToString("D"),
            CombatId = report.CombatId.ToString("D"),
            RunId = run.Id.ToString("D"),
            GameSessionId = run.GameSessionId.ToString("D"),
            EncounterId = encounter.Id.ToString("D"),
            ResolutionSeq = (uint)
                run.Encounters.Count(item => item.Status == EncounterStatus.Resolved),
            TimeOrigin = report.EndedAt.HasValue ? "combat" : "acceptance",
            CombatEndedAt = report.EndedAt is { } endedAt
                ? Timestamp.FromDateTimeOffset(endedAt)
                : null,
            DungeonLevel = run.DungeonLevel,
            Floor = encounter.Floor + 1,
            OccurredAt = Timestamp.FromDateTimeOffset(resolvedAt),
            Won = report.Outcome == EncounterOutcome.Won,
            PartySize = Math.Max(run.HeroIds.Count, report.Heroes.Count),
            Participants =
            {
                report.Heroes.Select(hero => new CombatParticipant
                {
                    HeroId = hero.HeroId.ToString("D"),
                    PlayerId = owners[hero.HeroId]!.Value.ToString("D"),
                    KnockedOut = !hero.IsStanding,
                    StateKnown = true,
                    HpEnd = hero.IsStanding ? hero.CurrentHp : 0,
                    ManaEnd = Math.Max(0, hero.CurrentMana),
                }),
            },
        };

        if (encounter.CombatStartVerified is true && encounter.CombatStartedAt is { } start)
            result.CombatStartedAt = Timestamp.FromDateTimeOffset(start);
        if (encounter.IsSimulated is { } simulated)
            result.IsSimulated = simulated;
        if (result.Won && result.HasIsSimulated && !result.IsSimulated)
        {
            // Only a victory settles the entire frozen pack. Map IDs repeat on a seed replay.
            foreach (var id in encounter.MobElementIds)
                result.DefeatedMonsters.Add(new DefeatedMonster { ElementId = id.ToString("D") });
            if (encounter.BossElementId is { } boss)
            {
                var guardian = new DefeatedMonster
                {
                    ElementId = boss.ToString("D"),
                    IsBoss = true,
                    IsFinalGuardian = encounter.Floor + 1 == run.FloorCount,
                };
                if (report.DefeatedDefinitions.TryGetValue(boss, out var definition))
                    guardian.MonsterDefinitionId = definition.ToString("D");
                result.DefeatedMonsters.Add(guardian);
            }
        }

        return new OutboxMessage
        {
            MessageId = messageId,
            RoutingKey = RoutingKey,
            OccurredAt = resolvedAt,
            Body = result.ToByteArray(),
        };
    }
}
