using Dungeon.Application.Ports;
using Dungeon.Application.Statistics;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using Dungeon.Domain.ValueObjects;
using MediatR;

namespace Dungeon.Application.Features.DungeonRunUseCase.DrinkPotion;

public sealed class DrinkPotionCommandHandler(
    IDungeonRunRepository dungeonRunRepository,
    IPlayerIdentityClient playerIdentity,
    IHeroMaximumsClient heroMaximums,
    IRewardClient rewardClient,
    IClock clock
) : IRequestHandler<DrinkPotionCommand, bool>
{
    public async Task<bool> Handle(DrinkPotionCommand request, CancellationToken cancellationToken)
    {
        var receipt = new DungeonCommandReceipt(
            request.RunId,
            request.CommandId,
            $"drink:{request.ItemInstanceId}"
        );
        if (!await dungeonRunRepository.TryRegisterCommandAsync(receipt, cancellationToken))
        {
            return false;
        }

        // Drinking costs no turn, so the concurrency check on the turn does not protect it. The
        // lock keeps a fight or another potion from slipping in once Rewards took this one.
        await dungeonRunRepository.LockAsync(request.RunId, cancellationToken);
        DungeonRun run = await dungeonRunRepository.GetRequiredAsync(
            request.RunId,
            cancellationToken
        );
        run.RequireExploring();

        RunParticipant hero = await playerIdentity.FindCallerHeroAsync(
            run,
            request.ExternalUserId,
            cancellationToken
        )
            ?? throw new PotionRefusedException(
                "This run has no party of players: no hero can drink the potion."
            );
        if (hero.IsGhost)
        {
            throw new GhostCannotInteractException(run.Id, hero.HeroId);
        }

        HeroMaximums maximums = await heroMaximums.GetMaximumsAsync(hero.HeroId, cancellationToken);
        IReadOnlyList<PotionEffectKind> usefulEffects = hero.UsefulEffects(maximums);
        if (usefulEffects.Count == 0)
        {
            throw new PotionRefusedException("Health and mana are already full.");
        }

        // Rewards takes the potion now, before the run is saved. If saving fails, the receipt is
        // rolled back with the run, and the retry gets the same effects without a second potion.
        ConsumedPotion potion = await rewardClient.UseRunConsumableAsync(
            hero.HeroId,
            request.ItemInstanceId,
            new ConsumableUse(request.RunId, request.CommandId, hero.PlayerId!.Value),
            usefulEffects,
            cancellationToken
        );
        var journal = new ExplorationJournal(dungeonRunRepository, run, clock.UtcNow);
        foreach (var effect in potion.Effects)
        {
            int hp = hero.CurrentHp ?? maximums.Hp;
            int mana = hero.CurrentMana ?? maximums.Mana;
            run.DrinkPotion(hero.HeroId, [effect], maximums);
            journal.Effect(hero, request.CommandId, maximums, hp, mana, potion.DebitedAt);
        }
        return true;
    }
}
