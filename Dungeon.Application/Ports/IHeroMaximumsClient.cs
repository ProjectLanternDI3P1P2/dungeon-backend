using Dungeon.Domain.ValueObjects;

namespace Dungeon.Application.Ports;

/// <summary>Application port reading the full health and mana of a hero, owned by Player.</summary>
public interface IHeroMaximumsClient
{
    /// <exception cref="ServiceUnavailableException">Player did not give usable maximums.</exception>
    Task<HeroMaximums> GetMaximumsAsync(Guid heroId, CancellationToken cancellationToken);
}
