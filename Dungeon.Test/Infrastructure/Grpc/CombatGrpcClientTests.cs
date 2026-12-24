using Combat.Contracts.V1;
using Dungeon.Application.Ports;
using Dungeon.Infrastructure.Grpc.Clients;
using Dungeon.Infrastructure.Grpc.Configuration;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.Options;
using Moq;

namespace Dungeon.Test.Infrastructure.Grpc;

public class CombatGrpcClientTests
{
    [Fact]
    public async Task CreateCombatAsync_SendsTheRunDungeonLevelThePlayersAndTheSpectators()
    {
        // Arrange
        Guid combatId = Guid.NewGuid();
        Guid playerId = Guid.NewGuid();
        Guid spectatorId = Guid.NewGuid();
        CreateCombatRequest? sent = null;
        Mock<CombatService.CombatServiceClient> service = new();
        service
            .Setup(client =>
                client.CreateCombatAsync(It.IsAny<CreateCombatRequest>(), It.IsAny<CallOptions>())
            )
            .Callback<CreateCombatRequest, CallOptions>((request, _) => sent = request)
            .Returns(
                new AsyncUnaryCall<CreateCombatResponse>(
                    Task.FromResult(
                        new CreateCombatResponse
                        {
                            CombatId = combatId.ToString(),
                            StartedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(
                                DateTimeOffset.UnixEpoch
                            ),
                            IsSimulated = false,
                        }
                    ),
                    Task.FromResult(new Metadata()),
                    () => Status.DefaultSuccess,
                    () => [],
                    () => { }
                )
            );
        CombatGrpcClient client = new(
            service.Object,
            Options.Create(new CombatGrpcClientOptions())
        );
        CombatEncounterRequest request = new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            2,
            1,
            false,
            [new CombatEncounterHero(Guid.NewGuid(), null, null, playerId)],
            [
                new CombatEncounterMonster(Guid.NewGuid(), false),
                new CombatEncounterMonster(Guid.NewGuid(), false, IsMiniBoss: true),
            ],
            3,
            [spectatorId]
        );

        // Act
        var result = await client.CreateCombatAsync(request, TestContext.Current.CancellationToken);

        // Assert
        result.Should().Be(new CombatOpening(combatId, DateTimeOffset.UnixEpoch, false));
        sent!.DungeonLevel.Should().Be(3);
        sent.RoomKey.Should().Be("f2/r1");
        (request with { RoomId = null }).RoomKey.Should().Be("f2/corridor");
        (request with { RoomId = 0 }).RoomKey.Should().Be("f2/r0");
        sent.Monsters[0].IsMiniBoss.Should().BeFalse();
        sent.Monsters[1].IsMiniBoss.Should().BeTrue();
        sent.Monsters[1].IsBoss.Should().BeFalse();
        sent.Participants.Single().PlayerId.Should().Be(playerId.ToString("D"));
        sent.SpectatorPlayerIds.Should().Equal(spectatorId.ToString("D"));
    }
}
