using Dungeon.Application.Ports;

namespace Dungeon.Application.Services;

/// <summary>How long a member may be away before the party sees them absent.</summary>
public sealed record PresenceRules(TimeSpan ReconnectionGrace)
{
    public static readonly PresenceRules Default = new(TimeSpan.FromSeconds(60));
}

/// <summary>The presence of a member of the party, as the snapshot shows it.</summary>
public static class PartyPresence
{
    /// <summary>A hub connection is open on the run.</summary>
    public const string Connected = "connected";

    /// <summary>Gone for less than the grace delay: likely a network drop, they may be back.</summary>
    public const string Disconnected = "disconnected";

    /// <summary>Gone for longer than the grace delay. The party never waits for anyone.</summary>
    public const string Absent = "absent";

    /// <summary>In the roster, but has not joined the run yet.</summary>
    public const string NotJoined = "notJoined";

    public static string Of(PlayerPresenceRecord? record, DateTimeOffset now, PresenceRules rules)
    {
        if (record is null)
        {
            return NotJoined;
        }

        if (record.Connected)
        {
            return Connected;
        }

        if (record.DisconnectedAt is not DateTimeOffset since)
        {
            return NotJoined;
        }

        return now - since >= rules.ReconnectionGrace ? Absent : Disconnected;
    }
}
