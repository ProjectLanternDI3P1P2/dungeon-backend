using Dungeon.Application.Ports;
using Grpc.Core;
using Microsoft.Extensions.Logging;
using Reward.Contracts.V1;

namespace Dungeon.Infrastructure.Grpc.Clients;

public sealed class HeroEquipmentGrpcClient(
    RewardInventoryService.RewardInventoryServiceClient client,
    ILogger<HeroEquipmentGrpcClient> logger
) : IHeroEquipmentClient
{
    public async Task<IReadOnlyList<HeroEquipmentItem>?> GetEquipmentAsync(
        Guid heroId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reply = await client.GetActiveEquipmentAsync(
                new GetActiveEquipmentRequest { HeroId = heroId.ToString("D") },
                deadline: DateTime.UtcNow.AddSeconds(1),
                cancellationToken: cancellationToken
            );
            if (!Guid.TryParse(reply.HeroId, out var owner) || owner != heroId)
                return null;

            return
            [
                .. reply
                    .Slots.Where(slot => slot.EquippedItem is not null)
                    .Select(slot => slot.EquippedItem)
                    .DistinctBy(item => item.ItemInstanceId)
                    .Select(item => new HeroEquipmentItem(item.Type, item.Name, item.Rarity)
                    {
                        VisualKey = item.VisualKey,
                    }),
            ];
        }
        catch (RpcException exception) when (!cancellationToken.IsCancellationRequested)
        {
            if (exception.StatusCode == StatusCode.NotFound)
                return [];

            logger.LogWarning(exception, "Could not read the equipment of hero {HeroId}.", heroId);
            return null;
        }
    }
}
