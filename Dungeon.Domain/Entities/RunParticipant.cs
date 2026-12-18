using Dungeon.Domain.ValueObjects;

namespace Dungeon.Domain.Entities;

/// <summary>
/// A hero of the party exploring the run. Player owns the hero; the run only carries what
/// changes during the exploration: the hit points and mana left after a fight.
/// </summary>
public sealed class RunParticipant
{
    // Required by EF Core.
    private RunParticipant() { }

    public Guid HeroId { get; private set; }

    /// <summary>Where the hero stands on the current floor: every hero has its own place (ADR-GLOB-013).</summary>
    public int X { get; private set; }

    public int Y { get; private set; }

    public Position Position => new(X, Y);

    /// <summary>The hero stands in the gate down, waiting for the others (see <see cref="DungeonRun.GateDeadline"/>).</summary>
    public bool AtGate { get; private set; }

    /// <summary>
    /// Knocked out: no hit points left. A ghost still walks the floor but touches nothing, takes
    /// no part in a fight and is not hunted by the mobs.
    /// </summary>
    public bool IsGhost => CurrentHp == 0;

    /// <summary>The player who owns the hero, when Player supplied it; null for older runs.</summary>
    public Guid? PlayerId { get; private set; }

    /// <summary>Null until the first fight: full, as Player says.</summary>
    public int? CurrentHp { get; private set; }

    /// <summary>Null until the first fight: full, as Player says.</summary>
    public int? CurrentMana { get; private set; }

    internal static RunParticipant Join(Guid heroId, Guid? playerId = null, Position at = default)
    {
        if (heroId == Guid.Empty)
        {
            throw new ArgumentException("A participant needs a hero id.", nameof(heroId));
        }

        return new RunParticipant
        {
            HeroId = heroId,
            PlayerId = playerId,
            X = at.X,
            Y = at.Y,
        };
    }

    internal void MoveTo(Position tile)
    {
        X = tile.X;
        Y = tile.Y;
    }

    internal void EnterGate() => AtGate = true;

    internal void LeaveGate() => AtGate = false;

    internal void Keep(int currentHp, int currentMana)
    {
        CurrentHp = Math.Max(0, currentHp);
        CurrentMana = Math.Max(0, currentMana);
    }
}
