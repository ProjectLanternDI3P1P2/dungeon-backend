using Dungeon.Application.Abstractions;

namespace Dungeon.Application.Features.DungeonRunUseCase.MoveHero;

/// <param name="Direction">north, east, south or west: one tile per command.</param>
/// <param name="PlayerId">
/// The player who moves: their hero walks, nobody else's (ADR-GLOB-013). Null for a run without a
/// party (sandbox): the first hero walks.
/// </param>
public record MoveHeroCommand(Guid RunId, string Direction, Guid CommandId, Guid? PlayerId = null)
    : ICommand<bool>;
