using System.Security.Cryptography;
using System.Text;
using LanguageExt;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using NEvo.Core;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.EntityFramework.Transactions;
using NEvo.Messaging.Operations;
using NEvo.Transactions;

namespace NEvo.Messaging.EntityFramework;

/// <summary>
/// EF Core store for repeatable operations. <see cref="ClaimAsync"/> and <see cref="SetResultAsync"/> require an active
/// transaction shared with <see cref="IOperationDbContext"/>; a missing or unrelated transaction fails rather than silently
/// running without idempotency guarantees.
/// </summary>
internal sealed class EntityFrameworkOperationStore(
    IOperationDbContext dbContext,
    IEfTransactionCoordinator? transactionCoordinator = null) : IOperationStore
{
    private readonly IOperationDbContext _dbContext = Check.Null(dbContext);

    public Task<Either<Exception, Option<OperationEntry>>> ClaimAsync(OperationEntry entry, CancellationToken cancellationToken)
    {
        Check.Null(entry);
        return RequireSharedTransactionAsync(transaction => ClaimInTransactionAsync(entry, transaction, cancellationToken));
    }

    public Task<Either<Exception, Unit>> SetResultAsync(OperationKey key, string result, CancellationToken cancellationToken)
    {
        Check.Null(key);
        Check.Null(result);
        return RequireSharedTransactionAsync<Unit>(async transaction =>
        {
            try
            {
                var callerHash = HashCaller(key.Caller);
                var row = await _dbContext.Operations.FindAsync([callerHash, key.OperationId], cancellationToken);
                if (row is null)
                {
                    var missing = new InvalidOperationException(
                        $"Claimed operation '{key.OperationId}' for caller '{key.Caller}' was not found when storing its result.");
                    transaction.MarkRollbackOnly(missing);
                    return missing;
                }

                row.Result = result;
                await _dbContext.SaveChangesAsync(cancellationToken);
                return Unit.Default;
            }
            catch (Exception ex)
            {
                return EfTransactionParticipation.Fail(transaction, ex);
            }
        });
    }

    public async Task<Either<Exception, int>> RemoveAsync(DateTimeOffset before, int atMost, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(atMost);

        var enlisted = EfTransactionParticipation.EnsureEnlisted(transactionCoordinator, _dbContext);
        if (enlisted.IsLeft)
        {
            return enlisted.Map(_ => 0);
        }

        var transaction = enlisted.MatchUnsafe<IEfTransaction?>(Right: opt => opt.ToNullable(), Left: _ => null);
        try
        {
            var deleted = await _dbContext.Operations
                .Where(row => row.ExpiresAt < before)
                .OrderBy(row => row.ExpiresAt)
                .Take(atMost)
                .ExecuteDeleteAsync(cancellationToken);

            return deleted;
        }
        catch (Exception ex)
        {
            return EfTransactionParticipation.Fail(transaction, ex);
        }
    }

    private async Task<Either<Exception, Option<OperationEntry>>> ClaimInTransactionAsync(
        OperationEntry entry, IEfTransaction transaction, CancellationToken cancellationToken)
    {
        var callerHash = HashCaller(entry.Key.Caller);

        try
        {
            var existing = await FindCommittedAsync(callerHash, entry.Key.OperationId, cancellationToken);
            if (existing is not null)
            {
                return Option<OperationEntry>.Some(ToEntry(existing, entry.Key.Caller));
            }
        }
        catch (Exception ex)
        {
            return EfTransactionParticipation.Fail(transaction, ex);
        }

        var row = new OperationRow
        {
            Caller = callerHash,
            OperationId = entry.Key.OperationId,
            Fingerprint = entry.Fingerprint,
            ExpiresAt = entry.ExpiresAt,
            Code = entry.Code,
            Detail = entry.Detail,
            Result = entry.Result
        };

        EntityEntry<OperationRow>? added = null;
        try
        {
            added = _dbContext.Operations.Add(row);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return Option<OperationEntry>.None;
        }
        catch (DbUpdateException ex) when (added is not null
            && ex.Entries.Any(e => ReferenceEquals(e.Entity, row))
            && !OperationOutcomes.IsDatabaseTimeout(ex))
        {
            added.State = EntityState.Detached;

            try
            {
                var committed = await FindCommittedAsync(callerHash, entry.Key.OperationId, cancellationToken);
                if (committed is not null)
                {
                    return Option<OperationEntry>.Some(ToEntry(committed, entry.Key.Caller));
                }
            }
            catch (Exception readEx)
            {
                return EfTransactionParticipation.Fail(transaction, readEx);
            }

            return EfTransactionParticipation.Fail(transaction, ex);
        }
        catch (Exception ex)
        {
            if (added is not null)
            {
                added.State = EntityState.Detached;
            }

            return EfTransactionParticipation.Fail(transaction, ex);
        }
    }

    private Task<OperationRow?> FindCommittedAsync(string callerHash, Guid operationId, CancellationToken cancellationToken) =>
        _dbContext.Operations
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Caller == callerHash && x.OperationId == operationId, cancellationToken);

    private static string HashCaller(string caller) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(caller)));

    private static OperationEntry ToEntry(OperationRow row, string caller) =>
        new(
            new OperationKey(caller, row.OperationId),
            row.Fingerprint,
            row.ExpiresAt,
            row.Code,
            row.Detail,
            row.Result);

    private Task<Either<Exception, T>> RequireSharedTransactionAsync<T>(Func<IEfTransaction, Task<Either<Exception, T>>> action)
    {
        if (transactionCoordinator?.CurrentTransaction is not { } active)
        {
            return Task.FromResult(Either<Exception, T>.Left(new TransactionGuaranteeException(
                $"Repeatable operation store '{_dbContext.GetType().Name}' requires an active shared transaction.")));
        }

        return EfTransactionParticipation.IsOutside(transactionCoordinator, _dbContext)
            .Match(
                Right: isOutside =>
                {
                    if (isOutside)
                    {
                        var error = new TransactionGuaranteeException(
                            $"Repeatable operation store '{_dbContext.GetType().Name}' does not belong to the active transaction's store ('{active.StoreKey ?? "default"}').");
                        active.MarkRollbackOnly(error);
                        return Task.FromResult(Either<Exception, T>.Left(error));
                    }

                    return EfTransactionParticipation.EnsureEnlisted(transactionCoordinator, _dbContext)
                        .Match(
                            Right: opt => opt.Match(
                                Some: action,
                                None: () => Task.FromResult(Either<Exception, T>.Left(new TransactionGuaranteeException(
                                    $"Repeatable operation store '{_dbContext.GetType().Name}' requires an active shared transaction.")))),
                            Left: ex => Task.FromResult(Either<Exception, T>.Left(ex)));
                },
                Left: ex => Task.FromResult(Either<Exception, T>.Left(ex)));
    }
}
