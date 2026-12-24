namespace Dungeon.Domain.Entities;

/// <summary>
/// A committed exploration fact. The run lock serializes actions and the database assigns
/// their order. Keep these rows separate from the graph loaded for every movement.
/// </summary>
public sealed record RunObservation(Guid RunId, string Data)
{
    public long Id { get; private set; }
}
