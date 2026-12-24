using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Repositories;
using MediatR;

namespace Dungeon.Application.Features.DungeonRunUseCase.RefillRunFlasks;

public sealed class RefillRunFlasksCommandHandler(
    IDungeonRunRepository dungeonRunRepository,
    IHeroAppearanceClient heroAppearanceClient,
    IRewardClient rewardClient
) : IRequestHandler<RefillRunFlasksCommand>
{
    public async Task Handle(RefillRunFlasksCommand request, CancellationToken cancellationToken)
    {
        DungeonRun? run = await dungeonRunRepository.GetByIdAsync(request.RunId, cancellationToken);
        RunParticipant? hero = run is { Status: DungeonRunStatus.Active }
            ? run.Participants.FirstOrDefault(member => member.PlayerId == request.PlayerId)
            : null;
        if (hero is null)
        {
            return;
        }

        // Rewards picks the flasks by class. Player down: no flasks now, the next entry tries again.
        HeroAppearance? appearance = await heroAppearanceClient.GetAppearanceAsync(
            hero.HeroId,
            cancellationToken
        );
        if (appearance?.ClassCode is not { } classCode)
        {
            return;
        }

        await rewardClient.RefillRunFlasksAsync(
            hero.HeroId,
            run!.Id,
            classCode,
            request.PlayerId,
            cancellationToken
        );
    }
}
