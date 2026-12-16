using Dungeon.Application.Features.DungeonRunUseCase.CreateDungeonRun;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using MediatR;
using ILogger = Serilog.ILogger;

namespace Dungeon.Application.Features.DungeonRunUseCase.ConfirmDungeonRunReservation;

public sealed class ConfirmDungeonRunReservationCommandHandler(
    IDungeonRunRepository dungeonRunRepository,
    IClock clock,
    ILogger logger
) : IRequestHandler<ConfirmDungeonRunReservationCommand>
{
    public async Task Handle(
        ConfirmDungeonRunReservationCommand request,
        CancellationToken cancellationToken
    )
    {
        DungeonRun run = await dungeonRunRepository.GetRequiredAsync(
            request.RunId,
            cancellationToken
        );

        // Throws when the reservation expired first: the join is refused, the heroes are free.
        if (!run.ConfirmReservation(clock.UtcNow))
        {
            return;
        }

        // Announced only now: a run nobody joins never reaches the other services, so its
        // expiry needs no compensating event.
        dungeonRunRepository.AddOutboxMessage(
            DungeonRunStartedMessage.Create(
                run,
                run.Participants.ToDictionary(
                    participant => participant.HeroId,
                    participant => participant.PlayerId!.Value
                )
            )
        );
        logger.Information(
            "Party confirmed dungeon run {DungeonId} of game session {GameSessionId}.",
            run.Id,
            run.GameSessionId
        );
    }
}
