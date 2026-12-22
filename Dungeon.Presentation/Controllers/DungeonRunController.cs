using Dungeon.Application.Features.DungeonRunUseCase.CreateDungeonRun;
using Dungeon.Application.Features.DungeonRunUseCase.DefeatFloorBoss;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunByGameSessionId;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunHeroes;
using Dungeon.Application.Features.DungeonRunUseCase.OpenChest;
using Dungeon.Presentation.DTO;
using Dungeon.Presentation.Hubs;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using ILogger = Serilog.ILogger;

namespace Dungeon.Presentation.Controllers;

/// <summary>
/// Run access, the heroes' appearance and chest opening. Moving goes through
/// <see cref="DungeonHub"/>.
/// </summary>
[ApiController]
[Route("api/v1/dungeon-runs")]
public sealed class DungeonRunController(
    IMediator mediator,
    IHubContext<DungeonHub, IDungeonClient> dungeonHub,
    IHostEnvironment environment,
    ILogger logger
) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] CreateDungeonRunDto createDungeonRunDto,
        CancellationToken cancellationToken
    )
    {
        Guid runId = createDungeonRunDto.RunId ?? Guid.CreateVersion7();
        logger.Information(
            "Received request to create dungeon run {RunId} for game session {GameSessionId}.",
            runId,
            createDungeonRunDto.GameSessionId
        );

        await mediator.Send(
            new CreateDungeonRunCommand(
                runId,
                createDungeonRunDto.GameSessionId,
                createDungeonRunDto.Seed,
                SandboxHeroIds: PartyOf(createDungeonRunDto)
            ),
            cancellationToken
        );
        // By game session: when the session already had its run, that run is the answer.
        var run = await mediator.Send(
            new GetDungeonRunByGameSessionIdQuery(createDungeonRunDto.GameSessionId),
            cancellationToken
        );

        logger.Information("Dungeon run {RunId} created with seed {Seed}.", run.Id, run.Seed);
        return CreatedAtAction(nameof(GetById), new { runId = run.Id }, run);
    }

    [HttpGet("{runId:guid}")]
    public async Task<IActionResult> GetById(Guid runId, CancellationToken cancellationToken)
    {
        logger.Information("Received request to get dungeon run {RunId}.", runId);

        var run = await mediator.Send(new GetDungeonRunByIdQuery(runId), cancellationToken);

        return Ok(run);
    }

    /// <summary>
    /// The heroes of the run and the appearance chosen for each in Player's hero editor,
    /// read when the client loads the run. A hero Player cannot describe gets the default
    /// appearance, flagged by <c>isDefaultAppearance</c>, instead of failing the request.
    /// </summary>
    [HttpGet("{runId:guid}/heroes")]
    public async Task<IActionResult> GetHeroes(Guid runId, CancellationToken cancellationToken)
    {
        logger.Information("Received request to get the heroes of dungeon run {RunId}.", runId);

        var heroes = await mediator.Send(new GetDungeonRunHeroesQuery(runId), cancellationToken);

        return Ok(heroes);
    }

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

    /// <summary>
    /// The heroes the caller asks to bring along. Nothing here proves a hero is the caller's,
    /// so only the development launcher may name them; the real flow is Player's gRPC call,
    /// which sends the heroes of the game session. Anywhere else the list is ignored.
    /// </summary>
    private List<Guid>? PartyOf(CreateDungeonRunDto dto)
    {
        if (dto.HeroIds is not { Count: > 0 })
        {
            return null;
        }

        if (!environment.IsDevelopment())
        {
            logger.Warning(
                "Hero ids ignored on the REST creation of a run for game session {GameSessionId}: only Player's gRPC call may name the party.",
                dto.GameSessionId
            );
            return null;
        }

        return [.. dto.HeroIds.Where(heroId => heroId != Guid.Empty).Distinct()];
    }
}
