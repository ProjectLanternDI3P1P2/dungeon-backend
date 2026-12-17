namespace Dungeon.Application.Ports;

public interface IPlayerIdentityClient
{
    Task<Guid?> ResolvePlayerIdAsync(string externalUserId, CancellationToken cancellationToken);
}
