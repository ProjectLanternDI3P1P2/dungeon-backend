namespace Dungeon.Domain.ValueObjects;

/// <summary>The full health and mana of a hero, as Player computes them for a fight.</summary>
public sealed record HeroMaximums(int Hp, int Mana, int HealingReceived = 0);
