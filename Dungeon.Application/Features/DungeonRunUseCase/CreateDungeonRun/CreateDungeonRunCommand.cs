using Dungeon.Application.Abstractions;
using Dungeon.Domain.ValueObjects;

namespace Dungeon.Application.Features.DungeonRunUseCase.CreateDungeonRun;

/// <summary>
/// Starts the run of a game session. Idempotent: a game session has one run, so a retry
/// with the same <paramref name="RunId"/> or another one changes nothing once it exists.
/// </summary>
/// <param name="RunId">Chosen by the caller, so that a retried request is idempotent (ADR-0025).</param>
/// <param name="Seed">Null for a new dungeon; an existing seed to replay a shared adventure.</param>
/// <param name="Participants">
/// The initial party of one to four heroes. Departures keep this starting size for group XP.
/// Null when the run is started without a roster (REST sandbox).
/// </param>
/// <param name="RequestedByPlayerId">The player who asked to start the run; null without a roster.</param>
/// <param name="CreatorPlayerId">The creator of the game session, the only one allowed to start it.</param>
/// <param name="SandboxHeroIds">
/// The heroes that fight in a run without a roster, named by the development launcher: no
/// player is tied to them and they are not locked in the run.
/// </param>
/// <param name="DungeonLevel">The party maximum, independent of seed and floor.</param>
public record CreateDungeonRunCommand(
    Guid RunId,
    Guid GameSessionId,
    string? Seed,
    IReadOnlyList<PartyMember>? Participants = null,
    Guid? RequestedByPlayerId = null,
    Guid? CreatorPlayerId = null,
    IReadOnlyList<Guid>? SandboxHeroIds = null,
    int DungeonLevel = 1,
    string? Origin = null,
    Guid? MatchmakingGroupId = null,
    IReadOnlyList<HeroAtStart>? Roster = null
) : ICommand;

public sealed record HeroAtStart(Guid HeroId, string ClassCode, uint DungeonLevel, uint HeroLevel);
