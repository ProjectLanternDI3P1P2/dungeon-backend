using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using MediatR;

namespace Dungeon.Application.Features.DungeonRunUseCase.CloseGate;

public sealed class CloseGateCommandHandler(
    IDungeonRunRepository dungeonRunRepository,
    IDungeonProvider dungeonProvider,
    IClock clock
) : IRequestHandler<CloseGateCommand, bool>
{
    public async Task<bool> Handle(CloseGateCommand request, CancellationToken cancellationToken)
    {
        await dungeonRunRepository.LockAsync(request.RunId, cancellationToken);
        DungeonRun run = await dungeonRunRepository.GetRequiredAsync(
            request.RunId,
            cancellationToken
        );
        return run.ApplyGateDeadline(clock.UtcNow, dungeonProvider.Get(run));
    }
}
