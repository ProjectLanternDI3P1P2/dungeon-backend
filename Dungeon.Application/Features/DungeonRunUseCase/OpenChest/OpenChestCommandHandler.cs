using Dungeon.Application.Messaging;
using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using MediatR;

namespace Dungeon.Application.Features.DungeonRunUseCase.OpenChest;

public sealed class OpenChestCommandHandler(
    IDungeonRunRepository dungeonRunRepository,
    IDungeonProvider dungeonProvider,
    IClock clock,
    IMessagePublisher messagePublisher,
    IRewardClient rewardClient,
    IPlayerIdentityClient playerIdentity
) : IRequestHandler<OpenChestCommand, ChestLoot>
{
    // TODO: derive this from the dungeon run once its difficulty is modelled.
    private const string DefaultRewardDifficulty = "NORMAL";

    public async Task<ChestLoot> Handle(
        OpenChestCommand request,
        CancellationToken cancellationToken
    )
    {
        DungeonRun run = await dungeonRunRepository.GetRequiredAsync(
            request.RunId,
            cancellationToken
        );
        Guid? heroId = null;
        Guid? callerPlayerId = null;
        if (run.HasRoster)
        {
            if (
                string.IsNullOrWhiteSpace(request.ExternalUserId)
                || await playerIdentity.ResolvePlayerIdAsync(
                    request.ExternalUserId,
                    cancellationToken
                )
                    is not { } playerId
            )
                throw new NotRunParticipantException(run.Id);

            var matches = run.Participants.Where(member => member.PlayerId == playerId).ToArray();
            if (matches.Length != 1)
                throw new NotRunParticipantException(run.Id);
            heroId = matches[0].HeroId;
            callerPlayerId = playerId;
        }

        DateTimeOffset openedAt = clock.UtcNow;

        bool opened = run.OpenChest(
            request.ElementId,
            dungeonProvider.Get(run),
            openedAt,
            callerPlayerId
        );
        int rewardFloor = run.CurrentFloor + 1;
        ChestLoot loot = await rewardClient.GenerateChestLootAsync(
            request.ElementId,
            run.Id,
            request.ElementId,
            rewardFloor,
            // Dungeon runs do not expose a difficulty yet; Rewards' local table uses NORMAL.
            DefaultRewardDifficulty,
            heroId,
            cancellationToken
        );

        if (opened)
        {
            // Rewards owns the contents; Dungeon only records the confirmed opening and exposes
            // the returned list to the caller. The state mutation is transactional with the
            // command, so a failed reward call or event publication rolls it back.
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
        }

        // Never offer another participant's hero as a target for a claim.
        return loot with
        {
            OpenerHeroId = heroId == loot.OpenerHeroId ? heroId : null,
            ReservedForAnotherHero = loot.OpenerHeroId.HasValue && heroId != loot.OpenerHeroId,
        };
    }
}
