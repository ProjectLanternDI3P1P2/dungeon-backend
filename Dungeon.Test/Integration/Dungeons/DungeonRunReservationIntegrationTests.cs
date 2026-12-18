using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.ValueObjects;
using Dungeon.Infrastructure.Persistence;
using Dungeon.Infrastructure.Persistence.Repositories;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Dungeon.Test.Integration.Dungeons;

/// <summary>
/// The saga that starts a run, against PostgreSQL and its migrations: the sweep abandons the
/// reservations nobody confirmed, frees their heroes, and never races a confirmation.
/// </summary>
public sealed class DungeonRunReservationIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private TestDatabase? database;

    public async ValueTask InitializeAsync()
    {
        database = await TestDatabase.CreateAsync(
            $"dungeon_test_run_reservation_{Guid.NewGuid():N}"
        );
    }

    public async ValueTask DisposeAsync()
    {
        if (database is not null)
            await database.DisposeAsync();
    }

    [Fact]
    public async Task ExpireReservations_PastTheDeadline_AbandonsTheRunAndFreesItsHeroes()
    {
        // Arrange: Player never committed its session, so nobody joins.
        Guid hero = Guid.NewGuid();
        DungeonRun run = await SaveAsync(Reserved(hero));

        // Act
        IReadOnlyList<Guid> expired = await ExpireAsync(Now.AddMinutes(6));

        // Assert
        expired.Should().Equal(run.Id);
        await using DungeonDbContext reading = NewContext();
        DungeonRun stored = (
            await new DungeonRunRepository(reading).GetByIdAsync(
                run.Id,
                TestContext.Current.CancellationToken
            )
        )!;
        stored.Status.Should().Be(DungeonRunStatus.Abandoned);
        stored.HasReservationExpired.Should().BeTrue();
        (
            await new DungeonRunRepository(reading).FindHeroesInActiveRunAsync(
                [hero],
                TestContext.Current.CancellationToken
            )
        )
            .Should()
            .BeEmpty();
    }

    [Fact]
    public async Task ExpireReservations_ConfirmedNotDueOrNeverReserved_LeavesThemPlaying()
    {
        // Arrange
        DungeonRun confirmed = Reserved(Guid.NewGuid());
        confirmed.ConfirmReservation(Now.AddMinutes(1));
        await SaveAsync(confirmed);
        DungeonRun notDue = await SaveAsync(Reserved(Guid.NewGuid(), Now.AddMinutes(30)));
        DungeonRun neverReserved = await SaveAsync(
            DungeonRun.Start(
                Guid.NewGuid(),
                Guid.NewGuid(),
                DungeonTestData.Generate(DungeonTestData.ReferenceSeed),
                Now,
                [new PartyMember(Guid.NewGuid(), Guid.NewGuid())]
            )
        );

        // Act
        IReadOnlyList<Guid> expired = await ExpireAsync(Now.AddMinutes(6));

        // Assert
        expired.Should().BeEmpty();
        await using DungeonDbContext reading = NewContext();
        (
            await reading
                .DungeonRuns.Where(run =>
                    run.Id == confirmed.Id || run.Id == notDue.Id || run.Id == neverReserved.Id
                )
                .Select(run => run.Status)
                .ToListAsync(TestContext.Current.CancellationToken)
        )
            .Should()
            .AllBeEquivalentTo(DungeonRunStatus.Active);
    }

    [Fact]
    public async Task ExpireReservations_MoreThanABatch_AbandonsOneBatchAtATime()
    {
        // Arrange
        for (int i = 0; i < 3; i++)
            await SaveAsync(Reserved(Guid.NewGuid()));

        // Act
        IReadOnlyList<Guid> first = await ExpireAsync(Now.AddMinutes(6), batchSize: 2);
        IReadOnlyList<Guid> second = await ExpireAsync(Now.AddMinutes(6), batchSize: 2);

        // Assert
        first.Should().HaveCount(2);
        second.Should().ContainSingle();
        first.Should().NotContain(second);
    }

    [Fact]
    public async Task ConfirmReservation_LosingTheRaceToTheSweep_FailsInsteadOfReviving()
    {
        // Arrange: a member joins just as the sweep abandons the run.
        DungeonRun run = await SaveAsync(Reserved(Guid.NewGuid()));
        await using DungeonDbContext joining = NewContext();
        DungeonRun loaded = (
            await new DungeonRunRepository(joining).GetByIdAsync(
                run.Id,
                TestContext.Current.CancellationToken
            )
        )!;
        await ExpireAsync(Now.AddMinutes(6));

        // Act: the join read the run while it was still active.
        loaded.ConfirmReservation(Now.AddMinutes(6)).Should().BeTrue();
        Func<Task> save = () => joining.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Assert: Status is a concurrency token, so the abandoned run stays abandoned.
        await save.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }

    private DungeonDbContext NewContext() =>
        new(
            new DbContextOptionsBuilder<DungeonDbContext>()
                .UseNpgsql(database!.ConnectionString)
                .Options
        );

    private static DungeonRun Reserved(Guid heroId, DateTimeOffset? deadline = null)
    {
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            DungeonTestData.Generate(DungeonTestData.ReferenceSeed),
            Now,
            [new PartyMember(Guid.NewGuid(), heroId)]
        );
        run.Reserve(deadline ?? Now.AddMinutes(5));
        return run;
    }

    private async Task<DungeonRun> SaveAsync(DungeonRun run)
    {
        await using DungeonDbContext context = NewContext();
        await new DungeonRunRepository(context).AddAsync(
            run,
            TestContext.Current.CancellationToken
        );
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return run;
    }

    private async Task<IReadOnlyList<Guid>> ExpireAsync(DateTimeOffset now, int batchSize = 100)
    {
        await using DungeonDbContext context = NewContext();
        return await new DungeonRunRepository(context).ExpireReservationsAsync(
            now,
            batchSize,
            TestContext.Current.CancellationToken
        );
    }
}
