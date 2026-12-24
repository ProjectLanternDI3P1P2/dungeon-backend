using Dungeon.Domain.Entities;
using Dungeon.Domain.ValueObjects;

namespace Dungeon.Domain.Repositories;

public interface IDungeonRunRepository
{
    /// <summary>Returns a tracked run: changes are saved by the command transaction.</summary>
    Task<DungeonRun?> GetByIdAsync(Guid runId, CancellationToken cancellationToken);

    /// <summary>
    /// The most recent run that used this seed. A seed is "known" once a run has used it,
    /// and that run tells which settings and generator version reproduce its dungeon.
    /// </summary>
    Task<DungeonRun?> FindLatestBySeedAsync(Seed seed, CancellationToken cancellationToken);

    /// <summary>
    /// The run of a Player game session (ADR-GLOB-011): a session explores one dungeon.
    /// The most recent one if older data holds several.
    /// </summary>
    Task<DungeonRun?> FindByGameSessionIdAsync(
        Guid gameSessionId,
        CancellationToken cancellationToken
    );

    /// <summary>Those of <paramref name="heroIds"/> already in the party of an active run.</summary>
    Task<IReadOnlyList<Guid>> FindHeroesInActiveRunAsync(
        IReadOnlyCollection<Guid> heroIds,
        CancellationToken cancellationToken
    );

    Task LockGameSessionAsync(Guid gameSessionId, CancellationToken cancellationToken);

    /// <summary>
    /// Makes every other change to the run wait for the end of the current transaction, and
    /// forgets what was read before: call it before reading the run, which then sees the changes
    /// it waited for. Every command that changes a run calls it.
    /// </summary>
    Task LockAsync(Guid runId, CancellationToken cancellationToken);

    /// <summary>
    /// Registers a command in the current transaction. Returns false for a replay of an
    /// accepted command and refuses reuse of its id with a different request.
    /// </summary>
    Task<bool> TryRegisterCommandAsync(
        DungeonCommandReceipt receipt,
        CancellationToken cancellationToken
    );

    /// <summary>Active runs whose gate countdown is over at <paramref name="now"/>, oldest deadline first.</summary>
    Task<IReadOnlyList<Guid>> ListGateDueAsync(
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken
    );

    Task AddAsync(DungeonRun dungeonRun, CancellationToken cancellationToken);

    void Record(RunObservation observation);

    Task<IReadOnlyList<string>> ReadObservationsAsync(
        Guid runId,
        CancellationToken cancellationToken
    );

    void AddOutboxMessage(OutboxMessage message);
}
