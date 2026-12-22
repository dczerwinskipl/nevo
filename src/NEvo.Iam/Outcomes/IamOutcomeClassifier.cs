using System.ComponentModel.DataAnnotations;
using System.Data.Common;
using NEvo.Authorization;
using NEvo.EntityFramework.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;
using NEvo.Iam.Operations;

namespace NEvo.Iam.Outcomes;

/// <summary>
/// Builds the final view of an owning boundary and classifies each kept entry exactly once (architecture §7b, rules 1–8).
/// </summary>
internal static class IamOutcomeClassifier
{
    public const string PermissionDenied = "permission-denied";
    public const string IdentityUnavailable = "identity-unavailable";
    public const string CommitUncertain = "commit-uncertain";
    public const string AuditWriteFailed = "audit-write-failed";
    public const string AuditMissing = "audit-missing";
    public const string RolledBackWithEnclosing = "rolled-back-with-enclosing";

    /// <summary>
    /// The final view of a root's outcome tree: the entries of the last attempt of every operation are kept whole. The joined
    /// work of a superseded attempt is discarded: entries that never ran in a transaction or ran in the transaction that attempt
    /// opened (re-executed by the retry); entries of any other, independently finalized transaction are preserved.
    /// </summary>
    public static IReadOnlyList<IamOperationEntry> FinalView(ExecutionOutcomeTree tree, DateTimeOffset now)
    {
        RestoreRefusedFinalAttempts(tree, now);

        var attempts = tree.Scopes.Where(o => o.Scope.Kind == ExecutionScopeKind.Attempt && o.Scope.Parent is not null).ToArray();
        var latest = attempts
            .GroupBy(o => o.Scope.Parent!.ScopeId)
            .ToDictionary(g => g.Key, g => g.Max(o => o.Scope.AttemptNumber));
        var replaced = attempts
            .Where(o => o.Scope.AttemptNumber < latest[o.Scope.Parent!.ScopeId])
            .Select(o => o.Scope.ScopeId)
            .ToHashSet();

        var kept = new List<IamOperationEntry>();
        foreach (var outcome in tree.Scopes)
        {
            if (!outcome.Scope.Items.TryGet<IamScopeEntries>(out var entries))
                continue;

            var discardTransactions = new System.Collections.Generic.HashSet<Guid>();
            for (var scope = outcome.Scope; scope is not null; scope = scope.Parent)
            {
                if (replaced.Contains(scope.ScopeId) && scope.BoundaryTransaction is { } boundary)
                    discardTransactions.Add(boundary.TransactionId);
            }

            foreach (var entry in entries.Snapshot())
            {
                if (outcome.IsSuperseded && (entry.Transaction is null || discardTransactions.Contains(entry.Transaction.TransactionId)))
                    continue;

                kept.Add(entry);
            }
        }

        return kept;
    }

    /// <summary>
    /// A <c>RunAsync</c> whose final attempt failed before its callback (the transaction could not be opened) after an earlier
    /// attempt ran: that attempt has no entry, and the earlier one is discarded as superseded. Re-creates the refusal from the
    /// earlier entry's metadata in the final attempt, so it is classified like any other pre-invocation failure.
    /// </summary>
    private static void RestoreRefusedFinalAttempts(ExecutionOutcomeTree tree, DateTimeOffset now)
    {
        var attempts = tree.Scopes.Where(o => o.Scope.Kind == ExecutionScopeKind.Attempt && o.Scope.Parent is not null);
        foreach (var group in attempts.GroupBy(o => o.Scope.Parent!.ScopeId))
        {
            var last = group.OrderBy(o => o.Scope.AttemptNumber).Last();
            if (last.Result.IsRight || last.Scope.Items.TryGet<IamScopeEntries>(out _))
                continue;

            var template = group
                .Where(o => o != last && o.Scope.Items.TryGet<IamScopeEntries>(out _))
                .SelectMany(o => o.Scope.Items.TryGet<IamScopeEntries>(out var e) ? e.Snapshot() : [])
                .FirstOrDefault(e => e.IsRunAsyncCall);
            var error = last.Result.MatchUnsafe(_ => (Exception?)null, e => e);
            if (template is null || error is null)
                continue;

            last.Scope.Items.GetOrAdd(() => new IamScopeEntries()).Add(template.Refused(error, now));
        }
    }

    /// <summary>Applies rules 1–8 in order; null means no failure record.</summary>
    public static (IamAuditOutcome Outcome, string Reason)? Classify(IamOperationEntry entry, Exception? transactionError)
    {
        // 1. Handler-inbox duplicate: the original delivery was already audited.
        if (entry.Result == IamEntryResult.Duplicate)
            return null;

        // 2. Denial before invocation (stage 200, or the operation's own check before any change), regardless of any transaction.
        if (entry.Error is { } error && (!entry.Invoked || entry.AttributedChanges == 0) && FindDenial(error) is { } denial)
            return (IamAuditOutcome.Denied, denial is IdentityUnavailableException ? IdentityUnavailable : PermissionDenied);

        var state = entry.Transaction?.State;

        // 3. Uncertain commit, including cancellation during COMMIT: never Failed.
        if (entry.Invoked && state == TransactionCompletionState.CommitOutcomeUncertain)
            return (IamAuditOutcome.OutcomeUnknown, CommitUncertain);

        // 4. Committed success: its success record committed with it.
        if (entry.Invoked && entry.Result == IamEntryResult.Right && state == TransactionCompletionState.Committed)
            return null;

        // 5. Cancellation before COMMIT: not a security failure.
        if (state == TransactionCompletionState.RolledBack
            && transactionError is not null && IsCancellationOnly(transactionError)
            && (entry.Error is null || IsCancellationOnly(entry.Error)))
            return null;

        // 6. Invoked, rolled back, own failure.
        if (entry.Invoked && state == TransactionCompletionState.RolledBack && entry.Result != IamEntryResult.Right)
            return (IamAuditOutcome.Failed, ReasonOf(entry));

        // 7. Invoked, own success, rolled back with an enclosing transaction.
        if (entry.Invoked && entry.Result == IamEntryResult.Right && state == TransactionCompletionState.RolledBack)
            return (IamAuditOutcome.Failed, RolledBackWithEnclosing);

        // 8. Any other failure: not invoked, invoked without a transaction, or never completed.
        return entry.Result == IamEntryResult.Right ? null : (IamAuditOutcome.Failed, ReasonOf(entry));
    }

    public static IamFailureAuditEntry ToFailureEntry(IamOperationEntry entry, IamAuditOutcome outcome, string reason, DateTimeOffset now)
    {
        var details = entry.Error is null ? null : new Dictionary<string, string> { ["error"] = Innermost(entry.Error).GetType().Name };
        return new IamFailureAuditEntry(
            entry.OperationId,
            entry.ParentOperationId,
            entry.Operation,
            outcome,
            reason,
            entry.Actor,
            entry.Affected,
            entry.MessageId,
            entry.CorrelationId,
            entry.CausationId,
            entry.ApplicationContext,
            entry.StartedAt,
            entry.CompletedAt ?? now,
            details);
    }

    public static bool IsCancellationOnly(Exception exception) => exception switch
    {
        OperationCanceledException => true,
        AggregateException { InnerExceptions.Count: > 0 } aggregate => aggregate.InnerExceptions.All(IsCancellationOnly),
        _ => false
    };

    private static string ReasonOf(IamOperationEntry entry)
    {
        if (entry.AuditWriteFailed)
            return AuditWriteFailed;
        if (entry.Error is null)
            return "incomplete";

        var chain = Flatten(entry.Error).ToArray();
        if (chain.OfType<IamAuditMissingException>().Any())
            return AuditMissing;
        if (chain.OfType<ValidationException>().Any())
            return "validation";
        if (chain.OfType<IamTransactionRequiredException>().Any())
            return "transaction-required";
        if (chain.Any(e => e is IamTransactionGuaranteeException or EfTransactionGuaranteeException or TransactionGuaranteeException || e.GetType().Name == "TransactionGuaranteeException"))
            return "transaction-guarantee";
        if (chain.OfType<OperationCanceledException>().Any())
            return "cancelled";
        if (chain.OfType<TimeoutException>().Any())
            return "timeout";
        if (chain.OfType<DbException>().Any() || chain.Any(e => e.GetType().Name == "DbUpdateException"))
            return "database-error";
        return "error";
    }

    /// <summary>The operation's own denial: the result itself (not a wrapped cause of another failure) is a denial.</summary>
    private static Exception? FindDenial(Exception error)
        => Innermost(error) is UnauthorizedAccessException denial ? denial : null;

    private static Exception Innermost(Exception error)
    {
        var current = error;
        while (true)
        {
            if (current is AggregateException { InnerExceptions.Count: 1 } single)
                current = single.InnerExceptions[0];
            else if (current is not UnauthorizedAccessException && current.InnerException is { } inner && IsWrapper(current))
                current = inner;
            else
                return current;
        }
    }

    private static bool IsWrapper(Exception exception)
        => exception.GetType().Name is "TransactionAbortedException" or "EfTransactionAbortedException" or "IsolatedHandlerException";

    private static IEnumerable<Exception> Flatten(Exception error)
    {
        var stack = new Stack<Exception>();
        stack.Push(error);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                    stack.Push(inner);
            }
            else if (current.InnerException is { } inner)
            {
                stack.Push(inner);
            }
        }
    }
}
