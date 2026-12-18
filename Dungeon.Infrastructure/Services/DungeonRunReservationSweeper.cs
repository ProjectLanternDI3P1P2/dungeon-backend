using Dungeon.Application.Features.DungeonRunUseCase.ExpireDungeonRunReservations;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Dungeon.Infrastructure.Services;

/// <summary>
/// Compensates the starts Player did not complete: abandons the reserved runs nobody of the
/// party joined in time, which frees their heroes. Every instance may run it; SKIP LOCKED
/// keeps two of them from abandoning the same run twice.
/// </summary>
internal sealed class DungeonRunReservationSweeper(
    IServiceScopeFactory scopeFactory,
    IOptions<DungeonRunReservationOptions> options,
    ILogger<DungeonRunReservationSweeper> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        DungeonRunReservationOptions settings = options.Value;
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(settings.SweepIntervalSeconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                // A full batch may hide more expired runs: keep going until one comes back short.
                int abandoned;
                do
                {
                    await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
                    abandoned = (
                        await scope
                            .ServiceProvider.GetRequiredService<ISender>()
                            .Send(
                                new ExpireDungeonRunReservationsCommand(settings.BatchSize),
                                stoppingToken
                            )
                    ).Count;
                } while (abandoned == settings.BatchSize);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Retried on the next tick: a reservation only expires later, never wrongly.
                logger.LogWarning(exception, "Dungeon run reservation sweep failed");
            }
        }
    }
}
