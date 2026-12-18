using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using MediatR;
using ILogger = Serilog.ILogger;

namespace Dungeon.Application.Features.DungeonRunUseCase.ExpireDungeonRunReservations;

public sealed class ExpireDungeonRunReservationsCommandHandler(
    IDungeonRunRepository dungeonRunRepository,
    IClock clock,
    ILogger logger
) : IRequestHandler<ExpireDungeonRunReservationsCommand, IReadOnlyList<Guid>>
{
    public async Task<IReadOnlyList<Guid>> Handle(
        ExpireDungeonRunReservationsCommand request,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.BatchSize);

        IReadOnlyList<Guid> expired = await dungeonRunRepository.ExpireReservationsAsync(
            clock.UtcNow,
            request.BatchSize,
            cancellationToken
        );

        // A warning: each one is a start Player did not complete (crash, failed commit, lost
        // answer), worth an alert if it keeps happening.
        foreach (Guid runId in expired)
        {
            logger.Warning(
                "Reservation of dungeon run {DungeonId} expired before its party joined: the run is abandoned and its heroes are free.",
                runId
            );
        }

        return expired;
    }
}
