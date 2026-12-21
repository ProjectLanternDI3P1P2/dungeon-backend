using MediatR;

namespace Dungeon.Application.Features.DungeonRunUseCase.RefillRunFlasks;

/// <summary>
/// The player's hero enters the run: Rewards gives its flasks back, once per run. Nothing for a
/// run that is over, a run without a party, or a player with no hero in it.
/// </summary>
public sealed record RefillRunFlasksCommand(Guid RunId, Guid PlayerId) : IRequest;
