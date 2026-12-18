namespace Dungeon.Application.Models;

/// <summary>
/// How long a run started for a party waits for that party to join it. The run, its heroes
/// and its <c>dungeon-run-started</c> fact stay reserved until a member joins; past the
/// timeout the run is abandoned and its heroes are free (ADR-GLOB-005, reserve then confirm).
/// </summary>
/// <param name="Enabled">False starts every run confirmed, as before the saga.</param>
public sealed record RunReservationPolicy(bool Enabled, TimeSpan ConfirmationTimeout)
{
    public static RunReservationPolicy Disabled { get; } = new(false, TimeSpan.Zero);

    /// <summary>The deadline of a run started at <paramref name="startedAt"/>; null when disabled.</summary>
    public DateTimeOffset? DeadlineFor(DateTimeOffset startedAt) =>
        Enabled ? startedAt + ConfirmationTimeout : null;
}
