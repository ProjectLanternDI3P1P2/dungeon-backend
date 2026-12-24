using Dungeon.Application.Abstractions;
using Dungeon.Application.Statistics;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using MediatR;

namespace Dungeon.Application.Features.DungeonRunUseCase.LeaveDungeonRun;

public sealed record LeaveDungeonRunCommand(Guid GameSessionId, Guid RunId, Guid PlayerId)
    : ICommand<LeaveDungeonRunResult>;

public sealed record LeaveDungeonRunResult(bool Left, DateTimeOffset? EffectiveAt);

public sealed class LeaveDungeonRunCommandHandler(IDungeonRunRepository repository, IClock clock)
    : IRequestHandler<LeaveDungeonRunCommand, LeaveDungeonRunResult>
{
    public async Task<LeaveDungeonRunResult> Handle(
        LeaveDungeonRunCommand request,
        CancellationToken cancellationToken
    )
    {
        await repository.LockAsync(request.RunId, cancellationToken);
        DungeonRun run = await repository.GetRequiredAsync(request.RunId, cancellationToken);
        if (run.GameSessionId != request.GameSessionId)
            throw new KeyNotFoundException("The run does not belong to this session.");

        DungeonRunStatus previousStatus = run.Status;
        // Match PostgreSQL timestamp precision on the first reply and every replay.
        long now = clock.UtcNow.UtcTicks;
        var leftAt = new DateTimeOffset(now - now % TimeSpan.TicksPerMicrosecond, TimeSpan.Zero);
        bool left = run.Leave(request.PlayerId, leftAt);
        if (DungeonRunEndedMessage.WhenEnded(previousStatus, run, leftAt, []) is { } ended)
            await ExplorationClosure.StoreAsync(repository, run, ended, cancellationToken);

        var departure = run.Departures.FirstOrDefault(d => d.PlayerId == request.PlayerId);
        return new LeaveDungeonRunResult(left, left ? departure?.LeftAt : null);
    }
}
