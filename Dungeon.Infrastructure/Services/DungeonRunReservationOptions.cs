namespace Dungeon.Infrastructure.Services;

/// <summary>
/// The saga that starts a run (ADR-GLOB-005, reserve then confirm): Dungeon reserves the run
/// and its heroes, Player commits its game session, the first member of the party who joins
/// confirms the run. Section <c>DungeonRunReservation</c>.
/// </summary>
public sealed class DungeonRunReservationOptions
{
    public const string SectionName = "DungeonRunReservation";

    /// <summary>False starts every run confirmed, as before the saga: the rollback switch.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// How long the party has to join a new run. Long enough for a slow client to load the
    /// dungeon; short enough that heroes of a failed start are not locked for long.
    /// </summary>
    public int ConfirmationTimeoutSeconds { get; init; } = 300;

    /// <summary>How often expired reservations are looked for.</summary>
    public int SweepIntervalSeconds { get; init; } = 30;

    /// <summary>Runs abandoned per transaction, so that one sweep never holds many locks.</summary>
    public int BatchSize { get; init; } = 100;

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ConfirmationTimeoutSeconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SweepIntervalSeconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(BatchSize);
    }
}
