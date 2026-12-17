using Dungeon.Application.Models;

namespace Dungeon.Application.Ports;

/// <summary>Application port for synchronous chest-loot generation owned by Rewards.</summary>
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
}

/// <summary>
/// Rewards refused or could not generate the loot. Nothing was opened: retrying the same
/// command sends the same cause key, so Rewards never grants the chest twice.
/// </summary>
public sealed class RewardsUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);
