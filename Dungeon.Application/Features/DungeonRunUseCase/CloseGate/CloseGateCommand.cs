using Dungeon.Application.Abstractions;

namespace Dungeon.Application.Features.DungeonRunUseCase.CloseGate;

/// <summary>
/// The gate countdown of a run ran out: the whole party goes down. Answers whether it did; false
/// when nothing was due (a step got there first, or another instance did).
/// </summary>
public sealed record CloseGateCommand(Guid RunId) : ICommand<bool>;
