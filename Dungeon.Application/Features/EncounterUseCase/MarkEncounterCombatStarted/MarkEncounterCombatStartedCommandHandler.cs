using Dungeon.Application.Features.DungeonRunUseCase;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using MediatR;

namespace Dungeon.Application.Features.EncounterUseCase.MarkEncounterCombatStarted;

public sealed class MarkEncounterCombatStartedCommandHandler(
    IDungeonRunRepository repository,
    IClock clock
) : IRequestHandler<MarkEncounterCombatStartedCommand>
{
    public async Task Handle(
        MarkEncounterCombatStartedCommand request,
        CancellationToken cancellationToken
    )
    {
        await repository.LockAsync(request.RunId, cancellationToken);
        DungeonRun run = await repository.GetRequiredAsync(request.RunId, cancellationToken);
        run.MarkEncounterCombatStarted(
            request.EncounterId,
            request.CombatId,
            request.StartedAt ?? clock.UtcNow,
            request.StartedAt.HasValue,
            request.IsSimulated
        );
    }
}
