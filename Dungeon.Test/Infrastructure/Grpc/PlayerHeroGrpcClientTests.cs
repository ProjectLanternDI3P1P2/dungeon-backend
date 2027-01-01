extern alias PlayerContracts;
using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Domain.ValueObjects;
using Dungeon.Infrastructure.Grpc.Clients;
using Dungeon.Infrastructure.Grpc.Configuration;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using PlayerContracts::Player.Contracts.V1;
using Reward.Contracts.V1;

namespace Dungeon.Test.Infrastructure.Grpc;

public class PlayerHeroGrpcClientTests
{
    private readonly Mock<PlayerHeroService.PlayerHeroServiceClient> _serviceMock = new();
    private readonly Mock<RewardInventoryService.RewardInventoryServiceClient> _equipment = new();
    private readonly PlayerHeroGrpcClient _client;

    public PlayerHeroGrpcClientTests()
    {
        _client = new PlayerHeroGrpcClient(
            _serviceMock.Object,
            Options.Create(new PlayerGrpcClientOptions()),
            NullLogger<PlayerHeroGrpcClient>.Instance,
            _equipment.Object
        );
    }

    [Fact]
    public async Task GetAppearanceAsync_ChosenAppearance_MapsTheReply()
    {
        // Arrange
        Guid heroId = Guid.NewGuid();
        Answer(
            Snapshot(
                heroId,
                "mage",
                new HeroAppearanceReply
                {
                    SkinTone = 4,
                    HairStyle = "dap1",
                    HairColor = 7,
                    Gender = "male",
                }
            )
        );

        // Act
        HeroAppearance? appearance = await _client.GetAppearanceAsync(
            heroId,
            TestContext.Current.CancellationToken
        );

        // Assert
        appearance.Should().Be(new HeroAppearance(4, "dap1", 7, "mage", "male"));
        _serviceMock.Verify(service =>
            service.GetCombatantSnapshotAsync(
                It.Is<GetCombatantSnapshotRequest>(request => request.HeroId == heroId.ToString()),
                It.IsAny<CallOptions>()
            )
        );
    }

    [Fact]
    public async Task GetAppearanceAsync_BaldHero_HasNoHairColor()
    {
        // Arrange: Player leaves hair_color absent for a bald hero, and the gender empty when it
        // is older than that field.
        Guid heroId = Guid.NewGuid();
        Answer(
            Snapshot(
                heroId,
                "warrior",
                new HeroAppearanceReply { SkinTone = 2, HairStyle = "bald" }
            )
        );

        // Act
        HeroAppearance? appearance = await _client.GetAppearanceAsync(
            heroId,
            TestContext.Current.CancellationToken
        );

        // Assert
        appearance.Should().Be(new HeroAppearance(2, "bald", null, "warrior"));
    }

    [Theory]
    [InlineData(StatusCode.NotFound)]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    [InlineData(StatusCode.Internal)]
    public async Task GetAppearanceAsync_PlayerFails_ReturnsNull(StatusCode statusCode)
    {
        // Arrange
        Fail(new RpcException(new Status(statusCode, "failure")));

        // Act
        HeroAppearance? appearance = await _client.GetAppearanceAsync(
            Guid.NewGuid(),
            TestContext.Current.CancellationToken
        );

        // Assert
        appearance.Should().BeNull();
    }

    [Theory]
    [InlineData("another-hero", "mage", 3, "bob1")]
    [InlineData(null, "", 3, "bob1")]
    [InlineData(null, "mage", 0, "bob1")]
    [InlineData(null, "mage", 3, "")]
    public async Task GetAppearanceAsync_MalformedReply_ReturnsNull(
        string? repliedHeroId,
        string classCode,
        int skinTone,
        string hairStyle
    )
    {
        // Arrange: null stands for the requested hero's own id.
        Guid heroId = Guid.NewGuid();
        Answer(
            new CombatantSnapshotReply
            {
                HeroId = repliedHeroId ?? heroId.ToString(),
                ClassCode = classCode,
                Appearance = new HeroAppearanceReply
                {
                    SkinTone = skinTone,
                    HairStyle = hairStyle,
                    HairColor = 1,
                },
            }
        );

        // Act
        HeroAppearance? appearance = await _client.GetAppearanceAsync(
            heroId,
            TestContext.Current.CancellationToken
        );

        // Assert
        appearance.Should().BeNull();
    }

    [Fact]
    public async Task GetAppearanceAsync_SnapshotWithoutAppearance_ReturnsNull()
    {
        // Arrange
        Guid heroId = Guid.NewGuid();
        Answer(Snapshot(heroId, "mage", null));

        // Act
        HeroAppearance? appearance = await _client.GetAppearanceAsync(
            heroId,
            TestContext.Current.CancellationToken
        );

        // Assert
        appearance.Should().BeNull();
    }

    [Fact]
    public async Task GetAppearanceAsync_RequestCancelled_LetsTheCancellationThrough()
    {
        // Arrange
        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();
        Fail(new RpcException(new Status(StatusCode.Cancelled, "cancelled")));

        // Act
        Func<Task> act = () => _client.GetAppearanceAsync(Guid.NewGuid(), cancellation.Token);

        // Assert
        await act.Should().ThrowAsync<RpcException>();
    }

    private void Equipment(ActiveEquipmentReply reply) =>
        _equipment
            .Setup(x =>
                x.GetActiveEquipmentAsync(
                    It.IsAny<GetActiveEquipmentRequest>(),
                    It.IsAny<CallOptions>()
                )
            )
            .Returns(
                new AsyncUnaryCall<ActiveEquipmentReply>(
                    Task.FromResult(reply),
                    Task.FromResult(new Metadata()),
                    () => Status.DefaultSuccess,
                    () => new Metadata(),
                    () => { }
                )
            );

    [Fact]
    public async Task Maximums_UseEachEquippedInstanceOnce()
    {
        Guid id = Guid.NewGuid();
        Answer(
            new CombatantSnapshotReply
            {
                HeroId = id.ToString(),
                MaxHp = 100,
                MaxMana = 30,
            }
        );
        var item = new EquippedItem
        {
            ItemInstanceId = "polearm",
            Modifiers =
            {
                new CombatModifier
                {
                    Stat = "ENDURANCE",
                    Type = "FLAT",
                    Value = 3,
                },
                new CombatModifier
                {
                    Stat = "MAX_HP",
                    Type = "PERCENT",
                    Value = 10,
                },
                new CombatModifier
                {
                    Stat = "MAX_MANA",
                    Type = "FLAT",
                    Value = 7,
                },
            },
        };
        Equipment(
            new ActiveEquipmentReply
            {
                HeroId = id.ToString(),
                Slots =
                {
                    new ActiveEquipmentSlot { EquippedItem = item },
                    new ActiveEquipmentSlot { EquippedItem = item },
                },
            }
        );
        (await _client.GetMaximumsAsync(id, TestContext.Current.CancellationToken))
            .Should()
            .Be(new HeroMaximums(130, 37));
    }

    [Fact]
    public async Task GetMaximumsAsync_HeroWithoutMana_MapsTheReply()
    {
        // Arrange
        Guid heroId = Guid.NewGuid();
        Answer(new CombatantSnapshotReply { HeroId = heroId.ToString(), MaxHp = 99 });
        Equipment(new ActiveEquipmentReply { HeroId = heroId.ToString() });

        // Act
        HeroMaximums maximums = await _client.GetMaximumsAsync(
            heroId,
            TestContext.Current.CancellationToken
        );

        // Assert
        maximums.Should().Be(new HeroMaximums(99, 0));
    }

    [Theory]
    [InlineData(StatusCode.NotFound)]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    public async Task GetMaximumsAsync_PlayerFails_SaysThatPlayerIsUnavailable(
        StatusCode statusCode
    )
    {
        // Arrange
        Fail(new RpcException(new Status(statusCode, "failure")));

        // Act
        Func<Task> act = () =>
            _client.GetMaximumsAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        // Assert
        await act.Should().ThrowAsync<ServiceUnavailableException>().WithMessage("Player *");
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 99)]
    public async Task GetMaximumsAsync_UnusableReply_IsNotGuessed(bool sameHero, int maxHp)
    {
        // Arrange
        Guid heroId = Guid.NewGuid();
        Guid repliedHeroId = sameHero ? heroId : Guid.NewGuid();
        Answer(new CombatantSnapshotReply { HeroId = repliedHeroId.ToString(), MaxHp = maxHp });

        // Act
        Func<Task> act = () =>
            _client.GetMaximumsAsync(heroId, TestContext.Current.CancellationToken);

        // Assert
        await act.Should().ThrowAsync<ServiceUnavailableException>();
    }

    private static CombatantSnapshotReply Snapshot(
        Guid heroId,
        string classCode,
        HeroAppearanceReply? appearance
    ) =>
        new()
        {
            HeroId = heroId.ToString(),
            ClassCode = classCode,
            Appearance = appearance,
        };

    private void Answer(CombatantSnapshotReply reply) => Setup(Task.FromResult(reply));

    private void Fail(RpcException exception) =>
        Setup(Task.FromException<CombatantSnapshotReply>(exception));

    private void Setup(Task<CombatantSnapshotReply> response) =>
        _serviceMock
            .Setup(service =>
                service.GetCombatantSnapshotAsync(
                    It.IsAny<GetCombatantSnapshotRequest>(),
                    It.IsAny<CallOptions>()
                )
            )
            .Returns(
                new AsyncUnaryCall<CombatantSnapshotReply>(
                    response,
                    Task.FromResult(new Metadata()),
                    () => Status.DefaultSuccess,
                    () => [],
                    () => { }
                )
            );
}
