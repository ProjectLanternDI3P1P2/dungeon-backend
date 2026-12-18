extern alias PlayerContracts;
using Dungeon.Application.Ports;
using Dungeon.Infrastructure.Grpc.Clients;
using Dungeon.Infrastructure.Grpc.Configuration;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.Options;
using Moq;
using PlayerContracts::Player.Contracts.V1;

namespace Dungeon.Test.Infrastructure.Grpc;

public sealed class PlayerIdentityGrpcClientTests
{
    [Fact]
    public async Task ResolvePlayerIdAsync_PlayerFails_SaysThatPlayerIsUnavailable()
    {
        // Arrange
        var service = new Mock<PlayerIdentityService.PlayerIdentityServiceClient>();
        service
            .Setup(x =>
                x.ResolvePlayerIdAsync(
                    It.IsAny<ResolvePlayerIdRequest>(),
                    It.IsAny<Metadata>(),
                    It.IsAny<DateTime?>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Throws(new RpcException(new Status(StatusCode.Unavailable, "failure")));
        var client = new PlayerIdentityGrpcClient(
            service.Object,
            Options.Create(new PlayerGrpcClientOptions())
        );

        // Act
        Func<Task> act = () =>
            client.ResolvePlayerIdAsync("subject", TestContext.Current.CancellationToken);

        // Assert
        await act.Should().ThrowAsync<ServiceUnavailableException>().WithMessage("Player *");
    }
}
