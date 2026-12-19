using MediatR;

namespace Dungeon.Application.Features.DungeonRunUseCase.AuthorizeDungeonRunAccess;

/// <summary>
/// Checks that a player may join a run, before any of its state is read: they must be in its
/// locked party (ADR-GLOB-011). Throws <c>NotRunParticipantException</c> otherwise. Answers the
/// Player id of the caller, which the commands that follow act for; null for a run without a party.
/// </summary>
/// <param name="ExternalUserId">The <c>X-User-Id</c> of the caller; null when the Gateway sent none.</param>
/// <param name="AllowRunsWithoutRoster">
/// Whether a run started without a party (REST sandbox) is open to anyone: development only.
/// </param>
public record AuthorizeDungeonRunAccessQuery(
    Guid RunId,
    string? ExternalUserId,
    bool AllowRunsWithoutRoster
) : IRequest<Guid?>;
