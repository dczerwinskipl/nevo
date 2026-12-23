using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace NEvo.EntityFramework.Transactions;

/// <summary>
/// Commit ownership (transaction model contract): while a coordinator owns the transaction of a context, only the
/// coordinator begins, commits or rolls it back. The coordinator marks its own calls with a per-scope "completing" flag
/// (<see cref="Completing"/>); every other begin, commit or rollback on an enlisted context throws
/// <see cref="EfTransactionGuaranteeException"/> before the database is touched, so the transaction stays usable for the
/// coordinator to roll back.
/// </summary>
internal sealed class EfCommitOwnershipInterceptor : DbTransactionInterceptor
{
    private static readonly ConditionalWeakTable<DbContext, EfTransactionCoordinator> Owners = new();

    public static readonly EfCommitOwnershipInterceptor Instance = new();

    /// <summary>The coordinator that manages <paramref name="context"/> (null when the context was never enlisted).</summary>
    internal static IEfTransactionCoordinator? CoordinatorOf(DbContext context)
        => Owners.TryGetValue(context, out var coordinator) ? coordinator : null;

    internal static void Register(DbContext context, EfTransactionCoordinator coordinator)
    {
        if (!Owners.TryGetValue(context, out var existing) || !ReferenceEquals(existing, coordinator))
        {
            Owners.AddOrUpdate(context, coordinator);
        }
    }

    public override InterceptionResult<DbTransaction> TransactionStarting(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result)
    {
        Check(eventData.Context, "begin");
        return result;
    }

    public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
        CancellationToken cancellationToken = default)
    {
        Check(eventData.Context, "begin");
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
    {
        Check(eventData.Context, "commit");
        return result;
    }

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        Check(eventData.Context, "commit");
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult TransactionRollingBack(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
    {
        Check(eventData.Context, "rollback");
        return result;
    }

    public override ValueTask<InterceptionResult> TransactionRollingBackAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        Check(eventData.Context, "rollback");
        return ValueTask.FromResult(result);
    }

    private static void Check(DbContext? context, string operation)
    {
        if (context is null || !Owners.TryGetValue(context, out var coordinator))
        {
            return;
        }

        if (coordinator.IsCompleting || coordinator.CurrentTransaction is null)
        {
            return;
        }

        throw new EfTransactionGuaranteeException(
            $"The NEvo transaction coordinator owns the transaction of '{context.GetType().Name}'; an independent {operation} is rejected. " +
            "Only the coordinator begins, commits and rolls back its transaction.");
    }
}
