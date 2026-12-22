using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using NEvo.EntityFramework.Transactions;
using NEvo.Transactions.Extensibility;
using NEvo.Iam.Operations;
using NEvo.Iam.Persistence;

namespace NEvo.Iam.Guards;

/// <summary>Entity-type annotations read by the guard.</summary>
internal static class IamModelAnnotations
{
    /// <summary>
    /// Runtime protocol state (OpenIddict tokens and authorizations) that may be saved inside an
    /// <see cref="IamProtocolScope"/> without an IAM operation.
    /// </summary>
    public const string ProtocolState = "NEvo:Iam:ProtocolState";
}

/// <summary>
/// <c>SavingChanges</c> part of the execution-time guard (architecture §7b). Security-managed changes need a coordinator
/// transaction on <see cref="IamPersistence.StoreKey"/> and an open IAM execution scope (or, for protocol state, the
/// protocol scope); they are attributed to the innermost scope. Audit records are append-only. In audit-only mode only
/// added failure-outcome audit records pass. Every violation throws before any SQL.
/// </summary>
internal sealed class IamTransactionGuard : SaveChangesInterceptor
{
    public static readonly IamTransactionGuard Instance = new();

    private static readonly System.Collections.Generic.HashSet<IamAuditOutcome> FailureOutcomes =
        [IamAuditOutcome.Denied, IamAuditOutcome.Failed, IamAuditOutcome.OutcomeUnknown];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Inspect(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Inspect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Apply(eventData.Context);
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => Fail(eventData.Context);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Fail(eventData.Context);
        return Task.CompletedTask;
    }

    public override void SaveChangesCanceled(DbContextEventData eventData) => Clear(eventData.Context);

    public override Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
    {
        Clear(eventData.Context);
        return Task.CompletedTask;
    }

    private static void Inspect(DbContext? context)
    {
        if (context is not IamDbContext iam)
            return;

        iam.PendingSave = null;
        var pending = iam.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();
        if (pending.Count == 0)
            return;

        if (iam.IsReadOnly)
            throw new IamTransactionRequiredException(
                "Read-only IamDbContext instances (IDbContextFactory<IamDbContext>) are never written; run the change inside an IAM operation.");

        if (iam.Mode == IamTransactionMode.AuditOnly)
        {
            foreach (var entry in pending)
            {
                if (entry is not { State: EntityState.Added, Entity: IamAuditRecordEntity { Outcome: var outcome } } || !FailureOutcomes.Contains(outcome))
                    throw new IamTransactionGuaranteeException(
                        $"Audit-only transactions accept only added failure audit records; '{entry.Metadata.DisplayName()}' ({entry.State}) was rejected.");
            }

            iam.PendingSave = new IamPendingSave(null, 0, [], true);
            return;
        }

        if (pending.FirstOrDefault(e => e.Entity is IamAuditRecordEntity && e.State != EntityState.Added) is { } changedAudit)
            throw new IamTransactionGuaranteeException($"Audit records are append-only; a {changedAudit.State} audit record was rejected.");

        RequireCoordinatorTransaction(iam);

        var open = IamScopes.FindFor(iam);
        if (open is null)
        {
            if (IamProtocolScope.IsActive && pending.All(IsProtocolState))
                return;

            throw new IamTransactionRequiredException(
                "Security-managed changes need an open IAM operation; run them through an IAM handler or IIamOperations.RunAsync.");
        }

        var audits = pending.Where(e => e.Entity is IamAuditRecordEntity).Select(e => (IamAuditRecordEntity)e.Entity).ToArray();
        var ownAudits = audits
            .GroupBy(a => a.OperationId)
            .Select(g => (Scope: IamScopes.FindByOperation(iam, g.Key), Count: g.Count()))
            .Where(x => x.Scope is not null)
            .Select(x => (x.Scope!, x.Count))
            .ToArray();

        iam.PendingSave = new IamPendingSave(open, pending.Count - audits.Length, ownAudits, audits.Length > 0);
    }

    internal static void RequireCoordinatorTransaction(IamDbContext iam)
    {
        var transaction = iam.Coordinator?.CurrentTransaction;
        if (transaction is null
            || !string.Equals(transaction.StoreKey, IamPersistence.StoreKey, StringComparison.Ordinal)
            || transaction.State != EfTransactionCompletionState.Active
            || !ReferenceEquals(iam.Database.CurrentTransaction?.GetDbTransaction(), transaction.DbTransaction))
        {
            throw new IamTransactionRequiredException(
                $"Security-managed changes need an active NEvo coordinator transaction on store '{IamPersistence.StoreKey}'.");
        }
    }

    private static bool IsProtocolState(EntityEntry entry)
        => entry.Metadata.FindAnnotation(IamModelAnnotations.ProtocolState)?.Value is true;

    private static void Apply(DbContext? context)
    {
        if (context is not IamDbContext { PendingSave: { } save } iam)
            return;

        iam.PendingSave = null;
        if (save.Entry is { } open && save.Changes > 0)
            open.AddAttributedChanges(save.Changes);
        foreach (var (entry, count) in save.OwnAudits)
            entry.AddOwnAuditRecords(count);
    }

    private static void Fail(DbContext? context)
    {
        if (context is not IamDbContext { PendingSave: { } save } iam)
            return;

        iam.PendingSave = null;
        if (!save.IncludesAudit)
            return;

        if (save.OwnAudits.Count > 0)
        {
            foreach (var (entry, _) in save.OwnAudits)
                entry.MarkAuditWriteFailed();
        }
        else
        {
            save.Entry?.MarkAuditWriteFailed();
        }
    }

    private static void Clear(DbContext? context)
    {
        if (context is IamDbContext iam)
            iam.PendingSave = null;
    }
}

/// <summary>
/// <c>TransactionStarting</c>/<c>TransactionCommitting</c> part of the guard: only the NEvo coordinator begins and commits on
/// <see cref="IamDbContext"/>. A begin while the coordinator owns a transaction, and a begin or commit issued from inside an
/// open IAM execution scope (a store acting on its own), throw <see cref="IamTransactionGuaranteeException"/>.
/// </summary>
internal sealed class IamTransactionOwnershipGuard : DbTransactionInterceptor
{
    public static readonly IamTransactionOwnershipGuard Instance = new();

    public override InterceptionResult<DbTransaction> TransactionStarting(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result)
    {
        CheckBegin(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
        CancellationToken cancellationToken = default)
    {
        CheckBegin(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
    {
        CheckCommit(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        CheckCommit(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private static void CheckBegin(DbContext? context)
    {
        if (context is not IamDbContext iam)
            return;

        if (iam.Coordinator?.CurrentTransaction is not null)
            throw new IamTransactionGuaranteeException(
                "The NEvo transaction coordinator owns the transaction of this IamDbContext; an independent begin is rejected.");

        if (IamScopes.FindFor(iam) is not null)
            throw new IamTransactionGuaranteeException(
                "A transaction cannot be started from inside an IAM operation; only the NEvo coordinator begins IAM transactions.");
    }

    private static void CheckCommit(DbContext? context)
    {
        if (context is not IamDbContext iam)
            return;

        // The coordinator commits only after the operation's execution scope has been popped, and the engine (the only completer
        // of a transaction it owns) only after it detached the transaction from the execution scope tree. A commit while an
        // execution scope still shows this transaction as active was issued by someone else, wherever it comes from.
        var transaction = iam.Coordinator?.CurrentTransaction;
        var engineHasIt = transaction is not null
            && iam.ScopeAccessor?.Current?.ActiveTransaction is { } visible
            && visible.TransactionId == transaction.TransactionId;
        if (engineHasIt || IamScopes.FindFor(iam) is not null)
        {
            iam.Coordinator?.CurrentTransaction?.MarkRollbackOnly(
                new IamTransactionGuaranteeException("An IAM transaction was committed independently of the NEvo coordinator."));
            throw new IamTransactionGuaranteeException(
                "Only the NEvo coordinator commits IAM transactions; an independent commit from inside an IAM operation is rejected.");
        }
    }
}
