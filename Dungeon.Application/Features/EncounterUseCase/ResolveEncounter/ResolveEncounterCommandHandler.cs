using Dungeon.Application.Features.DungeonRunUseCase;
using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Application.Statistics;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using MediatR;
using ILogger = Serilog.ILogger;

namespace Dungeon.Application.Features.EncounterUseCase.ResolveEncounter;

/// <returns>The current run status, including "abandoned" for a late report.</returns>
public sealed class ResolveEncounterCommandHandler(
    IDungeonRunRepository repository,
    IDungeonProvider dungeonProvider,
    IClock clock,
    ILogger logger
) : IRequestHandler<ResolveEncounterCommand, string>
{
    public async Task<string> Handle(
        ResolveEncounterCommand request,
        CancellationToken cancellationToken
    )
    {
        await repository.LockAsync(request.RunId, cancellationToken);
        DungeonRun run = await repository.GetRequiredAsync(request.RunId, cancellationToken);
        DungeonRunStatus statusBefore = run.Status;
        DateTimeOffset resolvedAt = request.EndedAt ?? clock.UtcNow;
        RunEncounter? resolved = run.ResolveEncounter(
            request.EncounterId,
            request.CombatId,
            request.Outcome,
            request.Heroes,
            request.DefeatedElementIds,
            dungeonProvider.Get(run),
            resolvedAt,
            request.StartedAt,
            request.IsSimulated
        );
        if (resolved is null)
            return DungeonContract.Name(run.Status);

        if (CombatResolvedMessage.Create(run, resolved, request, resolvedAt) is { } combat)
            repository.AddOutboxMessage(combat);
        if (
            DungeonRunEndedMessage.WhenEnded(
                statusBefore,
                run,
                resolvedAt,
                request.Heroes,
                request.CombatId
            ) is
            { } ended
        )
            await ExplorationClosure.StoreAsync(repository, run, ended, cancellationToken);

        logger.Information(
            "Encounter {EncounterId} of run {RunId} resolved by combat {CombatId}: {Outcome}, {DefeatedCount} defeated mob(s), run status {RunStatus}.",
            request.EncounterId,
            request.RunId,
            request.CombatId,
            request.Outcome,
            request.DefeatedElementIds.Count,
            run.Status
        );

        return DungeonContract.Name(run.Status);
    }
}
