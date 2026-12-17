namespace Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunHeroes;

public sealed class GetDungeonRunHeroesResult
{
    public Guid RunId { get; init; }

    /// <summary>The heroes of the party, sorted by hero id so that every load lists them alike.</summary>
    public IReadOnlyList<RunHeroResult> Heroes { get; init; } = [];
}
