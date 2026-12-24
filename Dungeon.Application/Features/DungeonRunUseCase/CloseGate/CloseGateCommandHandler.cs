using Dungeon.Application.Ports;
using Dungeon.Application.Statistics;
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
        var dungeon = dungeonProvider.Get(run);
        var now = clock.UtcNow;
        int previous = run.CurrentFloor;
        if (!run.ApplyGateDeadline(now, dungeon))
            return false;
        new ExplorationJournal(dungeonRunRepository, run, now).Transition(
            previous,
            dungeon.Floors[run.CurrentFloor]
        );
        return true;
    }
}
