using Dungeon.Application.Ports;

namespace Dungeon.Test.TestSupport;

/// <summary>
/// Stands for Player in integration tests: a test player sends its player id as
/// <c>X-User-Id</c>, any other subject is unknown.
/// </summary>
public sealed class PlayerIdAsUserIdIdentityClient : IPlayerIdentityClient
{
    public Task<Guid?> ResolvePlayerIdAsync(
        string externalUserId,
        CancellationToken cancellationToken
    ) => Task.FromResult(Guid.TryParse(externalUserId, out Guid id) ? id : (Guid?)null);
}
