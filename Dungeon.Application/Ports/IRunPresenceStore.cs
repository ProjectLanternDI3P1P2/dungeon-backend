namespace Dungeon.Application.Ports;

/// <summary>
/// Who of the party has a hub connection open on a run (US-DUNGEON-15.6). Persisted, so every
/// hub instance sees the same presence.
/// </summary>
public interface IRunPresenceStore
{
    /// <summary>Records an open connection and returns the presence of the player just before.</summary>
    Task<PlayerPresenceRecord?> ConnectAsync(
        Guid runId,
        Guid playerId,
        string connectionId,
        DateTimeOffset connectedAt,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Forgets a closed connection. Returns true when the player has none left on the run: it is
    /// then disconnected since <paramref name="disconnectedAt"/>.
    /// </summary>
    Task<bool> DisconnectAsync(
        Guid runId,
        Guid playerId,
        string connectionId,
        DateTimeOffset disconnectedAt,
        CancellationToken cancellationToken
    );

    /// <summary>The players of the run that joined it at least once.</summary>
    Task<IReadOnlyList<PlayerPresenceRecord>> GetAsync(
        Guid runId,
        CancellationToken cancellationToken
    );
}

/// <param name="Connected">At least one connection open on the run.</param>
/// <param name="DisconnectedAt">When the last connection closed; null while connected.</param>
public sealed record PlayerPresenceRecord(
    Guid PlayerId,
    bool Connected,
    DateTimeOffset? DisconnectedAt
);
