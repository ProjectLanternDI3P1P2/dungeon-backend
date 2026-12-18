using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Dungeon.Infrastructure.Persistence.Repositories;

public sealed class DungeonRunRepository(DungeonDbContext dbContext) : IDungeonRunRepository
{
    private const string HeroIdsField = "_heroIds";

    public async Task<DungeonRun?> GetByIdAsync(Guid runId, CancellationToken cancellationToken)
    {
        return await dbContext
            .DungeonRuns.Include(run => run.OpenedChests)
            .SingleOrDefaultAsync(run => run.Id == runId, cancellationToken);
    }

    public async Task<DungeonRun?> FindLatestBySeedAsync(
        Seed seed,
        CancellationToken cancellationToken
    )
    {
        return await dbContext
            .DungeonRuns.AsNoTracking()
            .Where(run => run.Seed == seed)
            .OrderByDescending(run => run.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<DungeonRun?> FindByGameSessionIdAsync(
        Guid gameSessionId,
        CancellationToken cancellationToken
    )
    {
        return await dbContext
            .DungeonRuns.Include(run => run.OpenedChests)
            .AsNoTracking()
            .Where(run => run.GameSessionId == gameSessionId)
            .OrderByDescending(run => run.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> FindHeroesInActiveRunAsync(
        IReadOnlyCollection<Guid> heroIds,
        CancellationToken cancellationToken
    )
    {
        if (heroIds.Count == 0)
        {
            return [];
        }

        Guid[] wanted = [.. heroIds];
        List<List<Guid>> parties = await dbContext
            .DungeonRuns.AsNoTracking()
            .Where(run =>
                run.Status == DungeonRunStatus.Active
                && EF.Property<List<Guid>>(run, HeroIdsField).Any(heroId => wanted.Contains(heroId))
            )
            .Select(run => EF.Property<List<Guid>>(run, HeroIdsField))
            .ToListAsync(cancellationToken);

        return [.. parties.SelectMany(party => party).Intersect(wanted)];
    }

    public async Task<IReadOnlyList<Guid>> ExpireReservationsAsync(
        DateTimeOffset now,
        int batchSize,
        CancellationToken cancellationToken
    )
    {
        // One statement: PostgreSQL checks the conditions again on each row it locks, so a
        // run confirmed by a concurrent join is skipped. SKIP LOCKED lets two instances share
        // the work. The confirmation side checks Status as a concurrency token, so a join
        // that loses the race is refused instead of confirming an abandoned run.
        // The batch is a MATERIALIZED CTE: as an IN (subquery), PostgreSQL may run the
        // subquery more than once, and with SKIP LOCKED each run can pick other rows, so the
        // batch could exceed its limit.
        string abandoned = nameof(DungeonRunStatus.Abandoned);
        string active = nameof(DungeonRunStatus.Active);
        List<Guid> expired = await dbContext
            .Database.SqlQuery<Guid>(
                $"""
                WITH due AS MATERIALIZED (
                    SELECT "DungeonRunId" FROM "DungeonRuns"
                    WHERE "Status" = {active}
                      AND "ConfirmedAt" IS NULL
                      AND "ReservedUntil" <= {now}
                    ORDER BY "ReservedUntil"
                    LIMIT {batchSize}
                    FOR UPDATE SKIP LOCKED
                )
                UPDATE "DungeonRuns" AS run SET "Status" = {abandoned}
                FROM due
                WHERE run."DungeonRunId" = due."DungeonRunId"
                  AND run."Status" = {active}
                  AND run."ConfirmedAt" IS NULL
                RETURNING run."DungeonRunId" AS "Value"
                """
            )
            .ToListAsync(cancellationToken);
        return expired;
    }

    public async Task LockGameSessionAsync(Guid gameSessionId, CancellationToken cancellationToken)
    {
        if (dbContext.Database.IsNpgsql())
        {
            // A session can be started under different command IDs. Serialize the lookup and
            // insert without changing the existing data, which may contain older duplicate runs.
            await dbContext.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({gameSessionId.ToString("D")}, 0))",
                cancellationToken
            );
        }
    }

    public async Task LockAsync(Guid runId, CancellationToken cancellationToken)
    {
        if (dbContext.Database.IsNpgsql())
        {
            await dbContext.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM \"DungeonRuns\" WHERE \"DungeonRunId\" = {runId} FOR UPDATE",
                cancellationToken
            );
        }
    }

    public async Task<bool> TryRegisterCommandAsync(
        DungeonCommandReceipt receipt,
        CancellationToken cancellationToken
    )
    {
        if (dbContext.Database.IsNpgsql())
        {
            // Held by the MediatR command transaction until both the receipt and the run
            // commit. A retry in another pod then sees the committed receipt.
            string key = $"dungeon-command:{receipt.RunId:D}:{receipt.CommandId:D}";
            await dbContext.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))",
                cancellationToken
            );
        }

        DungeonCommandReceipt? existing = await dbContext.DungeonCommandReceipts.FindAsync(
            [receipt.RunId, receipt.CommandId],
            cancellationToken
        );
        if (existing is null)
        {
            dbContext.DungeonCommandReceipts.Add(receipt);
            return true;
        }

        if (existing.Request != receipt.Request)
        {
            throw new DungeonCommandIdConflictException(receipt.CommandId);
        }

        return false;
    }

    public void AddOutboxMessage(OutboxMessage message) => dbContext.OutboxMessages.Add(message);

    public async Task AddAsync(DungeonRun dungeonRun, CancellationToken cancellationToken)
    {
        await dbContext.DungeonRuns.AddAsync(dungeonRun, cancellationToken);
    }
}
