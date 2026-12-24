namespace Dungeon.Application.Ports;

/// <summary>Application port for the Combat service operation <c>CreateCombat</c>.</summary>
public interface ICombatGateway
{
    /// <returns>The id of the fight Combat opened (the same one for a retried request).</returns>
    /// <exception cref="CombatUnavailableException">Combat cannot be reached or refused the fight.</exception>
    Task<CombatOpening> CreateCombatAsync(
        CombatEncounterRequest request,
        CancellationToken cancellationToken
    );
}

/// <summary>Authoritative start and provenance are absent from legacy Combat replies.</summary>
public sealed record CombatOpening(
    Guid CombatId,
    DateTimeOffset? StartedAt = null,
    bool? IsSimulated = null
);

/// <param name="EncounterId">Idempotency key of the call (command id).</param>
/// <param name="Floor">1-based floor (Combat's convention).</param>
/// <param name="DungeonLevel">The run's dungeon level: monsters grow with NG+ = level - 1.</param>
/// <param name="SpectatorPlayerIds">Players whose hero is a ghost: they watch the fight.</param>
public sealed record CombatEncounterRequest(
    Guid EncounterId,
    Guid RunId,
    Guid GameSessionId,
    int Floor,
    int? RoomId,
    bool IsBoss,
    IReadOnlyList<CombatEncounterHero> Heroes,
    IReadOnlyList<CombatEncounterMonster> Monsters,
    int DungeonLevel,
    IReadOnlyList<Guid> SpectatorPlayerIds
)
{
    public string RoomKey => Statistics.ExplorationJournal.RoomKey(Floor, RoomId);
}

/// <param name="PlayerId">Player who owns the hero; Combat lets only that player act with it.</param>
public sealed record CombatEncounterHero(
    Guid HeroId,
    int? CurrentHp,
    int? CurrentMana,
    Guid PlayerId
);

public sealed record CombatEncounterMonster(Guid ElementId, bool IsBoss, bool IsMiniBoss = false);

/// <summary>Combat could not open the fight; the encounter waits for a retry.</summary>
public sealed class CombatUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);
