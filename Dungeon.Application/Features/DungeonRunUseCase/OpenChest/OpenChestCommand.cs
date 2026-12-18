using Dungeon.Application.Abstractions;
using Dungeon.Application.Models;

namespace Dungeon.Application.Features.DungeonRunUseCase.OpenChest;

/// <param name="ElementId">Stable ID of the item/chest on or next to the hero.</param>
/// <param name="CommandId">
/// Hub commands only: a replay of an accepted command returns the loot again without opening
/// anything. REST calls have none.
/// </param>
/// <param name="ExternalUserId">
/// The <c>X-User-Id</c> of the caller: in a run with a party, it must be one of its members.
/// </param>
public sealed record OpenChestCommand(
    Guid RunId,
    Guid ElementId,
    Guid? CommandId = null,
    string? ExternalUserId = null
) : ICommand<ChestLoot>;
