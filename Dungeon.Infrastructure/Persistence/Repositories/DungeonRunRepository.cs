using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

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

    public async Task<IReadOnlyList<Guid>> ListGateDueAsync(
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken
    ) =>
        await dbContext
            .DungeonRuns.AsNoTracking()
            .Where(run => run.GateDeadline <= now && run.Status == DungeonRunStatus.Active)
            .OrderBy(run => run.GateDeadline)
            .Take(limit)
            .Select(run => run.Id)
            .ToListAsync(cancellationToken);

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
        var runs = await dbContext
            .DungeonRuns.AsNoTracking()
            .Where(run =>
                run.Status == DungeonRunStatus.Active
                && EF.Property<List<Guid>>(run, HeroIdsField).Any(heroId => wanted.Contains(heroId))
            )
            .Select(run => new
            {
                Party = EF.Property<List<Guid>>(run, HeroIdsField),
                Present = run.Participants.Select(participant => participant.HeroId).ToList(),
            })
            .ToListAsync(cancellationToken);

        // A hero that left its run is free; a run stored without a roster only has the party.
        return
        [
            .. runs.SelectMany(run => run.Present.Count > 0 ? run.Present : run.Party)
                .Intersect(wanted),
        ];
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

        // A run read earlier in this scope (the snapshot before a call to Combat) would come back
        // as it was then: forget what is read only, so that the next read sees what was waited for.
        foreach (
            EntityEntry entry in dbContext
                .ChangeTracker.Entries()
                .Where(entry => entry.State == EntityState.Unchanged)
                .ToList()
        )
        {
            entry.State = EntityState.Detached;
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

    public void Record(RunObservation observation) => dbContext.RunObservations.Add(observation);

    public async Task<IReadOnlyList<string>> ReadObservationsAsync(
        Guid runId,
        CancellationToken cancellationToken
    ) =>
        await dbContext
            .RunObservations.Where(row => row.RunId == runId)
            .OrderBy(row => row.Id)
            .Select(row => row.Data)
            .ToListAsync(cancellationToken);

    public void AddOutboxMessage(OutboxMessage message) => dbContext.OutboxMessages.Add(message);

    public async Task AddAsync(DungeonRun dungeonRun, CancellationToken cancellationToken)
    {
        await dbContext.DungeonRuns.AddAsync(dungeonRun, cancellationToken);
    }
}
