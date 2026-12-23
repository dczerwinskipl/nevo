using LanguageExt;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;

namespace NEvo.Messaging.EntityFramework.Transactions;

/// <summary>Enlists inbox/outbox DbContexts in the active EF transaction of the scope and records their failures on it.</summary>
internal static class EfTransactionParticipation
{
    /// <summary>
    /// Returns the active transaction (or <see langword="null"/> when none is active) after verifying that
    /// <paramref name="dbContext"/> is enlisted in it. A context that cannot join (different connection, non-EF context)
    /// marks the transaction rollback-only and yields <see cref="TransactionGuaranteeException"/>.
    /// </summary>
    public static Either<Exception, Option<IEfTransaction>> EnsureEnlisted(IEfTransactionCoordinator? coordinator, IDbContext dbContext)
    {
        if (coordinator?.CurrentTransaction is not { } transaction)
        {
            return Option<IEfTransaction>.None;
        }

        try
        {
            if (dbContext is not DbContext efContext)
            {
                throw new TransactionGuaranteeException(
                    $"'{dbContext.GetType().Name}' is not an EF Core DbContext and cannot join the active local transaction.");
            }

            coordinator.EnsureEnlisted(efContext, transaction.StoreKey);
            return Option<IEfTransaction>.Some(transaction);
        }
        catch (Exception ex)
        {
            return Fail(transaction, ex);
        }
    }

    /// <summary>
    /// Whether <paramref name="dbContext"/> takes no part in the active transaction, because that one is on another connection and
    /// belongs to another store. Only NEvo's own coordinator knows the stores; with any other implementation the answer is no.
    /// </summary>
    public static Either<Exception, bool> IsOutside(IEfTransactionCoordinator? coordinator, IDbContext dbContext)
    {
        if (coordinator is not EfTransactionCoordinator { CurrentTransaction: { } transaction } known || dbContext is not DbContext efContext)
        {
            return false;
        }

        try
        {
            return known.IsOutsideActiveTransaction(efContext);
        }
        catch (Exception ex)
        {
            return Fail(transaction, ex);
        }
    }

    public static IEfTransaction? ToNullable(this Option<IEfTransaction> transaction) =>
        transaction.MatchUnsafe<IEfTransaction?>(t => t, () => null);

    /// <summary>Marks <paramref name="transaction"/> (when present) rollback-only and maps the failure to a messaging exception.</summary>
    public static Exception Fail(IEfTransaction? transaction, Exception exception)
    {
        var mapped = EfTransactionExceptionMapper.Map(exception);
        transaction?.MarkRollbackOnly(mapped);
        return mapped;
    }
}
