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
    /// Serializes the commands of a run that must see each other, such as two players opening the
    /// same chest: held until the command transaction ends.
    /// </summary>
    Task LockRunAsync(Guid runId, CancellationToken cancellationToken);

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
