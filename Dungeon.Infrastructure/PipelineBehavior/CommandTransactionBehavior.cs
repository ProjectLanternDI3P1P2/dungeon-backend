using Dungeon.Application.Abstractions;
using Dungeon.Infrastructure.Grpc.Clients;
using Dungeon.Infrastructure.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Dungeon.Infrastructure.PipelineBehavior;

public sealed class CommandTransactionBehavior<TRequest, TResponse>(
    DungeonDbContext dbContext,
    RunInventoryNotifier? inventory = null
) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(next);

        if (!IsCommand(request))
        {
            return await next(cancellationToken);
        }

        TResponse response;
        IReadOnlyList<RunInventoryNotifier.Boundary> boundaries;
        await using (
            var transaction = dbContext.Database.IsRelational()
                ? await dbContext.Database.BeginTransactionAsync(cancellationToken)
                : null
        )
        {
            response = await next(cancellationToken);
            boundaries = inventory is null ? [] : RunInventoryNotifier.Capture(dbContext, request);
            await dbContext.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
                // A row this command did not write may have changed while it waited for a lock.
                dbContext.ChangeTracker.Clear();
            }
        }

        if (inventory is not null && boundaries.Count > 0)
            await Task.WhenAll(
                boundaries.Select(change => inventory.SendAsync(change, cancellationToken))
            );
        return response;
    }

    private static bool IsCommand(TRequest request) =>
        request is ICommand
        || request
            .GetType()
            .GetInterfaces()
            .Any(type =>
                type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ICommand<>)
            );
}
