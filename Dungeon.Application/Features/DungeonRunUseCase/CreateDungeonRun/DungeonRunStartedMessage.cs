using Dungeon.Domain.Entities;
using Leaderboard.Contracts.Collection.V1;

namespace Dungeon.Application.Features.DungeonRunUseCase.CreateDungeonRun;

internal static class DungeonRunStartedMessage
{
    private const string EventType = "dungeon.dungeon-run-started";

    public static OutboxMessage Create(DungeonRun run)
    {
        if (run.Participants.Count != run.HeroIds.Count)
            throw new InvalidOperationException("The full starting party is required.");

        return RunCollectionEvent.Create(run, run.StartedAt, EventType, envelope =>
            envelope.DungeonRunStarted = new DungeonRunStarted
            {
                DungeonId = run.Id.ToString("D"),
                GameSessionId = run.GameSessionId.ToString("D"),
                InitialFloorNumber = (uint)(run.CurrentFloor + 1),
                Participants = { run.Participants.Select(RunCollectionEvent.ActorOf) },
            }
        );
    }
}
