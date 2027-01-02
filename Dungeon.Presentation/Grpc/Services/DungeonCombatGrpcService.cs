using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Features.EncounterUseCase.ResolveEncounter;
using Dungeon.Contracts.V1;
using Dungeon.Domain.Enums;
using Dungeon.Presentation.Hubs;
using Grpc.Core;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using Serilog.Context;
using DomainHeroFinalState = Dungeon.Domain.ValueObjects.HeroFinalState;
using ILogger = Serilog.ILogger;

namespace Dungeon.Presentation.Grpc.Services;

/// <summary>
/// Combat reports here, on the internal gRPC endpoint only, the outcome of a fight Dungeon
/// opened. The run is updated, then every client of the run receives the new snapshot.
/// </summary>
public sealed class DungeonCombatGrpcService(
    IMediator mediator,
    IHubContext<DungeonHub, IDungeonClient> dungeonHub,
    ILogger logger
) : DungeonCombatService.DungeonCombatServiceBase
{
    public override async Task<ReportCombatResultResponse> ReportCombatResult(
        ReportCombatResultRequest request,
        ServerCallContext context
    )
    {
        Guid commandId = ParseUuid(request.CommandId, "command_id");
        Guid combatId = ParseUuid(request.CombatId, "combat_id");
        Guid runId = ParseUuid(request.RunId, "run_id");
        Guid encounterId = ParseUuid(request.EncounterId, "encounter_id");
        EncounterOutcome outcome = request.Outcome switch
        {
            CombatOutcome.Won => EncounterOutcome.Won,
            CombatOutcome.Lost => EncounterOutcome.Lost,
            CombatOutcome.Fled => EncounterOutcome.Fled,
            _ => throw InvalidArgument("outcome must be WON, LOST or FLED."),
        };
        List<DomainHeroFinalState> heroes =
        [
            .. request.Heroes.Select(hero => new DomainHeroFinalState(
                ParseUuid(hero.HeroId, "heroes.hero_id"),
                hero.CurrentHp,
                hero.CurrentMana,
                hero.KnockedOut
            )),
        ];
        List<Guid> defeated =
        [
            .. request.DefeatedElementIds.Select(id => ParseUuid(id, "defeated_element_ids")),
        ];

        using IDisposable commandScope = LogContext.PushProperty("CommandId", commandId);
        using IDisposable dungeonScope = LogContext.PushProperty("DungeonId", runId);
        using IDisposable combatScope = LogContext.PushProperty("CombatId", combatId);
        using IDisposable encounterScope = LogContext.PushProperty("EncounterId", encounterId);
        logger.Information(
            "gRPC request {CommandId}: combat {CombatId} of run {RunId}, encounter {EncounterId} ended {Outcome}.",
            commandId,
            combatId,
            runId,
            encounterId,
            outcome
        );

        DateTimeOffset? endedAt;
        DateTimeOffset? startedAt;
        try
        {
            endedAt = request.EndedAt?.ToDateTimeOffset();
            startedAt = request.StartedAt?.ToDateTimeOffset();
        }
        catch (InvalidOperationException)
        {
            throw InvalidArgument("started_at and ended_at must be valid timestamps.");
        }

        var definitions = new Dictionary<Guid, Guid>();
        foreach (var (element, definition) in request.DefeatedDefinitions)
        {
            Guid id = ParseUuid(element, "defeated_definitions");
            if (
                !defeated.Contains(id)
                || !definitions.TryAdd(id, ParseUuid(definition, "defeated_definitions"))
            )
                throw InvalidArgument(
                    "Each definition must belong to a distinct defeated element."
                );
        }
        string runStatus = await mediator.Send(
            new ResolveEncounterCommand(
                runId,
                encounterId,
                combatId,
                outcome,
                heroes,
                defeated,
                endedAt,
                startedAt,
                request.HasIsSimulated ? request.IsSimulated : null
            )
            {
                DefeatedDefinitions = definitions,
            },
            context.CancellationToken
        );

        GetDungeonRunByIdResult snapshot = await mediator.Send(
            new GetDungeonRunByIdQuery(runId),
            context.CancellationToken
        );
        using IDisposable sessionScope = LogContext.PushProperty(
            "GameSessionId",
            snapshot.GameSessionId
        );
        logger.Information(
            "Combat {CombatId} settled encounter {EncounterId} of dungeon run {DungeonId} (game session {GameSessionId}): run {RunStatus}.",
            combatId,
            encounterId,
            runId,
            snapshot.GameSessionId,
            runStatus
        );
        await dungeonHub.Clients.Group(DungeonHub.GroupName(runId)).DungeonStateChanged(snapshot);

        return new ReportCombatResultResponse { RunStatus = runStatus };
    }

    private static Guid ParseUuid(string value, string field)
    {
        if (!Guid.TryParse(value, out Guid id) || id == Guid.Empty)
        {
            throw InvalidArgument($"{field} must be a valid, non-empty UUID.");
        }

        return id;
    }

    private static RpcException InvalidArgument(string detail) =>
        new(new Status(StatusCode.InvalidArgument, detail));
}
