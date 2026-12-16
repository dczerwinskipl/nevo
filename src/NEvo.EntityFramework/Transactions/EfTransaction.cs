using System.Data;
using System.Data.Common;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NEvo.Core;

namespace NEvo.EntityFramework.Transactions;

internal sealed class EfTransaction(
    string? storeKey,
    IsolationLevel? isolationLevel,
    DbConnection connection,
    DbTransaction dbTransaction) : IEfTransaction
{
    private readonly List<DbContext> _participants = [];
    private Exception? _rollbackReason;

    public Guid TransactionId { get; } = Guid.NewGuid();
    public string? StoreKey { get; } = storeKey;
    public IsolationLevel? IsolationLevel { get; } = isolationLevel;
    public DbConnection Connection { get; } = connection;
    public DbTransaction DbTransaction { get; } = dbTransaction;
    public bool IsRollbackOnly { get; private set; }
    public Exception? RollbackReason => _rollbackReason;
    public EfTransactionCompletionState State { get; internal set; } = EfTransactionCompletionState.Active;

    public void MarkRollbackOnly(Exception? reason = null)
    {
        IsRollbackOnly = true;
        if (reason is not null) Interlocked.CompareExchange(ref _rollbackReason, reason, null);
    }

    public void Enlist(DbContext dbContext)
    {
        Check.Null(dbContext);
        if (State != EfTransactionCompletionState.Active)
            throw new EfTransactionGuaranteeException("Cannot enlist a DbContext in a transaction that is no longer active.");

        lock (_participants)
        {
            if (_participants.Contains(dbContext)) return;

            if (!ReferenceEquals(dbContext.Database.GetDbConnection(), Connection))
                throw new EfTransactionGuaranteeException(
                    $"DbContext '{dbContext.GetType().Name}' uses a different DbConnection than the active transaction; it cannot join the local transaction.");

            var current = dbContext.Database.CurrentTransaction?.GetDbTransaction();
            if (!ReferenceEquals(current, DbTransaction)) dbContext.Database.UseTransaction(DbTransaction);
            _participants.Add(dbContext);
        }
    }

    internal DbContext[] Participants
    {
        get { lock (_participants) { return [.. _participants]; } }
    }

    public async Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default)
    {
        if (State != EfTransactionCompletionState.Active)
            return new EfTransactionGuaranteeException("Cannot checkpoint a transaction that is no longer active.");

        try
        {
            foreach (var dbContext in Participants)
            {
                if (!dbContext.ChangeTracker.HasChanges()) continue;
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            return Unit.Default;
        }
        catch (Exception ex)
        {
            MarkRollbackOnly(ex);
            return ex;
        }
    }
}
