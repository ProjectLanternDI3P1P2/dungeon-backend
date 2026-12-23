using Dungeon.Application.Abstractions;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using MediatR;

namespace Dungeon.Application.Features.DungeonRunUseCase.LeaveDungeonRun;

public sealed record LeaveDungeonRunCommand(Guid GameSessionId, Guid RunId, Guid PlayerId)
    : ICommand<bool>;

public sealed class LeaveDungeonRunCommandHandler(IDungeonRunRepository repository, IClock clock)
    : IRequestHandler<LeaveDungeonRunCommand, bool>
{
    public async Task<bool> Handle(
        LeaveDungeonRunCommand request,
        CancellationToken cancellationToken
    )
    {
        await repository.LockAsync(request.RunId, cancellationToken);
        DungeonRun run = await repository.GetRequiredAsync(request.RunId, cancellationToken);
        if (run.GameSessionId != request.GameSessionId)
            throw new KeyNotFoundException("The run does not belong to this session.");

        DungeonRunStatus previousStatus = run.Status;
        DateTimeOffset leftAt = clock.UtcNow;
        bool left = run.Leave(request.PlayerId, leftAt);
        if (DungeonRunEndedMessage.WhenEnded(previousStatus, run, leftAt, []) is { } ended)
            repository.AddOutboxMessage(ended);

        return left;
    }
}
