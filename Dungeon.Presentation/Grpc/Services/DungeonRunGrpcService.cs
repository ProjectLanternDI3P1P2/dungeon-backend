using System.Globalization;
using Dungeon.Application.Features.DungeonRunUseCase.AbandonDungeonRun;
using Dungeon.Application.Features.DungeonRunUseCase.CreateDungeonRun;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunByGameSessionId;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Features.DungeonRunUseCase.LeaveDungeonRun;
using Dungeon.Contracts.V1;
using Dungeon.Domain.Entities;
using Dungeon.Domain.ValueObjects;
using Dungeon.Presentation.Hubs;
using Grpc.Core;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using Serilog.Context;
using ILogger = Serilog.ILogger;

namespace Dungeon.Presentation.Grpc.Services;

/// <summary>
/// Internal gRPC surface through which Player starts or abandons a game session's run
/// (ADR-GLOB-011). Never exposed to clients: REST and SignalR stay the public APIs.
/// </summary>
public sealed class DungeonRunGrpcService(
    IMediator mediator,
    IHubContext<DungeonHub, IDungeonClient> dungeonHub,
    ILogger logger
) : DungeonRunService.DungeonRunServiceBase
{
    public override async Task<CreateDungeonRunResponse> CreateDungeonRun(
        CreateDungeonRunRequest request,
        ServerCallContext context
    )
    {
        Guid commandId = ParseUuid(request.CommandId, "command_id");
        Guid gameSessionId = ParseUuid(request.GameSessionId, "game_session_id");
        List<PartyMember> participants = ParseParticipants(request.Participants);
        Guid requestedBy = ParseUuid(request.RequestedByPlayerId, "requested_by_player_id");
        Guid creator = ParseUuid(request.CreatorPlayerId, "creator_player_id");
        string? seed = string.IsNullOrWhiteSpace(request.Seed) ? null : request.Seed;

        // Every log of the call carries the ids of the command and its game session.
        using IDisposable commandScope = LogContext.PushProperty("CommandId", commandId);
        using IDisposable sessionScope = LogContext.PushProperty("GameSessionId", gameSessionId);

        logger.Information(
            "gRPC request {CommandId} to start the run of game session {GameSessionId} with {HeroCount} heroes.",
            commandId,
            gameSessionId,
            participants.Count
        );

        // The command id doubles as the id of a new run: a retry is idempotent.
        await mediator.Send(
            new CreateDungeonRunCommand(
                commandId,
                gameSessionId,
                seed,
                participants,
                requestedBy,
                creator,
                DungeonLevel: request.HasDungeonLevel ? request.DungeonLevel : 1
            ),
            context.CancellationToken
        );
        // Read back by game session: a session started earlier keeps its first run.
        GetDungeonRunByIdResult run = await mediator.Send(
            new GetDungeonRunByGameSessionIdQuery(gameSessionId),
            context.CancellationToken
        );

        using IDisposable dungeonScope = LogContext.PushProperty("DungeonId", run.Id);
        logger.Information(
            "Game session {GameSessionId} explores dungeon run {DungeonId} with seed {Seed}.",
            gameSessionId,
            run.Id,
            run.Seed
        );

        return new CreateDungeonRunResponse
        {
            RunId = run.Id.ToString(),
            Seed = run.Seed,
            DungeonLevel = run.DungeonLevel,
            Snapshot = ToSnapshot(run),
        };
    }

    public override async Task<AbandonDungeonRunResponse> AbandonDungeonRun(
        AbandonDungeonRunRequest request,
        ServerCallContext context
    )
    {
        Guid runId = ParseUuid(request.RunId, "run_id");
        bool abandoned = await mediator.Send(
            new AbandonDungeonRunCommand(
                ParseUuid(request.GameSessionId, "game_session_id"),
                runId
            ),
            context.CancellationToken
        );
        if (abandoned)
            await TellThePartyAsync(runId, context.CancellationToken);
        return new AbandonDungeonRunResponse { Abandoned = abandoned };
    }

    public override async Task<LeaveDungeonRunResponse> LeaveDungeonRun(
        LeaveDungeonRunRequest request,
        ServerCallContext context
    )
    {
        Guid runId = ParseUuid(request.RunId, "run_id");
        bool left = await mediator.Send(
            new LeaveDungeonRunCommand(
                ParseUuid(request.GameSessionId, "game_session_id"),
                runId,
                ParseUuid(request.PlayerId, "player_id")
            ),
            context.CancellationToken
        );
        if (left)
            await TellThePartyAsync(runId, context.CancellationToken);
        return new LeaveDungeonRunResponse { Left = left };
    }

    /// <summary>The other players only see what the server pushes: send them the new state.</summary>
    private async Task TellThePartyAsync(Guid runId, CancellationToken cancellationToken)
    {
        GetDungeonRunByIdResult snapshot = await mediator.Send(
            new GetDungeonRunByIdQuery(runId),
            cancellationToken
        );
        await dungeonHub.Clients.Group(DungeonHub.GroupName(runId)).DungeonStateChanged(snapshot);
    }

    private static DungeonRunSnapshot ToSnapshot(GetDungeonRunByIdResult run)
    {
        DungeonRunSnapshot snapshot = new()
        {
            RunId = run.Id.ToString(),
            GameSessionId = run.GameSessionId.ToString(),
            Status = run.Status,
            CurrentFloor = run.CurrentFloor,
            Turn = run.Turn,
            StartedAt = run.StartedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        };
        snapshot.HeroIds.AddRange(run.HeroIds.Select(heroId => heroId.ToString()));
        if (run.CurrentRoomId is { } roomId)
        {
            snapshot.CurrentRoomId = roomId;
        }

        return snapshot;
    }

    private static Guid ParseUuid(string value, string field)
    {
        if (!Guid.TryParse(value, out Guid id) || id == Guid.Empty)
        {
            throw InvalidArgument($"{field} must be a valid, non-empty UUID.");
        }

        return id;
    }

    private static List<PartyMember> ParseParticipants(
        IEnumerable<DungeonRunParticipant> participants
    )
    {
        List<PartyMember> party = participants
            .Select(participant => new PartyMember(
                ParseUuid(participant.PlayerId, "participants.player_id"),
                ParseUuid(participant.HeroId, "participants.hero_id")
            ))
            .ToList();

        if (party.Count is 0 or > DungeonRun.MaximumPartySize)
        {
            throw InvalidArgument(
                $"participants must hold 1 hero (solo) to {DungeonRun.MaximumPartySize} heroes (multiplayer), not {party.Count}."
            );
        }

        if (party.Select(member => member.HeroId).Distinct().Count() != party.Count)
        {
            throw InvalidArgument("participants must list each hero once.");
        }

        return party;
    }

    private static RpcException InvalidArgument(string detail) =>
        new(new Status(StatusCode.InvalidArgument, detail));
}
