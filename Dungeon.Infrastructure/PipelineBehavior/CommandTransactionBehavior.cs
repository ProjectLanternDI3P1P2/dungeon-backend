using Dungeon.Application.Abstractions;
using Dungeon.Infrastructure.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Dungeon.Infrastructure.PipelineBehavior;

public sealed class CommandTransactionBehavior<TRequest, TResponse>(DungeonDbContext dbContext)
    : IPipelineBehavior<TRequest, TResponse>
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

        if (!dbContext.Database.IsRelational())
        {
            TResponse response = await next(cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            return response;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            cancellationToken
        );
        TResponse transactionalResponse = await next(cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        // A row this command did not write may have changed while it waited for a lock, such as
        // the health of a hero who drank. What is read next must come from the database.
        dbContext.ChangeTracker.Clear();
        return transactionalResponse;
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
