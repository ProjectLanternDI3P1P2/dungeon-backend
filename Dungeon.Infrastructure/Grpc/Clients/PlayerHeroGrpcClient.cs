extern alias PlayerContracts;
using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Domain.ValueObjects;
using Dungeon.Infrastructure.Grpc.Configuration;
using Grpc.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PlayerContracts::Player.Contracts.V1;
using Reward.Contracts.V1;

namespace Dungeon.Infrastructure.Grpc.Clients;

/// <summary>
/// gRPC adapter reading a hero from Player (<c>PlayerHeroService</c>). It reads the same
/// combatant snapshot as Combat, so that a hero has the same class, appearance and maximums in
/// the dungeon and in a fight. A failure to read the appearance is answered by null, never by
/// an exception: it is cosmetic, and a run must load even when Player cannot describe its
/// heroes. The maximums are never guessed: the same failure is an exception.
/// </summary>
public sealed class PlayerHeroGrpcClient(
    PlayerHeroService.PlayerHeroServiceClient client,
    IOptions<PlayerGrpcClientOptions> options,
    ILogger<PlayerHeroGrpcClient> logger,
    RewardInventoryService.RewardInventoryServiceClient equipment
) : IHeroAppearanceClient, IHeroMaximumsClient
{
    public async Task<HeroAppearance?> GetAppearanceAsync(
        Guid heroId,
        CancellationToken cancellationToken
    )
    {
        CombatantSnapshotReply reply;
        try
        {
            reply = await GetSnapshotAsync(heroId, cancellationToken);
        }
        // A cancelled request is not a Player failure: let it end the request.
        catch (RpcException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                exception,
                "Player could not give the appearance of hero {HeroId} ({StatusCode}: {Detail}).",
                heroId,
                exception.StatusCode,
                exception.Status.Detail
            );
            return null;
        }

        if (!IsUsable(reply, heroId))
        {
            logger.LogWarning(
                "Player gave an unusable appearance for hero {HeroId}: {Reply}.",
                heroId,
                reply
            );
            return null;
        }

        return new HeroAppearance(
            reply.Appearance.SkinTone,
            reply.Appearance.HairStyle,
            reply.Appearance.HasHairColor ? reply.Appearance.HairColor : null,
            reply.ClassCode,
            string.IsNullOrWhiteSpace(reply.Appearance.Gender) ? null : reply.Appearance.Gender
        );
    }

    public async Task<HeroMaximums> GetMaximumsAsync(
        Guid heroId,
        CancellationToken cancellationToken
    )
    {
        CombatantSnapshotReply reply;
        try
        {
            reply = await GetSnapshotAsync(heroId, cancellationToken);
        }
        catch (RpcException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ServiceUnavailableException("Player", exception);
        }

        // A hero without mana is valid, a hero without health is not.
        if (reply is not { MaxHp: > 0, MaxMana: >= 0 } || !IsAbout(reply, heroId))
            throw new ServiceUnavailableException("Player");
        try
        {
            var worn = await equipment.GetActiveEquipmentAsync(
                new GetActiveEquipmentRequest { HeroId = heroId.ToString() },
                new CallOptions(
                    deadline: DateTime.UtcNow.AddSeconds(2),
                    cancellationToken: cancellationToken
                )
            );
            if (!Guid.TryParse(worn.HeroId, out var owner) || owner != heroId)
                throw new ServiceUnavailableException("Reward");
            var mods = worn
                .Slots.Where(x => x.EquippedItem is not null)
                .Select(x => x.EquippedItem)
                .DistinctBy(x => x.ItemInstanceId)
                .SelectMany(x => x.Modifiers)
                .ToArray();
            int Stat(string code, int basis = 0)
            {
                double Sum(string type) =>
                    mods.Where(x => x.Stat == code && x.Type == type && double.IsFinite(x.Value))
                        .Sum(x => x.Value);
                return (int)
                    Math.Min(
                        int.MaxValue,
                        Math.Round(
                            Math.Max(0, basis + Sum("FLAT"))
                                * Math.Max(0, 100 + Sum("PERCENT"))
                                / 100,
                            MidpointRounding.AwayFromZero
                        )
                    );
            }
            return new HeroMaximums(
                Math.Max(1, Stat("MAX_HP", reply.MaxHp + 6 * Stat("ENDURANCE"))),
                Stat("MAX_MANA", reply.MaxMana + 3 * Stat("INTELLIGENCE")),
                Math.Min(50, Stat("HEALING_RECEIVED"))
            );
        }
        catch (RpcException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ServiceUnavailableException("Reward", exception);
        }
    }

    private async Task<CombatantSnapshotReply> GetSnapshotAsync(
        Guid heroId,
        CancellationToken cancellationToken
    ) =>
        await client.GetCombatantSnapshotAsync(
            new GetCombatantSnapshotRequest { HeroId = heroId.ToString() },
            new CallOptions(
                deadline: DateTime.UtcNow.AddSeconds(options.Value.TimeoutSeconds),
                cancellationToken: cancellationToken
            )
        );

    private static bool IsAbout(CombatantSnapshotReply reply, Guid heroId) =>
        Guid.TryParse(reply.HeroId, out Guid repliedHeroId) && repliedHeroId == heroId;

    /// <summary>
    /// Only what Dungeon needs to pass the codes on: the reply is about this hero and names a
    /// class, a skin and a hair style. Whether a code exists in the catalogue is Player's rule.
    /// </summary>
    private static bool IsUsable(CombatantSnapshotReply reply, Guid heroId) =>
        IsAbout(reply, heroId)
        && !string.IsNullOrWhiteSpace(reply.ClassCode)
        && reply.Appearance is { SkinTone: > 0 } appearance
        && !string.IsNullOrWhiteSpace(appearance.HairStyle);
}
