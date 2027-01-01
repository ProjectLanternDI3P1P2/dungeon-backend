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
        PartyMember? opener,
        CancellationToken cancellationToken
    )
    {
        RewardGrpcClientOptions settings = options.Value;
        ChestLootReply reply;
        try
        {
            var request = new GenerateChestLootRequest
            {
                CommandId = commandId.ToString(),
                DungeonRunId = dungeonRunId.ToString(),
                ChestId = chestId.ToString(),
                Floor = floor,
                Difficulty = difficulty,
                OpenerHeroId = opener?.HeroId.ToString() ?? string.Empty,
            };
            if (opener is { } member)
                request.OpenerPlayerId = member.PlayerId.ToString("D");
            reply = await client.GenerateChestLootAsync(
                request,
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
                )
                {
                    Type = item.Type,
                    VisualKey = item.VisualKey,
                })
                .ToList(),
            Guid.TryParse(reply.OpenerHeroId, out Guid openerId) ? openerId : null,
            reply.AlreadyClaimed
        );
    }

    public async Task RefillRunFlasksAsync(
        Guid heroId,
        Guid runId,
        string classCode,
        Guid playerId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var request = new RefillRunFlasksRequest
            {
                HeroId = heroId.ToString(),
                RunId = runId.ToString(),
                ClassCode = classCode,
                PlayerId = playerId.ToString("D"),
            };
            await inventoryClient.RefillRunFlasksAsync(
                request,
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

    public async Task<ConsumedPotion> UseRunConsumableAsync(
        Guid heroId,
        Guid itemInstanceId,
        ConsumableUse use,
        IReadOnlyCollection<PotionEffectKind> usefulEffects,
        CancellationToken cancellationToken
    )
    {
        var request = new UseRunConsumableRequest
        {
            HeroId = heroId.ToString(),
            ItemInstanceId = itemInstanceId.ToString(),
            IdempotencyKey = use.IdempotencyKey,
            RunId = use.RunId.ToString("D"),
            UseId = use.UseId.ToString("D"),
            PlayerId = use.PlayerId.ToString("D"),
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

        // Older Reward versions do not echo the use ID. Never apply another command's debit.
        if (
            (reply.UseId.Length != 0 && reply.UseId != request.UseId)
            || (reply.ItemInstanceId.Length != 0 && reply.ItemInstanceId != request.ItemInstanceId)
        )
            throw new PotionRefusedException("Rewards returned a different consumable use.");
        return new ConsumedPotion(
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
            ],
            reply.AppliedAt?.ToDateTimeOffset()
        );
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
