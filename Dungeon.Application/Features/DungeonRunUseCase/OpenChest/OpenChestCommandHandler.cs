using Dungeon.Application.Messaging;
using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using Dungeon.Domain.ValueObjects;
using MediatR;

namespace Dungeon.Application.Features.DungeonRunUseCase.OpenChest;

/// <summary>
/// Opens a chest once per run (US-DUNGEON-15.5). The run is locked first, so of two players
/// opening the same chest at the same time the second waits, then sees it opened and is
/// refused without asking Rewards anything.
/// </summary>
public sealed class OpenChestCommandHandler(
    IDungeonRunRepository dungeonRunRepository,
    IDungeonProvider dungeonProvider,
    IClock clock,
    IMessagePublisher messagePublisher,
    IRewardClient rewardClient
) : IRequestHandler<OpenChestCommand, ChestLoot>
{
    // TODO: derive this from the dungeon run once its difficulty is modelled.
    private const string DefaultRewardDifficulty = "NORMAL";

    public async Task<ChestLoot> Handle(
        OpenChestCommand request,
        CancellationToken cancellationToken
    )
    {
        if (
            request.CommandId is Guid commandId
            && !await dungeonRunRepository.TryRegisterCommandAsync(
                new DungeonCommandReceipt(
                    request.RunId,
                    commandId,
                    $"open-chest:{request.ElementId:D}"
                ),
                cancellationToken
            )
        )
        {
            return await ReplayAsync(request, cancellationToken);
        }

        await dungeonRunRepository.LockRunAsync(request.RunId, cancellationToken);
        DungeonRun run = await dungeonRunRepository.GetRequiredAsync(
            request.RunId,
            cancellationToken
        );
        DateTimeOffset openedAt = clock.UtcNow;

        // Refused before any call to Rewards when the chest is out of reach, already opened or
        // the party is in a fight.
        run.OpenChest(request.ElementId, dungeonProvider.Get(run), openedAt);

        // Rewards owns the contents; Dungeon only records the confirmed opening. The state change
        // is transactional with the command: a failed reward call or event publication rolls it
        // back, and a retry sends the same cause key.
        ChestLoot loot = await GenerateLootAsync(
            run.Id,
            run.CurrentFloor,
            request,
            cancellationToken
        );
        await messagePublisher.PublishAsync(
            ChestOpenedMessageFactory.Create(
                run.Id,
                run.GameSessionId,
                run.Seed.ToString(),
                run.CurrentFloor,
                request.ElementId,
                openedAt
            ),
            cancellationToken
        );

        return loot;
    }

    /// <summary>
    /// The command was accepted before (the client lost the answer): nothing opens again, and
    /// Rewards returns the loot it already generated for the same cause key.
    /// </summary>
    private async Task<ChestLoot> ReplayAsync(
        OpenChestCommand request,
        CancellationToken cancellationToken
    )
    {
        DungeonRun run = await dungeonRunRepository.GetRequiredAsync(
            request.RunId,
            cancellationToken
        );
        OpenedChest? opened = run.OpenedChests.FirstOrDefault(chest =>
            chest.ElementId == request.ElementId
        );
        if (opened is null)
        {
            throw new ChestNotFoundException(run.Id, run.CurrentFloor, request.ElementId);
        }

        return await GenerateLootAsync(run.Id, opened.Floor, request, cancellationToken);
    }

    private Task<ChestLoot> GenerateLootAsync(
        Guid runId,
        int floor,
        OpenChestCommand request,
        CancellationToken cancellationToken
    ) =>
        rewardClient.GenerateChestLootAsync(
            ChestRewardCause.For(runId, floor, request.ElementId),
            runId,
            request.ElementId,
            floor + 1,
            // Dungeon runs do not expose a difficulty yet; Rewards' local table uses NORMAL.
            DefaultRewardDifficulty,
            cancellationToken
        );
}
