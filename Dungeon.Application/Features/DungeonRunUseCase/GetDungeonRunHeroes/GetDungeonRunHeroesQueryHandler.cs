using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Repositories;
using MediatR;

namespace Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunHeroes;

public sealed class GetDungeonRunHeroesQueryHandler(
    IDungeonRunRepository dungeonRunRepository,
    IHeroAppearanceClient heroAppearanceClient,
    IHeroEquipmentClient? equipmentClient = null
) : IRequestHandler<GetDungeonRunHeroesQuery, GetDungeonRunHeroesResult>
{
    public async Task<GetDungeonRunHeroesResult> Handle(
        GetDungeonRunHeroesQuery request,
        CancellationToken cancellationToken
    )
    {
        DungeonRun run = await dungeonRunRepository.GetRequiredAsync(
            request.RunId,
            cancellationToken
        );

        // Read from Player on every load and never stored: an appearance changed in the hero
        // editor shows the next time a run is loaded. The heroes of a party are read together;
        // the party is capped by CreateDungeonRunValidator, so is the number of calls.
        // Sorted by hero id: the participants are rows of their own table, which PostgreSQL
        // returns in no particular order, and a client must get the same list on every load.
        RunHeroResult[] heroes = await Task.WhenAll(
            run.Participants.OrderBy(participant => participant.HeroId)
                .Select(participant => ReadHeroAsync(participant.HeroId, cancellationToken))
        );

        return new GetDungeonRunHeroesResult { RunId = run.Id, Heroes = heroes };
    }

    private async Task<RunHeroResult> ReadHeroAsync(
        Guid heroId,
        CancellationToken cancellationToken
    )
    {
        var look = heroAppearanceClient.GetAppearanceAsync(heroId, cancellationToken);
        var equipment = equipmentClient?.GetEquipmentAsync(heroId, cancellationToken);
        HeroAppearance? appearance = await look;

        return new RunHeroResult(
            heroId,
            appearance ?? HeroAppearance.Default,
            IsDefaultAppearance: appearance is null
        )
        {
            Equipment = equipment is null ? null : await equipment,
        };
    }
}
