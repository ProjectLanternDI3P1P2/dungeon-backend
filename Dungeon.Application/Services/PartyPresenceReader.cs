using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Services;

namespace Dungeon.Application.Services;

/// <summary>The party of a run with the presence of each member, for the snapshot.</summary>
public sealed class PartyPresenceReader(
    IRunPresenceStore store,
    IClock clock,
    PresenceRules? rules = null
)
{
    public async Task<IReadOnlyList<PartyMemberResult>> ReadAsync(
        DungeonRun run,
        CancellationToken cancellationToken
    )
    {
        List<RunParticipant> members =
        [
            .. run.Participants.Where(member => member.PlayerId is not null),
        ];
        if (members.Count == 0)
        {
            return [];
        }

        Dictionary<Guid, PlayerPresenceRecord> records = (
            await store.GetAsync(run.Id, cancellationToken)
        ).ToDictionary(record => record.PlayerId);
        DateTimeOffset now = clock.UtcNow;

        return
        [
            .. members.Select(member => new PartyMemberResult(
                member.PlayerId!.Value,
                member.HeroId,
                PartyPresence.Of(
                    records.GetValueOrDefault(member.PlayerId.Value),
                    now,
                    rules ?? PresenceRules.Default
                )
            )),
        ];
    }
}
