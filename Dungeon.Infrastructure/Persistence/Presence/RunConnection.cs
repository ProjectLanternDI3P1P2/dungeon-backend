namespace Dungeon.Infrastructure.Persistence.Presence;

/// <summary>A hub connection open on a run. A player may have several (tabs, devices).</summary>
public sealed class RunConnection
{
    public required string ConnectionId { get; init; }

    public Guid RunId { get; init; }

    public Guid PlayerId { get; init; }

    public DateTimeOffset ConnectedAt { get; init; }
}

/// <summary>A player who joined a run at least once, and since when they have no connection.</summary>
public sealed class RunPresence
{
    public Guid RunId { get; init; }

    public Guid PlayerId { get; init; }

    /// <summary>Null while at least one connection is open.</summary>
    public DateTimeOffset? DisconnectedAt { get; set; }
}
