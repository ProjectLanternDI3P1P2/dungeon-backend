using Dungeon.Application.Ports;
using Dungeon.Infrastructure.Grpc.Clients;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Reward.Contracts.V1;

namespace Dungeon.Test.Infrastructure.Grpc;

public sealed class HeroEquipmentGrpcClientTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetEquipmentAsync_OnlyReturnsDistinctItemsForTheRequestedHero(bool sameHero)
    {
        var inventory = new Mock<RewardInventoryService.RewardInventoryServiceClient>();
        Guid heroId = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        var sword = new EquippedItem
        {
            ItemInstanceId = Guid.NewGuid().ToString(),
            Type = "TWO_HANDED_SWORD",
            Name = "Moonblade",
            Rarity = "RARE",
            VisualKey = "twinblade",
        };
        var reply = new ActiveEquipmentReply
        {
            HeroId = (sameHero ? heroId : Guid.NewGuid()).ToString(),
            Slots =
            {
                new ActiveEquipmentSlot { EquippedItem = sword },
                new ActiveEquipmentSlot(),
                new ActiveEquipmentSlot { EquippedItem = sword },
            },
        };
        inventory
            .Setup(service =>
                service.GetActiveEquipmentAsync(
                    It.Is<GetActiveEquipmentRequest>(request =>
                        request.HeroId == heroId.ToString()
                    ),
                    null,
                    It.IsAny<DateTime?>(),
                    token
                )
            )
            .Returns(Reply(Task.FromResult(reply)));
        var client = new HeroEquipmentGrpcClient(
            inventory.Object,
            NullLogger<HeroEquipmentGrpcClient>.Instance
        );

        var equipment = await client.GetEquipmentAsync(heroId, token);

        if (sameHero)
            equipment
                .Should()
                .Equal(
                    new HeroEquipmentItem(sword.Type, sword.Name, sword.Rarity)
                    {
                        VisualKey = sword.VisualKey,
                    }
                );
        else
            equipment.Should().BeNull();
    }

    [Theory]
    [InlineData(StatusCode.NotFound)]
    [InlineData(StatusCode.Unavailable)]
    public async Task GetEquipmentAsync_DistinguishesMissingInventoryFromUnavailableRewards(
        StatusCode status
    )
    {
        var inventory = new Mock<RewardInventoryService.RewardInventoryServiceClient>();
        inventory
            .Setup(service =>
                service.GetActiveEquipmentAsync(
                    It.IsAny<GetActiveEquipmentRequest>(),
                    null,
                    It.IsAny<DateTime?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(
                Reply(
                    Task.FromException<ActiveEquipmentReply>(
                        new RpcException(new Status(status, "Reward inventory test"))
                    )
                )
            );
        var client = new HeroEquipmentGrpcClient(
            inventory.Object,
            NullLogger<HeroEquipmentGrpcClient>.Instance
        );

        var equipment = await client.GetEquipmentAsync(
            Guid.NewGuid(),
            TestContext.Current.CancellationToken
        );

        if (status == StatusCode.NotFound)
            equipment.Should().BeEmpty();
        else
            equipment.Should().BeNull();
    }

    private static AsyncUnaryCall<ActiveEquipmentReply> Reply(
        Task<ActiveEquipmentReply> response
    ) =>
        new(
            response,
            Task.FromResult(new Metadata()),
            () => Status.DefaultSuccess,
            () => [],
            () => { }
        );
}
