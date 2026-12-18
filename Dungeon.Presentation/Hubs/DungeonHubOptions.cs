namespace Dungeon.Presentation.Hubs;

/// <summary>Settings of the Dungeon hub, section <c>DungeonHub</c>.</summary>
public sealed class DungeonHubOptions
{
    public const string SectionName = "DungeonHub";

    /// <summary>
    /// Whether a run started without a party, by the REST sandbox, may be joined by anyone.
    /// True in Development and in tests only: everywhere else, only the party joins a run.
    /// </summary>
    public bool AllowRunsWithoutRoster { get; init; }

    /// <summary>
    /// How long a member who lost the connection is shown <c>disconnected</c> before the party sees
    /// them <c>absent</c>. The party never waits; the member may come back at any time.
    /// </summary>
    public int ReconnectionGraceSeconds { get; init; } = 60;
}
