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
    /// Abandons, at most <paramref name="batchSize"/> at a time, the active runs whose
    /// reservation passed <paramref name="now"/> unconfirmed, and returns their ids. A run
    /// confirmed in the meantime is never abandoned.
    /// </summary>
    Task<IReadOnlyList<Guid>> ExpireReservationsAsync(
        DateTimeOffset now,
        int batchSize,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Makes every other change to the run wait for the end of the current transaction. Call it
    /// before reading the run, so that the read sees the changes it waited for.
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

    Task AddAsync(DungeonRun dungeonRun, CancellationToken cancellationToken);

    void AddOutboxMessage(OutboxMessage message);
}
