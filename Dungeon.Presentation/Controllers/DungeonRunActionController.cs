using Dungeon.Application.Features.DungeonRunUseCase.DefeatFloorBoss;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Features.DungeonRunUseCase.OpenChest;
using Dungeon.Presentation.DTO;
using Dungeon.Presentation.Hubs;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using ILogger = Serilog.ILogger;

namespace Dungeon.Presentation.Controllers;

/// <summary>The REST actions that change a run, each announced to its players.</summary>
[ApiController]
[Route("api/v1/dungeon-runs")]
public sealed class DungeonRunActionController(
    IMediator mediator,
    IHubContext<DungeonHub, IDungeonClient> dungeonHub,
    ILogger logger
) : ControllerBase
{
    /// <summary>
    /// Simulates a boss defeat in untracked exploration only. Returns 409 for Combat runs
    /// and for a hero outside the boss room.
    /// </summary>
    [HttpPost("{runId:guid}/boss-defeats")]
    public async Task<IActionResult> DefeatFloorBoss(
        Guid runId,
        CancellationToken cancellationToken
    )
    {
        logger.Information("Received boss defeat for dungeon run {RunId}.", runId);

        await mediator.Send(new DefeatFloorBossCommand(runId), cancellationToken);
        var run = await mediator.Send(new GetDungeonRunByIdQuery(runId), cancellationToken);

        // The players see the gate open without asking for it.
        await dungeonHub.Clients.Group(DungeonHub.GroupName(runId)).DungeonStateChanged(run);

        logger.Information(
            "Dungeon run {RunId}: boss of floor {Floor} defeated, status {Status}.",
            runId,
            run.CurrentFloor,
            run.Status
        );
        return Ok(run);
    }

    /// <summary>
    /// Opens the chest item on or next to the hero. Rewards generates the contents synchronously;
    /// Dungeon returns that list while retaining ownership of the opened state.
    /// </summary>
    [HttpPost("{runId:guid}/chests/{elementId:guid}/open")]
    public async Task<IActionResult> OpenChest(
        Guid runId,
        Guid elementId,
        [FromHeader(Name = DungeonHub.UserIdHeader)] string? subject,
        CancellationToken cancellationToken
    )
    {
        logger.Information(
            "Received request to open chest element {ElementId} in dungeon run {RunId}.",
            elementId,
            runId
        );

        var loot = await mediator.Send(
            new OpenChestCommand(runId, elementId, ExternalUserId: subject?.Trim() ?? string.Empty),
            cancellationToken
        );
        var run = await mediator.Send(new GetDungeonRunByIdQuery(runId), cancellationToken);

        await dungeonHub.Clients.Group(DungeonHub.GroupName(runId)).DungeonStateChanged(run);

        return Ok(new OpenChestResponse(run, loot));
    }
}
