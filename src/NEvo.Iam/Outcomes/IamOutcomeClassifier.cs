using System.ComponentModel.DataAnnotations;
using System.Data.Common;
using NEvo.Authorization;
using NEvo.EntityFramework.Transactions;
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
    /// The final view: the last attempt of every boundary is kept whole. A superseded attempt's entries are discarded when
    /// they never ran in a transaction or ran in that attempt's boundary transaction (the joined work the retry
    /// re-executed); entries of any other, independently finalized transaction are preserved.
    /// </summary>
    public static IReadOnlyList<IamOperationEntry> FinalView(IamBoundaryNode boundary)
    {
        var kept = new List<IamOperationEntry>();
        Walk(boundary, [], false, kept);
        return kept;
    }

    private static void Walk(IamBoundaryNode boundary, IReadOnlyList<IEfTransaction> superseding, bool underSuperseded, List<IamOperationEntry> kept)
    {
        var attempts = boundary.Attempts;
        for (var i = 0; i < attempts.Count; i++)
        {
            var attempt = attempts[i];
            var superseded = i < attempts.Count - 1;
            var discardTransactions = superseded && attempt.BoundaryTransaction is { } own
                ? [.. superseding, own]
                : superseding;
            var discarding = underSuperseded || superseded;

            foreach (var entry in attempt.Entries)
            {
                if (discarding && (entry.Transaction is null || discardTransactions.Any(t => ReferenceEquals(t, entry.Transaction))))
                    continue;

                kept.Add(entry);
            }

            foreach (var child in attempt.Children)
                Walk(child, discardTransactions, discarding, kept);
        }
    }

    /// <summary>Applies rules 1–8 in order; null means no failure record.</summary>
    public static (IamAuditOutcome Outcome, string Reason)? Classify(IamOperationEntry entry, Exception? boundaryError)
    {
        // 1. Handler-inbox duplicate: the original delivery was already audited.
        if (entry.Result == IamEntryResult.Duplicate)
            return null;

        // 2. Denial before invocation (stage 200, or the operation's own check before any change), regardless of any transaction.
        if (entry.Error is { } error && (!entry.Invoked || entry.AttributedChanges == 0) && FindDenial(error) is { } denial)
            return (IamAuditOutcome.Denied, denial is IdentityUnavailableException ? IdentityUnavailable : PermissionDenied);

        var state = entry.Transaction?.State;

        // 3. Uncertain commit, including cancellation during COMMIT: never Failed.
        if (entry.Invoked && state == EfTransactionCompletionState.CommitOutcomeUncertain)
            return (IamAuditOutcome.OutcomeUnknown, CommitUncertain);

        // 4. Committed success: its success record committed with it.
        if (entry.Invoked && entry.Result == IamEntryResult.Right && state == EfTransactionCompletionState.Committed)
            return null;

        // 5. Cancellation before COMMIT: not a security failure.
        if (state == EfTransactionCompletionState.RolledBack
            && boundaryError is not null && IsCancellationOnly(boundaryError)
            && (entry.Error is null || IsCancellationOnly(entry.Error)))
            return null;

        // 6. Invoked, rolled back, own failure.
        if (entry.Invoked && state == EfTransactionCompletionState.RolledBack && entry.Result != IamEntryResult.Right)
            return (IamAuditOutcome.Failed, ReasonOf(entry));

        // 7. Invoked, own success, rolled back with an enclosing transaction.
        if (entry.Invoked && entry.Result == IamEntryResult.Right && state == EfTransactionCompletionState.RolledBack)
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
        if (chain.Any(e => e is IamTransactionGuaranteeException or EfTransactionGuaranteeException || e.GetType().Name == "TransactionGuaranteeException"))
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
