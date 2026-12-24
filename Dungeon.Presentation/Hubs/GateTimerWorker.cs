using Dungeon.Application.Features.DungeonRunUseCase.CloseGate;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ILogger = Serilog.ILogger;

namespace Dungeon.Presentation.Hubs;

/// <summary>
/// Takes the party down when the countdown of the gate is over, without waiting for a step
/// (ADR-GLOB-013): a hero who never comes does not hold the others. Every instance runs it; the
/// row version lets one save and the other skip, and a run already down is not due any more.
/// </summary>
public sealed class GateTimerWorker(
    IServiceScopeFactory scopeFactory,
    IHubContext<DungeonHub, IDungeonClient> hub,
    ILogger logger
) : BackgroundService
{
    private const int BatchSize = 50;
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Tick);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await CloseDueGatesAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.Error(exception, "The gate timer could not look for due gates.");
            }
        }
    }

    /// <returns>How many parties went down.</returns>
    public async Task<int> CloseDueGatesAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> due;
        await using (AsyncServiceScope scope = scopeFactory.CreateAsyncScope())
        {
            due = await scope
                .ServiceProvider.GetRequiredService<IDungeonRunRepository>()
                .ListGateDueAsync(
                    scope.ServiceProvider.GetRequiredService<IClock>().UtcNow,
                    BatchSize,
                    cancellationToken
                );
        }

        int closed = 0;
        foreach (Guid runId in due)
        {
            if (await CloseAsync(runId, cancellationToken))
            {
                closed++;
            }
        }

        return closed;
    }

    private async Task<bool> CloseAsync(Guid runId, CancellationToken cancellationToken)
    {
        // One scope per run: a failure on one never carries over to the next.
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        try
        {
            ISender sender = scope.ServiceProvider.GetRequiredService<ISender>();
            if (!await sender.Send(new CloseGateCommand(runId), cancellationToken))
            {
                return false;
            }

            GetDungeonRunByIdResult snapshot = await sender.Send(
                new GetDungeonRunByIdQuery(runId),
                cancellationToken
            );
            await hub.Clients.Group(DungeonHub.GroupName(runId)).DungeonStateChanged(snapshot);
            logger.Information(
                "Dungeon run {RunId}: the gate countdown is over, the party goes down.",
                runId
            );
            return true;
        }
        catch (DbUpdateConcurrencyException exception)
        {
            logger.Debug(
                exception,
                "Dungeon run {RunId} changed while its gate closed; skipped.",
                runId
            );
            return false;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.Error(exception, "Dungeon run {RunId}: the gate could not be closed.", runId);
            return false;
        }
    }
}
