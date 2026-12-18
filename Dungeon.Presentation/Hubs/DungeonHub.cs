using Dungeon.Application.Abstractions;
using Dungeon.Application.Features.DungeonRunUseCase.AuthorizeDungeonRunAccess;
using Dungeon.Application.Features.DungeonRunUseCase.ConfirmDungeonRunReservation;
using Dungeon.Application.Features.DungeonRunUseCase.DrinkPotion;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Features.DungeonRunUseCase.MoveHero;
using Dungeon.Application.Features.DungeonRunUseCase.SpawnMob;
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
    ILogger logger
) : Hub<IDungeonClient>
{
    public const string Route = "/hubs/dungeons";

    /// <summary>Set by the API Gateway from the Keycloak token (ADR-GLOB-004).</summary>
    public const string UserIdHeader = "X-User-Id";

    /// <summary>The runs this connection joined, in <see cref="HubCallerContext.Items"/>.</summary>
    private const string JoinedRunsKey = "dungeon-hub:joined-runs";

    public static string GroupName(Guid dungeonId) => $"dungeon:{dungeonId}";

    public override Task OnConnectedAsync()
    {
        logger.Information(
            "Connection {ConnectionId} of user {UserId} opened on the Dungeon Hub.",
            Context.ConnectionId,
            GetUserId()
        );
        return base.OnConnectedAsync();
    }

    public async Task<DungeonCommandResult> JoinDungeon(JoinDungeonRequest request)
    {
        string? userId = GetUserId();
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
            await mediator.Send(
                new AuthorizeDungeonRunAccessQuery(
                    request.DungeonId,
                    userId,
                    options.Value.AllowRunsWithoutRoster
                ),
                Context.ConnectionAborted
            );
            // The first member of the party who joins confirms the reserved run: the
            // client knows the run only from Player's answer, sent once Player committed
            // its game session. Refused when the reservation expired first.
            await mediator.Send(
                new ConfirmDungeonRunReservationCommand(request.DungeonId),
                Context.ConnectionAborted
            );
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
            JoinedRuns.Add(request.DungeonId);
            return DungeonCommandResult.Accept(null, snapshot);
        });
    }

    public Task<DungeonCommandResult> MoveHero(MoveHeroRequest request)
    {
        logger.Information(
            "Command {CommandId}: move the hero of dungeon run {DungeonId} {Direction}.",
            request.CommandId,
            request.DungeonId,
            request.Direction
        );

        return ExecuteAsync(
            request.CommandId,
            request.DungeonId,
            new MoveHeroCommand(request.DungeonId, request.Direction, request.CommandId)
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

        return ExecuteAsync(
            request.CommandId,
            request.DungeonId,
            new DrinkPotionCommand(
                request.DungeonId,
                request.ItemInstanceId,
                GetUserId(),
                request.CommandId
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

        return ExecuteAsync(
            request.CommandId,
            request.DungeonId,
            new SpawnMobCommand(
                request.DungeonId,
                request.Kind,
                request.X,
                request.Y,
                request.CommandId
            )
        );
    }

    /// <param name="command">Null: only (re)start the pending encounter.</param>
    private async Task<DungeonCommandResult> ExecuteAsync(
        Guid commandId,
        Guid dungeonId,
        ICommand<bool>? command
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

        using IDisposable commandScope = LogContext.PushProperty("CommandId", commandId);
        using IDisposable dungeonScope = LogContext.PushProperty("DungeonId", dungeonId);
        using IDisposable userScope = LogContext.PushProperty("UserId", GetUserId());

        // Joining authorized the connection for this run only: a command naming another run,
        // even one the player belongs to, is refused before it reaches the run.
        if (!JoinedRuns.Contains(dungeonId))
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

        return await RefuseOnErrorAsync(commandId, async () =>
        {
            bool shouldBroadcast =
                command is null || await mediator.Send(command, Context.ConnectionAborted);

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

    private HashSet<Guid> JoinedRuns
    {
        get
        {
            if (
                Context.Items.TryGetValue(JoinedRunsKey, out object? value)
                && value is HashSet<Guid> runs
            )
            {
                return runs;
            }

            HashSet<Guid> joined = [];
            Context.Items[JoinedRunsKey] = joined;
            return joined;
        }
    }
}
