using Dungeon.Application.Abstractions;

namespace Dungeon.Application.Features.DungeonRunUseCase.DrinkPotion;

/// <param name="ItemInstanceId">The potion in the bag of the caller's hero, owned by Rewards.</param>
public sealed record DrinkPotionCommand(
    Guid RunId,
    Guid ItemInstanceId,
    string? ExternalUserId,
    Guid CommandId
) : ICommand<bool>;
