using Dungeon.Application.Ports;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.ValueObjects;
using Dungeon.Infrastructure.Grpc.Clients;
using Dungeon.Infrastructure.Grpc.Configuration;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.Options;
using Moq;
using Reward.Contracts.V1;

namespace Dungeon.Test.Infrastructure.Grpc;

public sealed class RewardGrpcClientTests
{
    private readonly Mock<RewardInventoryService.RewardInventoryServiceClient> _inventory = new();
    private readonly RewardGrpcClient _client;
    private UseRunConsumableRequest? _sent;

    public RewardGrpcClientTests()
    {
        _client = new RewardGrpcClient(
            new Mock<RewardLootService.RewardLootServiceClient>().Object,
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
        IReadOnlyList<PotionEffect> effects = await _client.UseRunConsumableAsync(
            heroId,
            potionId,
            "run:command",
            [PotionEffectKind.RestoreHp, PotionEffectKind.RestoreMana],
            TestContext.Current.CancellationToken
        );

        // Assert
        effects
            .Should()
            .Equal(
                new PotionEffect(PotionEffectKind.RestoreHp, true, 25),
                new PotionEffect(PotionEffectKind.RestoreMana, false, 10)
            );
        _sent!.HeroId.Should().Be(heroId.ToString());
        _sent.ItemInstanceId.Should().Be(potionId.ToString());
        _sent.IdempotencyKey.Should().Be("run:command");
        _sent
            .UsefulEffects.Should()
            .Equal(
                ConsumableEffectCode.ConsumableEffectRestoreHp,
                ConsumableEffectCode.ConsumableEffectRestoreMana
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
            "run:command",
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
