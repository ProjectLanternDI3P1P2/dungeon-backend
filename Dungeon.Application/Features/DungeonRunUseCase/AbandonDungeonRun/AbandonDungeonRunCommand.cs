using Dungeon.Application.Abstractions;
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
        DungeonRun run = await repository.GetRequiredAsync(request.RunId, cancellationToken);
        if (run.GameSessionId != request.GameSessionId)
            throw new KeyNotFoundException("The run does not belong to this session.");

        DungeonRunStatus previousStatus = run.Status;
        // A reserved run was never announced (ADR-0038): ending it must not tell the other
        // services about a run they never heard of.
        bool announced = !run.IsAwaitingConfirmation;
        run.Abandon();
        if (
            announced
            && DungeonRunEndedMessage.WhenEnded(previousStatus, run, clock.UtcNow, []) is { } ended
        )
            repository.AddOutboxMessage(ended);

        return run.Status == DungeonRunStatus.Abandoned;
    }
}
