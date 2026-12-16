using Dungeon.Application.Abstractions;

namespace Dungeon.Application.Features.DungeonRunUseCase.ConfirmDungeonRunReservation;

/// <summary>
/// A member of the party joined the run: Player committed its game session, so the reserved
/// run is confirmed and announced. Idempotent: every later join is a no-op.
/// </summary>
public sealed record ConfirmDungeonRunReservationCommand(Guid RunId) : ICommand;
