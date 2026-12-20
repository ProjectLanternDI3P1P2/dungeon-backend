using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Application.Services;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.ValueObjects;
using MediatR;

namespace Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;

public sealed class GetDungeonRunByIdQueryHandler(
    IDungeonRunRepository dungeonRunRepository,
    IDungeonProvider dungeonProvider,
    EncounterRules? encounterRules = null,
    PartyPresenceReader? partyPresence = null
) : IRequestHandler<GetDungeonRunByIdQuery, GetDungeonRunByIdResult>
{
    public async Task<GetDungeonRunByIdResult> Handle(
        GetDungeonRunByIdQuery request,
        CancellationToken cancellationToken
    )
    {
        DungeonRun run = await dungeonRunRepository.GetRequiredAsync(
            request.RunId,
            cancellationToken
        );

        IReadOnlyList<PartyMemberResult>? party = partyPresence is null
            ? null
            : await partyPresence.ReadAsync(run, cancellationToken);

        return GetDungeonRunByIdResult.From(run, dungeonProvider.Get(run), encounterRules, party);
    }
}
