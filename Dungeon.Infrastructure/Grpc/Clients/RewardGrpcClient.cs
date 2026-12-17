using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Infrastructure.Grpc.Configuration;
using Grpc.Core;
using Microsoft.Extensions.Options;
using Reward.Contracts.V1;

namespace Dungeon.Infrastructure.Grpc.Clients;

/// <summary>gRPC adapter for the Reward service's idempotent chest-loot operation.</summary>
public sealed class RewardGrpcClient(
    RewardLootService.RewardLootServiceClient client,
    IOptions<RewardGrpcClientOptions> options
) : IRewardClient
{
    public async Task<ChestLoot> GenerateChestLootAsync(
        Guid commandId,
        Guid dungeonRunId,
        Guid chestId,
        int floor,
        string difficulty,
        Guid? openerHeroId,
        CancellationToken cancellationToken
    )
    {
        RewardGrpcClientOptions settings = options.Value;
        ChestLootReply reply;
        try
        {
            reply = await client.GenerateChestLootAsync(
                new GenerateChestLootRequest
                {
                    CommandId = commandId.ToString(),
                    DungeonRunId = dungeonRunId.ToString(),
                    ChestId = chestId.ToString(),
                    Floor = floor,
                    Difficulty = difficulty,
                    OpenerHeroId = openerHeroId?.ToString() ?? string.Empty,
                },
                new CallOptions(
                    deadline: DateTime.UtcNow.AddSeconds(settings.TimeoutSeconds),
                    cancellationToken: cancellationToken
                )
            );
        }
        catch (RpcException exception)
        {
            // Rewards down, deadline exceeded or a refusal: the chest stays closed and the client
            // retries with the same command, hence the same cause key.
            throw new RewardsUnavailableException(
                $"Rewards could not generate the chest loot ({exception.StatusCode}): {exception.Status.Detail}",
                exception
            );
        }

        return new ChestLoot(
            Guid.Parse(reply.RewardId),
            Guid.Parse(reply.DungeonRunId),
            Guid.Parse(reply.ChestId),
            reply.Floor,
            reply.Difficulty,
            reply.AlreadyGenerated,
            reply
                .Items.Select(item => new Dungeon.Application.Models.ChestLootItem(
                    Guid.Parse(item.ItemId),
                    item.Name,
                    item.Rarity,
                    item.Quantity
                ))
                .ToList(),
            Guid.TryParse(reply.OpenerHeroId, out Guid opener) ? opener : null,
            reply.AlreadyClaimed
        );
    }
}
