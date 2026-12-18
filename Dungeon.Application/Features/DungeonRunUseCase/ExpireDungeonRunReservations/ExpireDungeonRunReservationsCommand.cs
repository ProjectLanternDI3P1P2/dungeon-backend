using Dungeon.Application.Abstractions;

namespace Dungeon.Application.Features.DungeonRunUseCase.ExpireDungeonRunReservations;

/// <summary>
/// Compensation step of the saga that starts a run: abandons, at most
/// <paramref name="BatchSize"/> at a time, the reserved runs nobody of the party joined
/// before the deadline, which frees their heroes. Returns the runs abandoned.
/// </summary>
public sealed record ExpireDungeonRunReservationsCommand(int BatchSize)
    : ICommand<IReadOnlyList<Guid>>;
