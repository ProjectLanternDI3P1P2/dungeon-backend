extern alias PlayerContracts;
using Dungeon.Application.Ports;
using Dungeon.Infrastructure.Grpc.Configuration;
using Grpc.Core;
using Microsoft.Extensions.Options;
using PlayerContracts::Player.Contracts.V1;

namespace Dungeon.Infrastructure.Grpc.Clients;

public sealed class PlayerIdentityGrpcClient(
    PlayerIdentityService.PlayerIdentityServiceClient client,
    IOptions<PlayerGrpcClientOptions> options
) : IPlayerIdentityClient
{
    public async Task<Guid?> ResolvePlayerIdAsync(
        string externalUserId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            ResolvePlayerIdReply reply = await client.ResolvePlayerIdAsync(
                new ResolvePlayerIdRequest { ExternalUserId = externalUserId },
                deadline: DateTime.UtcNow.AddSeconds(options.Value.TimeoutSeconds),
                cancellationToken: cancellationToken
            );
            return Guid.TryParse(reply.PlayerId, out Guid playerId) && playerId != Guid.Empty
                ? playerId
                : throw new InvalidOperationException("Player returned an invalid player ID.");
        }
        catch (RpcException exception) when (exception.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        // A cancelled request is not a Player failure: let it end the request.
        catch (RpcException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ServiceUnavailableException("Player", exception);
        }
    }
}
