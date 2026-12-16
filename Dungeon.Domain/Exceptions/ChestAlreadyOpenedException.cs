namespace Dungeon.Domain.Exceptions;

/// <summary>A chest opens once per run: a second opening is refused and asks Rewards nothing.</summary>
public sealed class ChestAlreadyOpenedException(Guid runId, int floor, Guid elementId)
    : DomainException(
        $"Chest element '{elementId}' of floor {floor} of dungeon run '{runId}' is already opened."
    );
