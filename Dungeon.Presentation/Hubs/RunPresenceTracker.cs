using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Ports;
using Dungeon.Application.Services;
using Dungeon.Domain.Services;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using ILogger = Serilog.ILogger;

namespace Dungeon.Presentation.Hubs;

/// <summary>
/// Presence of the party on the hub (US-DUNGEON-15.6): who is connected, who dropped and who
/// stayed away longer than the grace delay. The party never waits for anyone.
/// </summary>
public interface IRunPresenceTracker
{
    /// <summary>Records the connection and returns the presence of the player just before.</summary>
    Task<string> ConnectAsync(
        Guid runId,
        Guid playerId,
        string connectionId,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Records the closed connection. When the player has none left, the party is told at once
    /// (disconnected) and again when the grace delay ends (absent).
    /// </summary>
    Task DisconnectAsync(Guid runId, Guid playerId, string connectionId);
}

public sealed class RunPresenceTracker(
    IRunPresenceStore store,
    IClock clock,
    PresenceRules rules,
    IServiceScopeFactory scopeFactory,
    IHubContext<DungeonHub, IDungeonClient> hubContext,
    IHostApplicationLifetime lifetime,
    ILogger logger
) : IRunPresenceTracker
{
    public async Task<string> ConnectAsync(
        Guid runId,
        Guid playerId,
        string connectionId,
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset now = clock.UtcNow;
        PlayerPresenceRecord? before = await store.ConnectAsync(
            runId,
            playerId,
            connectionId,
            now,
            cancellationToken
        );
        string presence = PartyPresence.Of(before, now, rules);
        if (presence != PartyPresence.Connected)
        {
            logger.Information(
                "Player {PlayerId} is back in dungeon run {DungeonId} (was {Presence}).",
                playerId,
                runId,
                presence
            );
        }

        return presence;
    }

    public async Task DisconnectAsync(Guid runId, Guid playerId, string connectionId)
    {
        try
        {
            DateTimeOffset disconnectedAt = clock.UtcNow;
            // The connection is gone: nothing is left to cancel these calls but the shutdown.
            if (
                !await store.DisconnectAsync(
                    runId,
                    playerId,
                    connectionId,
                    disconnectedAt,
                    lifetime.ApplicationStopping
                )
            )
            {
                return;
            }

            logger.Information(
                "Player {PlayerId} lost the connection to dungeon run {DungeonId}.",
                playerId,
                runId
            );
            await BroadcastAsync(runId, lifetime.ApplicationStopping);
            _ = AnnounceAbsenceAsync(runId, playerId, disconnectedAt);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.Warning(
                exception,
                "Could not record that player {PlayerId} left dungeon run {DungeonId}.",
                playerId,
                runId
            );
        }
    }

    /// <summary>
    /// Waits for the grace delay, then tells the party the player is absent unless they came
    /// back meanwhile. In memory: if this instance stops first, the snapshot read later still
    /// shows the player absent, only this push is lost.
    /// </summary>
    private async Task AnnounceAbsenceAsync(Guid runId, Guid playerId, DateTimeOffset since)
    {
        CancellationToken stopping = lifetime.ApplicationStopping;
        try
        {
            await Task.Delay(rules.ReconnectionGrace, stopping);
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            IRunPresenceStore freshStore =
                scope.ServiceProvider.GetRequiredService<IRunPresenceStore>();
            PlayerPresenceRecord? record = (
                await freshStore.GetAsync(runId, stopping)
            ).SingleOrDefault(presence => presence.PlayerId == playerId);
            // Gone since the same moment (Postgres keeps microseconds), not back nor gone again.
            if (
                record is not { Connected: false, DisconnectedAt: DateTimeOffset at }
                || (at - since).Duration() > TimeSpan.FromMilliseconds(1)
            )
            {
                return;
            }

            logger.Information(
                "Player {PlayerId} is absent from dungeon run {DungeonId}: the party goes on.",
                playerId,
                runId
            );
            await BroadcastAsync(runId, stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // The host is stopping. There is no longer a hub to notify.
            return;
        }
        catch (Exception exception)
        {
            logger.Warning(
                exception,
                "Could not announce that player {PlayerId} is absent from dungeon run {DungeonId}.",
                playerId,
                runId
            );
        }
    }

    private async Task BroadcastAsync(Guid runId, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        GetDungeonRunByIdResult snapshot = await mediator.Send(
            new GetDungeonRunByIdQuery(runId),
            cancellationToken
        );
        await hubContext.Clients.Group(DungeonHub.GroupName(runId)).DungeonStateChanged(snapshot);
    }
}
