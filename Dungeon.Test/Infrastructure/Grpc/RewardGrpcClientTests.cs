using Dungeon.Application.Ports;
using Dungeon.Application.Statistics;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.ValueObjects;
using Dungeon.Infrastructure.Grpc.Clients;
using Dungeon.Infrastructure.Grpc.Configuration;
using FluentAssertions;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Extensions.Options;
using Moq;
using Reward.Contracts.V1;

namespace Dungeon.Test.Infrastructure.Grpc;

public sealed class RewardGrpcClientTests
{
    private readonly Mock<RewardInventoryService.RewardInventoryServiceClient> _inventory = new();
    private readonly Mock<RewardLootService.RewardLootServiceClient> _loot = new();
    private readonly RewardGrpcClient _client;
    private UseRunConsumableRequest? _sent;

    public RewardGrpcClientTests()
    {
        _client = new RewardGrpcClient(
            _loot.Object,
            _inventory.Object,
            Options.Create(new RewardGrpcClientOptions())
        );
    }

    [Fact]
    public async Task UseRunConsumableAsync_SeveralEffects_KeepsThoseThatWorkOutOfAFight()
    {
        // Arrange
        Guid heroId = Guid.NewGuid();
        Guid potionId = Guid.NewGuid();
        var reply = new UseRunConsumableReply();
        reply.Effects.AddRange([
            Effect(ConsumableEffectCode.ConsumableEffectRestoreHp, ModifierType.Percent, 25),
            Effect(ConsumableEffectCode.ConsumableEffectRegenHp, ModifierType.Flat, 5),
            Effect(ConsumableEffectCode.ConsumableEffectBuffAttack, ModifierType.Flat, 3),
            Effect(ConsumableEffectCode.ConsumableEffectRestoreMana, ModifierType.Flat, 10),
        ]);
        Setup(Task.FromResult(reply));

        // Act
        var use = new ConsumableUse(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var debitedAt = DateTimeOffset.UnixEpoch;
        reply.MergeFrom(
            new UseResultFields
            {
                UseId = use.UseId.ToString(),
                AppliedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(debitedAt),
            }.ToByteArray()
        );
        var accepted = await _client.UseRunConsumableAsync(
            heroId,
            potionId,
            use,
            [PotionEffectKind.RestoreHp, PotionEffectKind.RestoreMana],
            TestContext.Current.CancellationToken
        );

        // Assert
        accepted.DebitedAt.Should().Be(debitedAt);
        accepted
            .Effects.Should()
            .Equal(
                new PotionEffect(PotionEffectKind.RestoreHp, true, 25),
                new PotionEffect(PotionEffectKind.RestoreMana, false, 10)
            );
        _sent!.HeroId.Should().Be(heroId.ToString());
        _sent.ItemInstanceId.Should().Be(potionId.ToString());
        _sent.IdempotencyKey.Should().Be($"{use.RunId}:{use.UseId}");
        var extra = UseFields.Parser.ParseFrom(_sent.ToByteArray());
        extra.RunId.Should().Be(use.RunId.ToString());
        extra.UseId.Should().Be(use.UseId.ToString());
        extra.PlayerId.Should().Be(use.PlayerId.ToString());
        _sent
            .UsefulEffects.Should()
            .Equal(
                ConsumableEffectCode.ConsumableEffectRestoreHp,
                ConsumableEffectCode.ConsumableEffectRestoreMana
            );
    }

    [Fact]
    public async Task UseRunConsumableAsync_DifferentReceipt_CannotApplyEffects()
    {
        var reply = new UseRunConsumableReply();
        reply.MergeFrom(new UseResultFields { UseId = Guid.NewGuid().ToString() }.ToByteArray());
        Setup(Task.FromResult(reply));
        await FluentActions.Awaiting(UseAsync).Should().ThrowAsync<PotionRefusedException>();
    }

    [Fact]
    public async Task ChestAndRefill_UseTheBoundOwnersPlayerId()
    {
        var token = TestContext.Current.CancellationToken;
        Guid runId = Guid.NewGuid();
        Guid chestId = Guid.NewGuid();
        var member = new PartyMember(Guid.NewGuid(), Guid.NewGuid());
        _inventory
            .Setup(service =>
                service.RefillRunFlasksAsync(
                    It.IsAny<RefillRunFlasksRequest>(),
                    It.IsAny<CallOptions>()
                )
            )
            .Returns(Call(new RefillRunFlasksReply { Refilled = true }));
        _loot
            .Setup(service =>
                service.GenerateChestLootAsync(
                    It.IsAny<GenerateChestLootRequest>(),
                    It.IsAny<CallOptions>()
                )
            )
            .Returns(
                Call(
                    new ChestLootReply
                    {
                        RewardId = Guid.NewGuid().ToString(),
                        DungeonRunId = runId.ToString(),
                        ChestId = chestId.ToString(),
                        OpenerHeroId = member.HeroId.ToString(),
                        Floor = 1,
                    }
                )
            );

        await _client.RefillRunFlasksAsync(member.HeroId, runId, "mage", member.PlayerId, token);
        await _client.GenerateChestLootAsync(
            Guid.NewGuid(),
            runId,
            chestId,
            1,
            "NORMAL",
            member,
            token
        );

        var refill = (RefillRunFlasksRequest)_inventory.Invocations.Single().Arguments[0]!;
        RefillFields
            .Parser.ParseFrom(refill.ToByteArray())
            .PlayerId.Should()
            .Be(member.PlayerId.ToString());
        var open = (GenerateChestLootRequest)_loot.Invocations.Single().Arguments[0]!;
        LootFields
            .Parser.ParseFrom(open.ToByteArray())
            .OpenerPlayerId.Should()
            .Be(member.PlayerId.ToString());
        open.OpenerHeroId.Should().Be(member.HeroId.ToString());

        static AsyncUnaryCall<T> Call<T>(T result) =>
            new(
                Task.FromResult(result),
                Task.FromResult(new Metadata()),
                () => Status.DefaultSuccess,
                () => [],
                () => { }
            );
    }

    [Theory]
    [InlineData(StatusCode.FailedPrecondition)]
    [InlineData(StatusCode.NotFound)]
    [InlineData(StatusCode.InvalidArgument)]
    public async Task UseRunConsumableAsync_RewardsRefuses_KeepsItsMessage(StatusCode statusCode)
    {
        // Arrange
        const string message = "This item would have no effect now.";
        Fail(statusCode, message);

        // Act
        Func<Task> act = UseAsync;

        // Assert
        await act.Should().ThrowAsync<PotionRefusedException>().WithMessage(message);
    }

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    [InlineData(StatusCode.Aborted)]
    [InlineData(StatusCode.Internal)]
    public async Task UseRunConsumableAsync_RewardsFails_SaysThatRewardsIsUnavailable(
        StatusCode statusCode
    )
    {
        // Arrange
        Fail(statusCode, "failure");

        // Act
        Func<Task> act = UseAsync;

        // Assert
        await act.Should().ThrowAsync<ServiceUnavailableException>().WithMessage("Rewards *");
    }

    private Task UseAsync() =>
        _client.UseRunConsumableAsync(
            Guid.NewGuid(),
            Guid.NewGuid(),
            new ConsumableUse(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()),
            [PotionEffectKind.RestoreHp],
            TestContext.Current.CancellationToken
        );

    private static ConsumableEffect Effect(
        ConsumableEffectCode code,
        ModifierType type,
        double value
    ) =>
        new()
        {
            EffectCode = code,
            ValueType = type,
            Value = value,
        };

    private void Fail(StatusCode statusCode, string detail) =>
        Setup(
            Task.FromException<UseRunConsumableReply>(
                new RpcException(new Status(statusCode, detail))
            )
        );

    private void Setup(Task<UseRunConsumableReply> response) =>
        _inventory
            .Setup(service =>
                service.UseRunConsumableAsync(
                    It.IsAny<UseRunConsumableRequest>(),
                    It.IsAny<CallOptions>()
                )
            )
            .Callback((UseRunConsumableRequest request, CallOptions _) => _sent = request)
            .Returns(
                new AsyncUnaryCall<UseRunConsumableReply>(
                    response,
                    Task.FromResult(new Metadata()),
                    () => Status.DefaultSuccess,
                    () => [],
                    () => { }
                )
            );
}
