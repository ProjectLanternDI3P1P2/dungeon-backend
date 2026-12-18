using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Repositories;

namespace Dungeon.Application.Features.DungeonRunUseCase;

/// <summary>Shared by every use case that acts on an existing run.</summary>
internal static class DungeonRunLookup
{
    public static async Task<DungeonRun> GetRequiredAsync(
        this IDungeonRunRepository dungeonRunRepository,
        Guid runId,
        CancellationToken cancellationToken
    ) =>
        await dungeonRunRepository.GetByIdAsync(runId, cancellationToken)
        ?? throw new KeyNotFoundException($"Dungeon run not found with RunId '{runId}'.");

    /// <summary>The dungeon of a run, rebuilt from the settings and version it was created with.</summary>
    public static GeneratedDungeon Get(this IDungeonProvider dungeonProvider, DungeonRun run) =>
        dungeonProvider.Get(run.Seed, run.Settings, run.GeneratorVersion);

    /// <summary>
    /// The hero of the calling player, or null for a run without a roster: its heroes belong
    /// to no player.
    /// </summary>
    /// <exception cref="NotRunParticipantException">The caller is not in the party.</exception>
    public static async Task<RunParticipant?> FindCallerHeroAsync(
        this IPlayerIdentityClient playerIdentity,
        DungeonRun run,
        string? externalUserId,
        CancellationToken cancellationToken
    )
    {
        if (!run.HasRoster)
            return null;

        if (
            string.IsNullOrWhiteSpace(externalUserId)
            || await playerIdentity.ResolvePlayerIdAsync(externalUserId, cancellationToken)
                is not { } playerId
        )
            throw new NotRunParticipantException(run.Id);

        var matches = run.Participants.Where(member => member.PlayerId == playerId).ToArray();
        return matches.Length == 1 ? matches[0] : throw new NotRunParticipantException(run.Id);
    }
}
