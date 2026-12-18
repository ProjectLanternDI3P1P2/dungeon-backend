using Dungeon.Application.Models;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.ValueObjects;

namespace Dungeon.Application.Ports;

/// <summary>Application port for the chest loot and the bags, owned by Rewards.</summary>
public interface IRewardClient
{
    Task<ChestLoot> GenerateChestLootAsync(
        Guid commandId,
        Guid dungeonRunId,
        Guid chestId,
        int floor,
        string difficulty,
        Guid? openerHeroId,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Takes one potion from the bag of the hero. The same key never takes a second one: it
    /// gets the effects of the first call again.
    /// </summary>
    /// <param name="usefulEffects">Rewards refuses, and takes nothing, when the potion has none of them.</param>
    /// <returns>The effects of the potion that work out of a fight, useful or not.</returns>
    /// <exception cref="PotionRefusedException">Rewards refused: nothing was taken.</exception>
    /// <exception cref="ServiceUnavailableException">The potion may have been taken: retry with the same key.</exception>
    Task<IReadOnlyList<PotionEffect>> UseRunConsumableAsync(
        Guid heroId,
        Guid itemInstanceId,
        string idempotencyKey,
        IReadOnlyCollection<PotionEffectKind> usefulEffects,
        CancellationToken cancellationToken
    );
}

/// <summary>
/// Rewards refused or could not generate the loot. Nothing was opened: retrying the same
/// command sends the same cause key, so Rewards never grants the chest twice.
/// </summary>
public sealed class RewardsUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);
