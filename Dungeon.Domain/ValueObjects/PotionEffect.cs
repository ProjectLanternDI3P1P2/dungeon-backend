using Dungeon.Domain.Enums;

namespace Dungeon.Domain.ValueObjects;

/// <param name="Percent">Whether the value is a share of the maximum, in percentage points.</param>
public sealed record PotionEffect(PotionEffectKind Kind, bool Percent, double Value)
{
    /// <summary>Rounded as Combat does: a potion gives the same amount in and out of a fight.</summary>
    public int Amount(int maximum) =>
        (int)Math.Clamp(Math.Round(Percent ? maximum * Value / 100 : Value), 0, int.MaxValue);
}
