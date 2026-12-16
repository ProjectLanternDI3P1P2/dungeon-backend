using Dungeon.Application.Ports;
using Dungeon.Infrastructure.Persistence.Presence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Dungeon.Infrastructure.Persistence.Repositories;

/// <summary>
/// Presence of the party in Postgres, shared by every hub instance. Each call saves at once: a
/// connection is not part of a game command.
/// </summary>
public sealed class RunPresenceRepository(DungeonDbContext dbContext) : IRunPresenceStore
{
    public async Task<PlayerPresenceRecord?> ConnectAsync(
        Guid runId,
        Guid playerId,
        string connectionId,
        DateTimeOffset connectedAt,
        CancellationToken cancellationToken
    )
    {
        await using IDbContextTransaction transaction = await LockAsync(
            runId,
            playerId,
            cancellationToken
        );
        PlayerPresenceRecord? before = await FindAsync(runId, playerId, cancellationToken);

        RunPresence? presence = await dbContext.RunPresence.FindAsync(
            [runId, playerId],
            cancellationToken
        );
        if (presence is null)
        {
            dbContext.RunPresence.Add(new RunPresence { RunId = runId, PlayerId = playerId });
        }
        else
        {
            presence.DisconnectedAt = null;
        }

        if (
            await dbContext.RunConnections.FindAsync([runId, connectionId], cancellationToken)
            is null
        )
        {
            dbContext.RunConnections.Add(
                new RunConnection
                {
                    RunId = runId,
                    PlayerId = playerId,
                    ConnectionId = connectionId,
                    ConnectedAt = connectedAt,
                }
            );
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return before;
    }

    public async Task<bool> DisconnectAsync(
        Guid runId,
        Guid playerId,
        string connectionId,
        DateTimeOffset disconnectedAt,
        CancellationToken cancellationToken
    )
    {
        await using IDbContextTransaction transaction = await LockAsync(
            runId,
            playerId,
            cancellationToken
        );
        await dbContext
            .RunConnections.Where(connection =>
                connection.RunId == runId && connection.ConnectionId == connectionId
            )
            .ExecuteDeleteAsync(cancellationToken);

        bool noneLeft = !await dbContext.RunConnections.AnyAsync(
            connection => connection.RunId == runId && connection.PlayerId == playerId,
            cancellationToken
        );
        if (!noneLeft)
        {
            await transaction.CommitAsync(cancellationToken);
            return false;
        }

        await dbContext
            .RunPresence.Where(presence => presence.RunId == runId && presence.PlayerId == playerId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(presence => presence.DisconnectedAt, disconnectedAt),
                cancellationToken
            );
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<PlayerPresenceRecord>> GetAsync(
        Guid runId,
        CancellationToken cancellationToken
    ) =>
        await dbContext
            .RunPresence.AsNoTracking()
            .Where(presence => presence.RunId == runId)
            .Select(presence => new PlayerPresenceRecord(
                presence.PlayerId,
                dbContext.RunConnections.Any(connection =>
                    connection.RunId == runId && connection.PlayerId == presence.PlayerId
                ),
                presence.DisconnectedAt
            ))
            .ToListAsync(cancellationToken);

    private async Task<PlayerPresenceRecord?> FindAsync(
        Guid runId,
        Guid playerId,
        CancellationToken cancellationToken
    ) =>
        (await GetAsync(runId, cancellationToken)).SingleOrDefault(record =>
            record.PlayerId == playerId
        );

    /// <summary>
    /// A connect and a disconnect of the same player on two instances must not interleave, or
    /// the player could look gone while connected. Each call is its own short transaction.
    /// </summary>
    private async Task<IDbContextTransaction> LockAsync(
        Guid runId,
        Guid playerId,
        CancellationToken cancellationToken
    )
    {
        IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(
            cancellationToken
        );
        string key = $"dungeon-presence:{runId:D}:{playerId:D}";
        await dbContext.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))",
            cancellationToken
        );
        return transaction;
    }
}
