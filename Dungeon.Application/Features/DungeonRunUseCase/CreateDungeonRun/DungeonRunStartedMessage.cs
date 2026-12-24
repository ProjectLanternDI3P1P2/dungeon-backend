using System.Security.Cryptography;
using System.Text.Json;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.ValueObjects;
using Leaderboard.Contracts.Collection.V1;

namespace Dungeon.Application.Features.DungeonRunUseCase.CreateDungeonRun;

internal static class DungeonRunStartedMessage
{
    private const string EventType = "dungeon.dungeon-run-started";

    public static OutboxMessage Create(
        DungeonRun run,
        CreateDungeonRunCommand request,
        MobRules mobs,
        EncounterRules encounters
    )
    {
        if (run.Participants.Count != run.HeroIds.Count)
            throw new InvalidOperationException("The full starting party is required.");

        // The schema prefix changes for rule changes that have no configuration field.
        var rules = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                DungeonRun.GateWait,
                Encounters = run.CombatRules(encounters),
                mobs.WanderRadius,
                Kinds = mobs.Kinds.OrderBy(k => k.Key),
            }
        );
        var fields = new DungeonRunStarted
        {
            DungeonId = run.Id.ToString("D"),
            GameSessionId = run.GameSessionId.ToString("D"),
            InitialFloorNumber = (uint)(run.CurrentFloor + 1),
            Participants = { run.Participants.Select(RunCollectionEvent.ActorOf) },
            DungeonLevel = (uint)run.DungeonLevel,
            GeneratorVersion = (uint)run.GeneratorVersion,
            RulesetVersion = "2-" + Convert.ToHexStringLower(SHA256.HashData(rules)),
            FloorCount = (uint)run.FloorCount,
            RoomCount = (uint)run.RoomCount,
        };
        if (request.Origin is { } origin)
            fields.Origin = origin;
        if (request.MatchmakingGroupId is { } groupId)
            fields.MatchmakingGroupId = groupId.ToString("D");
        foreach (HeroAtStart member in request.Roster ?? [])
            fields.Roster.Add(
                new StartingHero
                {
                    HeroId = member.HeroId.ToString("D"),
                    ClassCode = member.ClassCode,
                    DungeonLevelAtStart = member.DungeonLevel,
                    HeroLevelAtStart = member.HeroLevel,
                }
            );

        return RunCollectionEvent.Create(run, run.StartedAt, EventType, envelope =>
            envelope.DungeonRunStarted = fields
        );
    }
}
