using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.ValueObjects;
using Leaderboard.Contracts.Collection.V1;

namespace Dungeon.Application.Features.DungeonRunUseCase;

/// <summary>
/// <c>dungeon.dungeon-run-ended.v1</c>: Player closes the game session of the run, Leaderboard
/// collects the outcome (ADR-GLOB-011).
/// </summary>
internal static class DungeonRunEndedMessage
{
    private const string EventType = "dungeon.dungeon-run-ended";

    /// <summary>
    /// The message to store in the outbox when <paramref name="run"/> has just left
    /// <see cref="DungeonRunStatus.Active"/>; null when there is nothing to publish.
    /// </summary>
    public static OutboxMessage? WhenEnded(
        DungeonRunStatus statusBefore,
        DungeonRun run,
        DateTimeOffset endedAt,
        IReadOnlyList<HeroFinalState> combatants
    )
    {
        if (statusBefore != DungeonRunStatus.Active || run.Status == DungeonRunStatus.Active)
            return null;

        // Sandbox runs and runs started by older Player clients cannot name their players.
        if (
            run.Participants.Count == 0
            || run.Participants.Any(participant => participant.PlayerId is null)
        )
            return null;

        // The winners are the survivors of the last boss fight. Player also checks
        // membership at endedAt and retains the complete history of the starting party.
        IEnumerable<RunParticipant> participants = run.Participants;
        if (run.Status == DungeonRunStatus.Won)
        {
            HashSet<Guid> survivors =
            [
                .. combatants.Where(hero => hero.IsStanding).Select(hero => hero.HeroId),
            ];
            participants = participants.Where(member => survivors.Contains(member.HeroId));
        }

        return RunCollectionEvent.Create(run, endedAt, EventType, envelope =>
            envelope.DungeonRunEnded = new DungeonRunEnded
            {
                DungeonId = run.Id.ToString("D"),
                GameSessionId = run.GameSessionId.ToString("D"),
                Outcome = run.Status switch
                {
                    DungeonRunStatus.Won => RunOutcome.Won,
                    DungeonRunStatus.Lost => RunOutcome.Lost,
                    DungeonRunStatus.Abandoned => RunOutcome.Abandoned,
                    _ => throw new InvalidOperationException(
                        $"Run status '{run.Status}' is not an end."
                    ),
                },
                FinalFloorNumber = (uint)(run.CurrentFloor + 1),
                Participants = { participants.Select(RunCollectionEvent.ActorOf) },
            }
        );
    }
}
