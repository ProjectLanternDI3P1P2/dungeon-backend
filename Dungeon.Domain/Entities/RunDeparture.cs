namespace Dungeon.Domain.Entities;

/// <summary>Retains the time a starting hero left after its live participant row is gone.</summary>
public sealed record RunDeparture(Guid HeroId, Guid PlayerId, DateTimeOffset LeftAt);
