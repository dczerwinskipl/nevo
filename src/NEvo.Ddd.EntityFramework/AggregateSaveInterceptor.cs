using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NEvo.EntityFramework.Transactions;

namespace NEvo.Ddd.EntityFramework;

/// <summary>
/// Notes the aggregates of a context before it saves them: a deleted one leaves the change tracker at that moment.
/// </summary>
internal sealed class AggregateSaveInterceptor : SaveChangesInterceptor
{
    public static readonly AggregateSaveInterceptor Instance = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Note(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Note(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private static void Note(DbContext? context)
    {
        if (context is null
            || EfCommitOwnershipInterceptor.CoordinatorOf(context)?.CurrentTransaction is not EfTransaction transaction
            || !transaction.Participants.Contains(context))
        {
            return;
        }

        TransactionAggregates.Note(transaction, context.ChangeTracker.Entries<IDomainEventSource>().Select(entry => entry.Entity));
    }
}
