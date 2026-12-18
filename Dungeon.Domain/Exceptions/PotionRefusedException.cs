namespace Dungeon.Domain.Exceptions;

/// <summary>The potion cannot be drunk now; it stays in the bag.</summary>
public sealed class PotionRefusedException(string message) : DomainException(message);
