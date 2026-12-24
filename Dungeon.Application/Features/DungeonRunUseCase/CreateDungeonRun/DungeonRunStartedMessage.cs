using Dungeon.Application.Statistics;
using Dungeon.Domain.Entities;
using Google.Protobuf;
using Leaderboard.Contracts.Collection.V1;
using StartingHero = Dungeon.Application.Statistics.StartingHero;

namespace Dungeon.Application.Features.DungeonRunUseCase.CreateDungeonRun;

internal static class DungeonRunStartedMessage
{
    private const string EventType = "dungeon.dungeon-run-started";

    public static OutboxMessage Create(DungeonRun run, CreateDungeonRunCommand request)
    {
        if (run.Participants.Count != run.HeroIds.Count)
            throw new InvalidOperationException("The full starting party is required.");

        var fields = new StartedFields
        {
            DungeonLevel = (uint)run.DungeonLevel,
            GeneratorVersion = (uint)run.GeneratorVersion,
            RulesetVersion = "1",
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
        {
            envelope.DungeonRunStarted = new DungeonRunStarted
            {
                DungeonId = run.Id.ToString("D"),
                GameSessionId = run.GameSessionId.ToString("D"),
                InitialFloorNumber = (uint)(run.CurrentFloor + 1),
                Participants = { run.Participants.Select(RunCollectionEvent.ActorOf) },
            };
            envelope.DungeonRunStarted.MergeFrom(fields.ToByteArray());
        });
    }
}
