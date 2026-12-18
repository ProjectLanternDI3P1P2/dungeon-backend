using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Models;

namespace Dungeon.Presentation.Hubs;

/// <summary>Joins the group of a run and returns its current snapshot. Calling it again resynchronizes.</summary>
public sealed record JoinDungeonRequest(Guid DungeonId);

/// <param name="CommandId">Chosen by the client: a retry with the same id is not applied twice.</param>
/// <param name="Direction">north, east, south or west: one tile per command (turn-based).</param>
public sealed record MoveHeroRequest(Guid CommandId, Guid DungeonId, string Direction);

/// <summary>The hero of the calling player drinks a potion out of a fight. It costs no turn.</summary>
/// <param name="CommandId">Keep it for every retry on the same potion until the answer is certain.</param>
/// <param name="ItemInstanceId">The potion in the hero's bag, as Rewards lists it.</param>
public sealed record DrinkPotionRequest(Guid CommandId, Guid DungeonId, Guid ItemInstanceId);

/// <summary>Debug only: a mob on a tile of the sandbox dungeon (seed <c>0000000SANDBX</c>).</summary>
/// <param name="Kind">zombie, mage, goblin or bat.</param>
public sealed record SpawnMobRequest(Guid CommandId, Guid DungeonId, string Kind, int X, int Y);

/// <summary>Asks Combat again to open the fight of a pending or failed encounter (same idempotency key).</summary>
public sealed record RetryEncounterRequest(Guid CommandId, Guid DungeonId);

/// <summary>
/// Opens the chest on or next to the party. One opening per chest and run: the loot comes back
/// in the answer to the opener, every member receives the new state.
/// </summary>
/// <param name="ElementId">The chest element (type item) of the current floor.</param>
public sealed record OpenChestRequest(Guid CommandId, Guid DungeonId, Guid ElementId);

/// <summary>
/// The explicit answer of the Hub to every client call: accepted with the current snapshot
/// or refused with the reason.
/// </summary>
/// <param name="Loot">The chest contents, in the answer to an accepted <c>OpenChest</c> only.</param>
/// <param name="Notice">
/// Something the player should know, e.g. after coming back later than the reconnection delay.
/// </param>
public sealed record DungeonCommandResult(
    Guid? CommandId,
    bool Accepted,
    DungeonCommandError? Error,
    GetDungeonRunByIdResult? Snapshot,
    ChestLoot? Loot = null,
    string? Notice = null
)
{
    public static DungeonCommandResult Accept(Guid? commandId, GetDungeonRunByIdResult snapshot) =>
        new(commandId, true, null, snapshot);

    public static DungeonCommandResult Refuse(Guid? commandId, string code, string message) =>
        new(commandId, false, new DungeonCommandError(code, message), null);
}

/// <param name="Code">One of <see cref="DungeonCommandErrorCodes"/>.</param>
public sealed record DungeonCommandError(string Code, string Message);

/// <summary>The refusal reasons, mirroring the HTTP statuses of the REST API.</summary>
public static class DungeonCommandErrorCodes
{
    /// <summary>Malformed request (HTTP 422).</summary>
    public const string Validation = "validation";

    /// <summary>Unknown run (HTTP 404).</summary>
    public const string NotFound = "notFound";

    /// <summary>
    /// The caller is not in the party of the run, or has not joined it on this connection
    /// (HTTP 403). The refusal carries no state of the run.
    /// </summary>
    public const string Forbidden = "forbidden";

    /// <summary>A game rule refused the command, e.g. a wall (HTTP 409).</summary>
    public const string Refused = "refused";

    /// <summary>Another command changed the run at the same time: resynchronize and retry (HTTP 409).</summary>
    public const string Conflict = "conflict";

    /// <summary>The party is in a fight: no move and no potion until Combat reports the outcome (HTTP 409).</summary>
    public const string InCombat = "inCombat";

    /// <summary>
    /// Player or Rewards did not answer (HTTP 503). What was asked may still have been done:
    /// retry with the same command id.
    /// </summary>
    public const string Unavailable = "unavailable";

    /// <summary>Unexpected server error (HTTP 500).</summary>
    public const string Internal = "internal";
}
