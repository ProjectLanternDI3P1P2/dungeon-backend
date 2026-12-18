namespace Dungeon.Domain.Exceptions;

/// <summary>
/// Nobody of the party joined the run before its reservation expired: the run is abandoned
/// and its heroes are free. Player starts the session again to get a new run.
/// </summary>
public sealed class DungeonRunReservationExpiredException(Guid runId)
    : DomainException(
        $"The reservation of dungeon run '{runId}' expired before its party joined it: start the game session again."
    );
