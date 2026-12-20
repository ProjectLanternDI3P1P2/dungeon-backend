namespace Dungeon.Domain.Exceptions;

/// <summary>A knocked-out hero walks as a ghost: it opens nothing and touches nothing.</summary>
public sealed class GhostCannotInteractException(Guid runId, Guid heroId)
    : DomainException(
        $"Hero '{heroId}' of dungeon run '{runId}' is knocked out: a ghost cannot do that."
    );
