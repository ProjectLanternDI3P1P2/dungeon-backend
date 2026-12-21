using Dungeon.Application.Abstractions;
using Dungeon.Application.Features.DungeonRunUseCase.AuthorizeDungeonRunAccess;
using Dungeon.Application.Features.DungeonRunUseCase.DrinkPotion;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Features.DungeonRunUseCase.MoveHero;
using Dungeon.Application.Features.DungeonRunUseCase.OpenChest;
using Dungeon.Application.Features.DungeonRunUseCase.RefillRunFlasks;
using Dungeon.Application.Features.DungeonRunUseCase.SpawnMob;
using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Application.Services;
using Dungeon.Domain.Exceptions;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Serilog.Context;
using ILogger = Serilog.ILogger;

namespace Dungeon.Presentation.Hubs;

/// <summary>
/// Gameplay of a dungeon run over SignalR, the same commands for solo and multiplayer
/// (ADR-GLOB-010). Every call answers with an explicit <see cref="DungeonCommandResult"/>, and
/// every accepted change sends the full snapshot to the group <c>dungeon:{DungeonId}</c>.
/// </summary>
/// <remarks>
/// Only the locked party of a run joins its group (ADR-GLOB-011): the player the Gateway
/// identifies (<c>X-User-Id</c>) must be in the roster, a valid token alone is not enough. A
/// connection sends commands only to a run it has joined, so the client never picks a group.
/// </remarks>
public sealed class DungeonHub(
    IMediator mediator,
    IEncounterCombatStarter encounterStarter,
    IHostEnvironment environment,
    IOptions<DungeonHubOptions> options,
    ILogger logger,
    IRunPresenceTracker presence
) : Hub<IDungeonClient>
{
    public const string Route = "/hubs/dungeons";

    /// <summary>Set by the API Gateway from the Keycloak token (ADR-GLOB-004).</summary>
    public const string UserIdHeader = "X-User-Id";

    /// <summary>Forwarded by the API Gateway, or generated for the connection (ADR-GLOB-009).</summary>
    public const string CorrelationIdHeader = "X-Correlation-Id";

    /// <summary>The runs this connection joined and their game session, in <see cref="HubCallerContext.Items"/>.</summary>
    private const string JoinedRunsKey = "dungeon-hub:joined-runs";

    private const string CorrelationIdKey = "dungeon-hub:correlation-id";

    public static string GroupName(Guid dungeonId) => $"dungeon:{dungeonId}";

    public override Task OnConnectedAsync()
    {
        using IDisposable correlationScope = LogContext.PushProperty(
            "CorrelationId",
            CorrelationId
        );
        logger.Information(
            "Connection {ConnectionId} of user {UserId} opened on the Dungeon Hub.",
            Context.ConnectionId,
            GetUserId()
        );
        return base.OnConnectedAsync();
    }

    /// <summary>
    /// The member leaves every run this connection joined: the party sees them disconnected,
    /// then absent after the grace delay. The run goes on, nothing waits for them.
    /// </summary>
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        foreach ((Guid dungeonId, JoinedRun joined) in JoinedRuns)
        {
            if (joined.PlayerId is Guid playerId)
            {
                await presence.DisconnectAsync(dungeonId, playerId, Context.ConnectionId);
            }
        }

        await base.OnDisconnectedAsync(exception);
    }

    public async Task<DungeonCommandResult> JoinDungeon(JoinDungeonRequest request)
    {
        string? userId = GetUserId();
        using IDisposable correlationScope = LogContext.PushProperty(
            "CorrelationId",
            CorrelationId
        );
        using IDisposable dungeonScope = LogContext.PushProperty("DungeonId", request.DungeonId);
        using IDisposable userScope = LogContext.PushProperty("UserId", userId);
        logger.Information(
            "Connection {ConnectionId} of user {UserId} joins dungeon run {DungeonId}.",
            Context.ConnectionId,
            userId,
            request.DungeonId
        );

        return await RefuseOnErrorAsync(commandId: null, async () =>
        {
            // Before any state is read: a refused player learns nothing about the run.
            // The player is resolved here once (Player), then kept for the connection.
            Guid? playerId = await mediator.Send(
                new AuthorizeDungeonRunAccessQuery(
                    request.DungeonId,
                    userId,
                    options.Value.AllowRunsWithoutRoster
                ),
                Context.ConnectionAborted
            );
            if (playerId is Guid entering)
            {
                await RefillFlasksAsync(request.DungeonId, entering);
            }

            // Before the snapshot, so that it already shows this member connected.
            string before = playerId is Guid member
                ? await presence.ConnectAsync(
                    request.DungeonId,
                    member,
                    Context.ConnectionId,
                    Context.ConnectionAborted
                )
                : PartyPresence.Connected;
            // A fight left pending or failed (Combat was down) is asked again on reconnect.
            (GetDungeonRunByIdResult snapshot, _) = await ReadSnapshotStartingPendingFightAsync(
                request.DungeonId
            );
            // Only once the run is known, so that a refused join leaves no group behind.
            // The group name is built here from the run, never sent by the client.
            await Groups.AddToGroupAsync(
                Context.ConnectionId,
                GroupName(request.DungeonId),
                Context.ConnectionAborted
            );
            // Remembered so that every command log of the run carries its game session.
            JoinedRuns[request.DungeonId] = new JoinedRun(snapshot.GameSessionId, playerId);
            if (before != PartyPresence.Connected)
            {
                // The others see the member arrive or come back.
                await Clients
                    .OthersInGroup(GroupName(request.DungeonId))
                    .DungeonStateChanged(snapshot);
            }

            return DungeonCommandResult.Accept(null, snapshot) with
            {
                Notice =
                    before == PartyPresence.Absent
                        ? "You were away longer than the reconnection delay: the party went on without you. Here is where it stands now."
                        : null,
            };
        });
    }

    /// <summary>
    /// The flasks come back at each entry into the run; Rewards ignores a repeat. Never blocks
    /// the join: when Rewards is down, the next join (a reload, a reconnection) tries again.
    /// </summary>
    private async Task RefillFlasksAsync(Guid dungeonId, Guid playerId)
    {
        try
        {
            await mediator.Send(
                new RefillRunFlasksCommand(dungeonId, playerId),
                Context.ConnectionAborted
            );
        }
        catch (ServiceUnavailableException exception)
        {
            logger.Warning(
                exception,
                "The flasks of player {PlayerId} entering run {DungeonId} were not refilled.",
                playerId,
                dungeonId
            );
        }
    }

    public Task<DungeonCommandResult> MoveHero(MoveHeroRequest request)
    {
        logger.Information(
            "Command {CommandId}: move the hero of dungeon run {DungeonId} {Direction}.",
            request.CommandId,
            request.DungeonId,
            request.Direction
        );

        return ExecuteAsync(request.CommandId, request.DungeonId, cancellationToken =>
            mediator.Send(
                new MoveHeroCommand(
                    request.DungeonId,
                    request.Direction,
                    request.CommandId,
                    JoinedRuns[request.DungeonId].PlayerId
                ),
                cancellationToken
            )
        );
    }

    /// <summary>The hero of the calling player drinks a potion of their bag, out of a fight.</summary>
    public Task<DungeonCommandResult> DrinkPotion(DrinkPotionRequest request)
    {
        logger.Information(
            "Command {CommandId}: drink potion {ItemInstanceId} in dungeon run {DungeonId}.",
            request.CommandId,
            request.ItemInstanceId,
            request.DungeonId
        );

        return ExecuteAsync(request.CommandId, request.DungeonId, cancellationToken =>
            mediator.Send(
                new DrinkPotionCommand(
                    request.DungeonId,
                    request.ItemInstanceId,
                    GetUserId(),
                    request.CommandId
                ),
                cancellationToken
            )
        );
    }

    /// <summary>
    /// Asks Combat again to open the fight of the encounter waiting in the run. Same
    /// idempotency key as the first attempt: never a second fight.
    /// </summary>
    public Task<DungeonCommandResult> RetryEncounter(RetryEncounterRequest request)
    {
        logger.Information(
            "Command {CommandId}: retry the encounter of dungeon run {DungeonId}.",
            request.CommandId,
            request.DungeonId
        );

        return ExecuteAsync(request.CommandId, request.DungeonId, null);
    }

    /// <summary>
    /// Opens a chest of the current floor for the whole party: once per chest and run, even when
    /// two members open it at the same time. The opener gets the loot in the answer, every member
    /// the new state.
    /// </summary>
    public async Task<DungeonCommandResult> OpenChest(OpenChestRequest request)
    {
        logger.Information(
            "Command {CommandId}: open chest {ElementId} of dungeon run {DungeonId}.",
            request.CommandId,
            request.ElementId,
            request.DungeonId
        );

        ChestLoot? loot = null;
        DungeonCommandResult result = await ExecuteAsync(
            request.CommandId,
            request.DungeonId,
            async cancellationToken =>
            {
                loot = await mediator.Send(
                    new OpenChestCommand(
                        request.DungeonId,
                        request.ElementId,
                        request.CommandId,
                        GetUserId()
                    ),
                    cancellationToken
                );
                return true;
            }
        );
        return result.Accepted ? result with { Loot = loot } : result;
    }

    /// <summary>
    /// Debug only: refused outside development, then on any run but one of the sandbox dungeon.
    /// </summary>
    public Task<DungeonCommandResult> SpawnMob(SpawnMobRequest request)
    {
        if (!environment.IsDevelopment())
        {
            return Task.FromResult(
                DungeonCommandResult.Refuse(
                    request.CommandId,
                    DungeonCommandErrorCodes.Refused,
                    "SpawnMob is only available in Development."
                )
            );
        }

        logger.Information(
            "Command {CommandId}: spawn a {Kind} at ({X}, {Y}) in dungeon run {DungeonId}.",
            request.CommandId,
            request.Kind,
            request.X,
            request.Y,
            request.DungeonId
        );

        return ExecuteAsync(request.CommandId, request.DungeonId, cancellationToken =>
            mediator.Send(
                new SpawnMobCommand(
                    request.DungeonId,
                    request.Kind,
                    request.X,
                    request.Y,
                    request.CommandId
                ),
                cancellationToken
            )
        );
    }

    /// <param name="command">
    /// Sends the command, true when it changed the run. Null: only (re)start the pending encounter.
    /// </param>
    private async Task<DungeonCommandResult> ExecuteAsync(
        Guid commandId,
        Guid dungeonId,
        Func<CancellationToken, Task<bool>>? command
    )
    {
        if (commandId == Guid.Empty)
        {
            return DungeonCommandResult.Refuse(
                null,
                DungeonCommandErrorCodes.Validation,
                "CommandId is required."
            );
        }

        using IDisposable correlationScope = LogContext.PushProperty(
            "CorrelationId",
            CorrelationId
        );
        // The command of the player is the cause of everything this call changes or sends.
        using IDisposable causationScope = LogContext.PushProperty("CausationId", commandId);
        using IDisposable commandScope = LogContext.PushProperty("CommandId", commandId);
        using IDisposable dungeonScope = LogContext.PushProperty("DungeonId", dungeonId);
        using IDisposable userScope = LogContext.PushProperty("UserId", GetUserId());

        // Joining authorized the connection for this run only: a command naming another run,
        // even one the player belongs to, is refused before it reaches the run.
        if (!JoinedRuns.TryGetValue(dungeonId, out JoinedRun? joinedRun))
        {
            logger.Warning(
                "Hub command {CommandId} refused: connection {ConnectionId} has not joined dungeon run {DungeonId}.",
                commandId,
                Context.ConnectionId,
                dungeonId
            );
            return DungeonCommandResult.Refuse(
                commandId,
                DungeonCommandErrorCodes.Forbidden,
                $"Join dungeon run '{dungeonId}' before sending it commands."
            );
        }

        using IDisposable sessionScope = LogContext.PushProperty(
            "GameSessionId",
            joinedRun.GameSessionId
        );

        return await RefuseOnErrorAsync(commandId, async () =>
        {
            bool shouldBroadcast = command is null || await command(Context.ConnectionAborted);

            // Combat still runs after commit. A replay can recover an encounter whose
            // original request was interrupted between commit and the call to Combat.
            (GetDungeonRunByIdResult snapshot, bool attemptedCombat) =
                await ReadSnapshotStartingPendingFightAsync(dungeonId);
            if (shouldBroadcast || attemptedCombat)
            {
                await Clients.Group(GroupName(dungeonId)).DungeonStateChanged(snapshot);
            }

            return DungeonCommandResult.Accept(commandId, snapshot);
        });
    }

    /// <summary>
    /// Reads the run once, and only when its snapshot shows a fight waiting for Combat (pending,
    /// or failed because Combat was down) asks Combat to open it, then reads the run again. Most
    /// calls have no such fight and cost a single read.
    /// </summary>
    private async Task<(
        GetDungeonRunByIdResult Snapshot,
        bool AttemptedCombat
    )> ReadSnapshotStartingPendingFightAsync(Guid dungeonId)
    {
        GetDungeonRunByIdResult snapshot = await mediator.Send(
            new GetDungeonRunByIdQuery(dungeonId),
            Context.ConnectionAborted
        );
        if (snapshot.Encounter?.Status is not ("pending" or "failed"))
        {
            return (snapshot, false);
        }

        await encounterStarter.StartPendingAsync(dungeonId, Context.ConnectionAborted);
        snapshot = await mediator.Send(
            new GetDungeonRunByIdQuery(dungeonId),
            Context.ConnectionAborted
        );
        return (snapshot, true);
    }

    /// <summary>Turns the errors <c>ExceptionHandlingMiddleware</c> maps for HTTP into explicit refusals.</summary>
    private async Task<DungeonCommandResult> RefuseOnErrorAsync(
        Guid? commandId,
        Func<Task<DungeonCommandResult>> action
    )
    {
        try
        {
            return await action();
        }
        catch (ValidationException exception)
        {
            logger.Warning(exception, "Hub command {CommandId} is invalid.", commandId);
            return DungeonCommandResult.Refuse(
                commandId,
                DungeonCommandErrorCodes.Validation,
                string.Join(" ", exception.Errors.Select(error => error.ErrorMessage))
            );
        }
        catch (KeyNotFoundException exception)
        {
            logger.Warning(exception, "Hub command {CommandId}: resource not found.", commandId);
            return DungeonCommandResult.Refuse(
                commandId,
                DungeonCommandErrorCodes.NotFound,
                exception.Message
            );
        }
        catch (EncounterInProgressException exception)
        {
            return DungeonCommandResult.Refuse(
                commandId,
                DungeonCommandErrorCodes.InCombat,
                exception.Message
            );
        }
        catch (NotRunParticipantException exception)
        {
            logger.Warning(exception, "Hub caller is not in the party of the run.");
            return DungeonCommandResult.Refuse(
                commandId,
                DungeonCommandErrorCodes.Forbidden,
                exception.Message
            );
        }
        catch (DungeonCommandIdConflictException exception)
        {
            return DungeonCommandResult.Refuse(
                commandId,
                DungeonCommandErrorCodes.Conflict,
                exception.Message
            );
        }
        catch (DomainException exception)
        {
            logger.Warning(exception, "Business rule refused hub command {CommandId}.", commandId);
            return DungeonCommandResult.Refuse(
                commandId,
                DungeonCommandErrorCodes.Refused,
                exception.Message
            );
        }
        catch (RewardsUnavailableException exception)
        {
            logger.Warning(
                exception,
                "Hub command {CommandId}: Rewards is unavailable.",
                commandId
            );
            return DungeonCommandResult.Refuse(
                commandId,
                DungeonCommandErrorCodes.Unavailable,
                "Rewards did not answer: the chest stays closed. Retry with the same commandId."
            );
        }
        catch (DbUpdateConcurrencyException exception)
        {
            logger.Warning(exception, "Concurrent update on hub command {CommandId}.", commandId);
            return DungeonCommandResult.Refuse(
                commandId,
                DungeonCommandErrorCodes.Conflict,
                "The run was changed by another command. Resynchronize and try again."
            );
        }
        catch (ServiceUnavailableException exception)
        {
            logger.Warning(exception, "Hub command {CommandId}: a service is down.", commandId);
            return DungeonCommandResult.Refuse(
                commandId,
                DungeonCommandErrorCodes.Unavailable,
                exception.Message
            );
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.Error(exception, "Unhandled exception on hub command {CommandId}.", commandId);
            return DungeonCommandResult.Refuse(
                commandId,
                DungeonCommandErrorCodes.Internal,
                "Internal server error."
            );
        }
    }

    private string? GetUserId()
    {
        string? userId = Context
            .GetHttpContext()
            ?.Request.Headers[UserIdHeader]
            .FirstOrDefault()
            ?.Trim();
        return string.IsNullOrWhiteSpace(userId) ? null : userId;
    }

    /// <summary>
    /// The correlation id of the connection: the <c>X-Correlation-Id</c> the Gateway forwarded
    /// on the connection request, or one generated once for the connection.
    /// </summary>
    private string CorrelationId
    {
        get
        {
            if (
                Context.Items.TryGetValue(CorrelationIdKey, out object? value) && value is string id
            )
            {
                return id;
            }

            string? header = Context.GetHttpContext()?.Request.Headers[CorrelationIdHeader];
            string correlationId = string.IsNullOrWhiteSpace(header)
                ? Guid.NewGuid().ToString()
                : header;
            Context.Items[CorrelationIdKey] = correlationId;
            return correlationId;
        }
    }

    /// <summary>
    /// A run the connection joined: its game session for the logs, and the player Player
    /// resolved from <c>X-User-Id</c> (null for a run without a party).
    /// </summary>
    private sealed record JoinedRun(Guid GameSessionId, Guid? PlayerId);

    /// <summary>The runs the connection joined, by run.</summary>
    private Dictionary<Guid, JoinedRun> JoinedRuns
    {
        get
        {
            if (
                Context.Items.TryGetValue(JoinedRunsKey, out object? value)
                && value is Dictionary<Guid, JoinedRun> runs
            )
            {
                return runs;
            }

            Dictionary<Guid, JoinedRun> joined = [];
            Context.Items[JoinedRunsKey] = joined;
            return joined;
        }
    }
}
