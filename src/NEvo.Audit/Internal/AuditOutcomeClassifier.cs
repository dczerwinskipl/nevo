using System.ComponentModel.DataAnnotations;
using System.Data.Common;
using NEvo.Audit.Extensibility;
using NEvo.Authorization;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Audit.Internal;

/// <summary>Builds the final view of a root's outcome tree and classifies each kept entry exactly once (rules 1–8).</summary>
internal static class AuditOutcomeClassifier
{
    public const string PermissionDenied = "permission-denied";
    public const string IdentityUnavailable = "identity-unavailable";
    public const string CommitUncertain = "commit-uncertain";
    public const string AuditWriteFailed = "audit-write-failed";
    public const string RolledBackWithEnclosing = "rolled-back-with-enclosing";

    /// <summary>
    /// The final view: the entries of the last attempt of every operation are kept whole. The work of a replaced attempt is
    /// discarded (<see cref="ExecutionOutcomeTree.IsReplacedWork"/>): entries that never ran in a transaction or ran in that
    /// attempt's boundary transaction; entries of independently finalized transactions are preserved.
    /// </summary>
    public static IReadOnlyList<AuditOperationEntry> FinalView(ExecutionOutcomeTree tree, DateTimeOffset now)
    {
        var kept = new List<AuditOperationEntry>();
        foreach (var outcome in tree.Scopes)
        {
            foreach (var entry in ExecutionScopeEntries<AuditOperationEntry>.In(outcome.Scope))
            {
                if (tree.IsReplacedWork(outcome.Scope, entry.Transaction?.TransactionId))
                {
                    continue;
                }

                kept.Add(entry);
            }
        }

        kept.AddRange(RefusedFinalAttempts(tree, now));
        return kept;
    }

    /// <summary>
    /// An executor call whose final attempt failed before its callback (the transaction could not be opened) after an earlier
    /// attempt ran: re-creates the refusal from the earlier entry's metadata in the final attempt.
    /// </summary>
    private static IEnumerable<AuditOperationEntry> RefusedFinalAttempts(ExecutionOutcomeTree tree, DateTimeOffset now)
    {
        var attempts = tree.Scopes.Where(o => o.Scope.Kind == ExecutionScopeKind.Attempt && o.Scope.Parent is not null);
        foreach (var group in attempts.GroupBy(o => o.Scope.Parent!.ScopeId))
        {
            var last = group.OrderBy(o => o.Scope.AttemptNumber).Last();
            if (last.Result.IsRight || ExecutionScopeEntries<AuditOperationEntry>.In(last.Scope).Count > 0)
            {
                continue;
            }

            var template = group
                .Where(o => o != last)
                .SelectMany(o => ExecutionScopeEntries<AuditOperationEntry>.In(o.Scope))
                .FirstOrDefault(e => e.IsExecutorCall);
            var error = last.Result.MatchUnsafe(_ => (Exception?)null, e => e);
            if (template is null || error is null)
            {
                continue;
            }

            yield return template.Refused(error, now);
        }
    }

    /// <summary>Applies rules 1–8 in order; null means no failure record.</summary>
    public static (AuditOutcome Outcome, string Reason)? Classify(AuditOperationEntry entry, Exception? transactionError)
    {
        // 1. Handler-inbox duplicate: the original delivery was already audited.
        if (entry.Result == AuditEntryResult.Duplicate)
        {
            return null;
        }

        // 2. Denial before invocation (stage 200, or the operation's own check before any change), regardless of any transaction.
        if (entry.Error is { } error && (!entry.Invoked || entry.AttributedChanges == 0) && FindDenial(error) is { } denial)
        {
            return (AuditOutcome.Denied, denial is IdentityUnavailableException ? IdentityUnavailable : PermissionDenied);
        }

        var state = entry.Transaction?.State;

        // 3. Uncertain commit, including cancellation during COMMIT: never Failed.
        if (entry.Invoked && state == TransactionCompletionState.CommitOutcomeUncertain)
        {
            return (AuditOutcome.OutcomeUnknown, CommitUncertain);
        }

        // 4. Committed success: its success record committed with it.
        if (entry.Invoked && entry.Result == AuditEntryResult.Right && state == TransactionCompletionState.Committed)
        {
            return null;
        }

        // 5. Cancellation before COMMIT: not a failure to audit.
        if (state == TransactionCompletionState.RolledBack
            && transactionError is not null && IsCancellationOnly(transactionError)
            && (entry.Error is null || IsCancellationOnly(entry.Error)))
        {
            return null;
        }

        // 6. Invoked, rolled back, own failure.
        if (entry.Invoked && state == TransactionCompletionState.RolledBack && entry.Result != AuditEntryResult.Right)
        {
            return (AuditOutcome.Failed, ReasonOf(entry));
        }

        // 7. Invoked, own success, rolled back with an enclosing transaction.
        if (entry.Invoked && entry.Result == AuditEntryResult.Right && state == TransactionCompletionState.RolledBack)
        {
            return (AuditOutcome.Failed, RolledBackWithEnclosing);
        }

        // 8. Any other failure: not invoked, invoked without a transaction, or never completed.
        return entry.Result == AuditEntryResult.Right ? null : (AuditOutcome.Failed, ReasonOf(entry));
    }

    public static AuditFailure ToFailure(AuditOperationEntry entry, AuditOutcome outcome, string reason, DateTimeOffset now)
    {
        var details = entry.Error is null ? null : FailureDetails(entry.Error);
        return new AuditFailure(
            entry.OperationId,
            entry.ParentOperationId,
            entry.Operation,
            outcome,
            reason,
            entry.Target,
            entry.Metadata,
            entry.CompletedAt ?? now,
            details);
    }

    /// <summary>The framework's <c>error</c> key, plus the explicit details of the first <see cref="IAuditFailureDetails"/> in the chain.</summary>
    private static Dictionary<string, string> FailureDetails(Exception error)
    {
        var details = new Dictionary<string, string>(StringComparer.Ordinal) { [ErrorKey] = ErrorName(error) };
        if (Flatten(error).OfType<IAuditFailureDetails>().FirstOrDefault() is not { } supplier)
        {
            return details;
        }

        IReadOnlyDictionary<string, string>? supplied;
        try
        {
            supplied = supplier.AuditFailureDetails;
        }
        catch (Exception)
        {
            // A failing supplier never prevents the failure record: the framework's own details are kept.
            return details;
        }

        foreach (var (key, value) in supplied ?? new Dictionary<string, string>())
        {
            if (!string.IsNullOrWhiteSpace(key) && value is not null && !FrameworkKeys.Contains(key))
            {
                details.TryAdd(key, value);
            }
        }

        return details;
    }

    /// <summary>
    /// The general conflict only carries the store's exception, so that one is named. A derived conflict keeps its own name.
    /// </summary>
    private static string ErrorName(Exception error)
    {
        var innermost = Innermost(error);
        return innermost.GetType() == typeof(ConcurrencyConflictException) && innermost.InnerException is { } cause
            ? Innermost(cause).GetType().Name
            : innermost.GetType().Name;
    }

    private const string ErrorKey = "error";

    /// <summary>Keys owned by the framework; supplied details never replace them.</summary>
    private static readonly System.Collections.Generic.HashSet<string> FrameworkKeys = new(StringComparer.Ordinal) { ErrorKey };

    public static bool IsCancellationOnly(Exception exception) => exception switch
    {
        OperationCanceledException => true,
        AggregateException { InnerExceptions.Count: > 0 } aggregate => aggregate.InnerExceptions.All(IsCancellationOnly),
        _ => false
    };

    private static string ReasonOf(AuditOperationEntry entry)
    {
        if (entry.Error is null)
        {
            return entry.RecordWriteFailed ? AuditWriteFailed : "incomplete";
        }

        var chain = Flatten(entry.Error).ToArray();
        if (chain.OfType<IAuditReasonCode>().FirstOrDefault() is { } coded)
        {
            return coded.AuditReasonCode;
        }

        // Before audit-write-failed: a save that lost a conflict may also have held audit rows. The EF Core exception is matched
        // by name, because direct execution sees it before the provider translates it.
        if (chain.Any(e => e is ConcurrencyConflictException || e.GetType().Name == "DbUpdateConcurrencyException"))
        {
            return ConcurrencyConflictException.Code;
        }

        if (entry.RecordWriteFailed)
        {
            return AuditWriteFailed;
        }

        if (chain.OfType<ValidationException>().Any())
        {
            return "validation";
        }

        if (chain.Any(e => e is TransactionGuaranteeException || e.GetType().Name.EndsWith("TransactionGuaranteeException", StringComparison.Ordinal)))
        {
            return "transaction-guarantee";
        }

        if (chain.OfType<OperationCanceledException>().Any())
        {
            return "cancelled";
        }

        if (chain.OfType<TimeoutException>().Any())
        {
            return "timeout";
        }

        if (chain.OfType<DbException>().Any() || chain.Any(e => e.GetType().Name == "DbUpdateException"))
        {
            return "database-error";
        }

        return "error";
    }

    /// <summary>The operation's own denial: the result itself (not a wrapped cause of another failure) is a denial.</summary>
    private static Exception? FindDenial(Exception error) => Innermost(error) is UnauthorizedAccessException denial ? denial : null;

    private static Exception Innermost(Exception error)
    {
        var current = error;
        while (true)
        {
            if (current is AggregateException { InnerExceptions.Count: 1 } single)
            {
                current = single.InnerExceptions[0];
            }
            else if (current is not UnauthorizedAccessException && current.InnerException is { } inner && IsWrapper(current))
            {
                current = inner;
            }
            else
            {
                return current;
            }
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
                {
                    stack.Push(inner);
                }
            }
            else if (current.InnerException is { } inner)
            {
                stack.Push(inner);
            }
        }
    }
}
