using Dungeon.Domain.Entities;

namespace Dungeon.Domain.Repositories;

public interface IPlayerRepository
{
    Task<Player?> GetPlayerByIdAsync(Guid playerId, CancellationToken cancellationToken);
    Task AddPlayerAsync(Player player, CancellationToken cancellationToken);

    /// <summary>Saves an integration message in the transaction of the command.</summary>
    void AddOutboxMessage(OutboxMessage message);
}
