using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Repositories;
using MediatR;

namespace Dungeon.Application.Features.DungeonRunUseCase.AuthorizeDungeonRunAccess;

public sealed class AuthorizeDungeonRunAccessQueryHandler(
    IDungeonRunRepository dungeonRunRepository,
    IPlayerIdentityClient playerIdentity
) : IRequestHandler<AuthorizeDungeonRunAccessQuery, Guid?>
{
    public async Task<Guid?> Handle(
        AuthorizeDungeonRunAccessQuery request,
        CancellationToken cancellationToken
    )
    {
        DungeonRun run = await dungeonRunRepository.GetRequiredAsync(
            request.RunId,
            cancellationToken
        );

        if (!run.HasRoster && request.AllowRunsWithoutRoster)
            return null;

        if (
            run.HasRoster
            && !string.IsNullOrWhiteSpace(request.ExternalUserId)
            && await playerIdentity.ResolvePlayerIdAsync(request.ExternalUserId, cancellationToken)
                is { } playerId
            && run.IsParticipant(playerId)
        )
            return playerId;

        throw new NotRunParticipantException(run.Id);
    }
}
