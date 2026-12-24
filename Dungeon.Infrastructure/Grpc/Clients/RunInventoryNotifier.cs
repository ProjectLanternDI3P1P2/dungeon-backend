using Dungeon.Application.Features.DungeonRunUseCase.AbandonDungeonRun;
using Dungeon.Application.Features.DungeonRunUseCase.CreateDungeonRun;
using Dungeon.Application.Features.DungeonRunUseCase.LeaveDungeonRun;
using Dungeon.Application.Features.EncounterUseCase.ResolveEncounter;
using Dungeon.Domain.Entities;
using Dungeon.Infrastructure.Persistence;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Leaderboard.Contracts.Collection.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Reward.Contracts.V1;

namespace Dungeon.Infrastructure.Grpc.Clients;

/// <summary>
/// Ask Reward to snapshot the inventory immediately after commit. The durable run messages
/// let Reward recover on RPC failure, by the same run, hero and effective timestamp.
/// </summary>
public sealed class RunInventoryNotifier(
    RewardInventoryService.RewardInventoryServiceClient inventory,
    ILogger<RunInventoryNotifier> logger
)
{
    internal sealed record Boundary(
        Guid RunId,
        Guid HeroId,
        Guid PlayerId,
        DateTimeOffset At,
        bool Opening,
        string? ClassCode = null
    );

    internal static IReadOnlyList<Boundary> Capture(DungeonDbContext db, object command)
    {
        if (
            command
            is not (
                CreateDungeonRunCommand
                or LeaveDungeonRunCommand
                or AbandonDungeonRunCommand
                or ResolveEncounterCommand
            )
        )
            return [];

        List<Boundary> changes = [];
        if (command is LeaveDungeonRunCommand leave)
            foreach (
                var departure in db
                    .ChangeTracker.Entries<RunDeparture>()
                    .Where(e => e.State == EntityState.Added)
                    .Select(e => e.Entity)
            )
                changes.Add(
                    new(leave.RunId, departure.HeroId, departure.PlayerId, departure.LeftAt, false)
                );

        foreach (
            var message in db
                .ChangeTracker.Entries<OutboxMessage>()
                .Where(e => e.State == EntityState.Added)
                .Select(e => e.Entity)
        )
        {
            if (
                message.RoutingKey
                is not ("dungeon.dungeon-run-started.v1" or "dungeon.dungeon-run-ended.v1")
            )
                continue;
            var envelope = GameEventEnvelope.Parser.ParseFrom(message.Body);
            var runId = Guid.Parse(envelope.TransactionId);
            // D02.Participants names the winners on a victory. All remaining heroes,
            // including ghosts, must close their inventories at that same instant.
            var run = db.DungeonRuns.Local.Single(r => r.Id == runId);
            foreach (var member in run.Participants)
            {
                var hero = envelope.DungeonRunStarted?.Roster.SingleOrDefault(h =>
                    h.HeroId == member.HeroId.ToString("D")
                );
                changes.Add(
                    new(
                        run.Id,
                        member.HeroId,
                        member.PlayerId!.Value,
                        message.OccurredAt,
                        envelope.DungeonRunStarted is not null,
                        hero?.ClassCode
                    )
                );
            }
        }
        return changes;
    }

    internal async Task SendAsync(Boundary change, CancellationToken token)
    {
        var options = new CallOptions(
            deadline: DateTime.UtcNow.AddMilliseconds(500),
            cancellationToken: token
        );
        try
        {
            if (change.Opening)
            {
                var request = new OpenRunInventoryRequest
                {
                    HeroId = change.HeroId.ToString("D"),
                    PlayerId = change.PlayerId.ToString("D"),
                    RunId = change.RunId.ToString("D"),
                    StartedAt = Timestamp.FromDateTimeOffset(change.At),
                };
                if (change.ClassCode is not null)
                    request.ClassCode = change.ClassCode;
                await inventory.OpenRunInventoryAsync(request, options);
            }
            else
                await inventory.CloseRunInventoryAsync(
                    new CloseRunInventoryRequest
                    {
                        HeroId = change.HeroId.ToString("D"),
                        PlayerId = change.PlayerId.ToString("D"),
                        RunId = change.RunId.ToString("D"),
                        EndedAt = Timestamp.FromDateTimeOffset(change.At),
                    },
                    options
                );
        }
        catch (Exception error) when (error is RpcException or OperationCanceledException)
        {
            logger.LogWarning(
                error,
                "Reward inventory notification deferred to run events for {RunId}, hero {HeroId}",
                change.RunId,
                change.HeroId
            );
        }
    }
}
