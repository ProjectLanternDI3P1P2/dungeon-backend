using Dungeon.Application.Abstractions;
using Dungeon.Application.Statistics;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using MediatR;

namespace Dungeon.Application.Features.DungeonRunUseCase.AbandonDungeonRun;

public sealed record AbandonDungeonRunCommand(Guid GameSessionId, Guid RunId) : ICommand<bool>;

public sealed class AbandonDungeonRunCommandHandler(IDungeonRunRepository repository, IClock clock)
    : IRequestHandler<AbandonDungeonRunCommand, bool>
{
    public async Task<bool> Handle(
        AbandonDungeonRunCommand request,
        CancellationToken cancellationToken
    )
    {
        await repository.LockAsync(request.RunId, cancellationToken);
        DungeonRun run = await repository.GetRequiredAsync(request.RunId, cancellationToken);
        if (run.GameSessionId != request.GameSessionId)
            throw new KeyNotFoundException("The run does not belong to this session.");

        DungeonRunStatus previousStatus = run.Status;
        run.Abandon();
        if (DungeonRunEndedMessage.WhenEnded(previousStatus, run, clock.UtcNow, []) is { } ended)
            await ExplorationClosure.StoreAsync(repository, run, ended, cancellationToken);

        return run.Status == DungeonRunStatus.Abandoned;
    }
}
