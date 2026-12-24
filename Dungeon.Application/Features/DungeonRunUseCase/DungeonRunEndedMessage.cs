using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.ValueObjects;
using Google.Protobuf.WellKnownTypes;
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
        IReadOnlyList<HeroFinalState> combatants,
        Guid? terminalCombatId = null
    )
    {
        if (statusBefore != DungeonRunStatus.Active || run.Status == DungeonRunStatus.Active)
            return null;

        // Sandbox runs and runs started by older Player clients cannot name their players.
        if (!run.HasRoster || run.Participants.Any(participant => participant.PlayerId is null))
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

        // The winners keep their existing meaning. Evidence covers the entire original party.
        var evidence = new DungeonRunEnded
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
            CompletionRevision = 1,
            CoverageId = Guid.NewGuid().ToString("D"),
            CoverageStart = Timestamp.FromDateTimeOffset(run.StartedAt),
            Complete = true,
        };
        // When everyone left there is no live participant to anchor the event.
        // The last leavers identify this abandonment, never winners or eligible heroes.
        if (run.Participants.Count == 0)
        {
            foreach (var departure in run.Departures.Where(d => d.LeftAt == endedAt))
                evidence.Participants.Add(
                    new Actor
                    {
                        HeroId = departure.HeroId.ToString("D"),
                        PlayerId = departure.PlayerId.ToString("D"),
                    }
                );
            if (evidence.Participants.Count == 0)
                return null;
        }
        if (run.Encounters.Any(e => e.IsSimulated is true))
            evidence.IsSimulated = true;
        else if (run.Encounters.All(e => e.IsSimulated is false))
            evidence.IsSimulated = false;
        if (terminalCombatId is { } combatId)
            evidence.TerminalCombatId = combatId.ToString("D");

        foreach (Guid heroId in run.HeroIds)
        {
            var hero = new FinalHero { HeroId = heroId.ToString("D") };
            if (run.Departures.SingleOrDefault(d => d.HeroId == heroId) is { } departure)
            {
                hero.PresenceUntil = Timestamp.FromDateTimeOffset(departure.LeftAt);
                hero.FinalState = "left";
                hero.ExitReason = "left";
            }
            else if (run.Participants.SingleOrDefault(p => p.HeroId == heroId) is { } member)
            {
                hero.PresenceUntil = Timestamp.FromDateTimeOffset(endedAt);
                bool down =
                    member.IsGhost || combatants.Any(c => c.HeroId == heroId && !c.IsStanding);
                hero.FinalState = down ? "ko" : "standing";
                if (down)
                    hero.ExitReason = "ko";
            }
            else
            {
                // A pre-migration departure has no reliable timestamp.
                hero.FinalState = "unknown";
                evidence.Complete = false;
            }
            evidence.Evidence.Add(hero);
        }

        return RunCollectionEvent.Create(run, endedAt, EventType, envelope =>
            envelope.DungeonRunEnded = evidence
        );
    }
}
