using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.ValueObjects;
using Dungeon.Infrastructure.Grpc.Configuration;
using Grpc.Core;
using Microsoft.Extensions.Options;
using Reward.Contracts.V1;

namespace Dungeon.Infrastructure.Grpc.Clients;

/// <summary>gRPC adapter for the Reward service's idempotent chest-loot and potion operations.</summary>
public sealed class RewardGrpcClient(
    RewardLootService.RewardLootServiceClient client,
    RewardInventoryService.RewardInventoryServiceClient inventoryClient,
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

    public async Task RefillRunFlasksAsync(
        Guid heroId,
        Guid runId,
        string classCode,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await inventoryClient.RefillRunFlasksAsync(
                new RefillRunFlasksRequest
                {
                    HeroId = heroId.ToString(),
                    RunId = runId.ToString(),
                    ClassCode = classCode,
                },
                new CallOptions(
                    deadline: DateTime.UtcNow.AddSeconds(options.Value.TimeoutSeconds),
                    cancellationToken: cancellationToken
                )
            );
        }
        // A cancelled request is not a Rewards failure: let it end the request.
        catch (RpcException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ServiceUnavailableException("Rewards", exception);
        }
    }

    public async Task<IReadOnlyList<PotionEffect>> UseRunConsumableAsync(
        Guid heroId,
        Guid itemInstanceId,
        string idempotencyKey,
        IReadOnlyCollection<PotionEffectKind> usefulEffects,
        CancellationToken cancellationToken
    )
    {
        var request = new UseRunConsumableRequest
        {
            HeroId = heroId.ToString(),
            ItemInstanceId = itemInstanceId.ToString(),
            IdempotencyKey = idempotencyKey,
        };
        request.UsefulEffects.AddRange(
            usefulEffects.Select(kind =>
                kind == PotionEffectKind.RestoreHp
                    ? ConsumableEffectCode.ConsumableEffectRestoreHp
                    : ConsumableEffectCode.ConsumableEffectRestoreMana
            )
        );

        UseRunConsumableReply reply;
        try
        {
            reply = await inventoryClient.UseRunConsumableAsync(
                request,
                new CallOptions(
                    deadline: DateTime.UtcNow.AddSeconds(options.Value.TimeoutSeconds),
                    cancellationToken: cancellationToken
                )
            );
        }
        catch (RpcException exception)
            when (exception.StatusCode
                    is StatusCode.FailedPrecondition
                        or StatusCode.NotFound
                        or StatusCode.InvalidArgument
            )
        {
            throw new PotionRefusedException(exception.Status.Detail);
        }
        // A cancelled request is not a Rewards failure: let it end the request.
        catch (RpcException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ServiceUnavailableException("Rewards", exception);
        }

        return
        [
            .. Restoring(
                reply,
                ConsumableEffectCode.ConsumableEffectRestoreHp,
                PotionEffectKind.RestoreHp
            ),
            .. Restoring(
                reply,
                ConsumableEffectCode.ConsumableEffectRestoreMana,
                PotionEffectKind.RestoreMana
            ),
        ];
    }

    private static IEnumerable<PotionEffect> Restoring(
        UseRunConsumableReply reply,
        ConsumableEffectCode code,
        PotionEffectKind kind
    ) =>
        reply
            .Effects.Where(effect => effect.EffectCode == code)
            .Select(effect => new PotionEffect(
                kind,
                effect.ValueType == ModifierType.Percent,
                effect.Value
            ));
}
