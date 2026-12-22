using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit.Extensibility;
using NEvo.Core;
using NEvo.Transactions.Extensibility;

namespace NEvo.Audit.Internal;

internal static class AuditAppender
{
    /// <summary>Adds <paramref name="auditEvent"/> to the transaction of <paramref name="entry"/>'s open execution scope.</summary>
    public static void Append(AuditOperationEntry entry, AuditEvent auditEvent)
    {
        Check.Null(auditEvent);
        if (string.IsNullOrWhiteSpace(auditEvent.Action))
        {
            throw new ArgumentException("An audit event needs an action.", nameof(auditEvent));
        }

        if (auditEvent.Outcome is AuditOutcome.Failed or AuditOutcome.OutcomeUnknown)
        {
            throw new ArgumentException($"{auditEvent.Outcome} is reserved for the failure path; record Succeeded or Denied events.", nameof(auditEvent));
        }

        var services = entry.Services
            ?? throw new AuditOperationRequiredException("An audit record needs an open audited operation.");
        var transaction = services.GetService<ITransactionContext>()?.CurrentTransaction;
        if (transaction is null
            || transaction.State != TransactionCompletionState.Active
            || !string.Equals(AuditStores.Normalize(transaction.StoreKey), entry.StoreKey, StringComparison.Ordinal))
        {
            throw new AuditOperationRequiredException(
                $"An audit record needs an active transaction on store '{AuditRuntime.DisplayKey(entry.StoreKey)}'.");
        }

        var store = services.GetServices<IAuditStore>()
            .FirstOrDefault(s => string.Equals(AuditStores.Normalize(s.StoreKey), entry.StoreKey, StringComparison.Ordinal))
            ?? throw new AuditConfigurationException($"Store '{AuditRuntime.DisplayKey(entry.StoreKey)}' has no audit log.");

        store.Append(entry.Info, auditEvent with { Details = AuditRedaction.Apply(auditEvent.Details) }, entry.Metadata);
        entry.AddOwnRecords(1);
    }
}

internal sealed class AuditLog(IExecutionScopeAccessor accessor) : IAuditLog
{
    private readonly IExecutionScopeAccessor _accessor = Check.Null(accessor);

    public Option<AuditOperationInfo> Current
        => ExecutionScopeEntries<AuditOperationEntry>.Innermost(_accessor) is { } entry
            ? Option<AuditOperationInfo>.Some(entry.Info)
            : Option<AuditOperationInfo>.None;

    public void Record(AuditEvent auditEvent)
    {
        Check.Null(auditEvent);
        if (auditEvent.Outcome is AuditOutcome.Failed or AuditOutcome.OutcomeUnknown)
        {
            throw new ArgumentException($"{auditEvent.Outcome} is reserved for the failure path; record Succeeded or Denied events.", nameof(auditEvent));
        }

        var entry = ExecutionScopeEntries<AuditOperationEntry>.Innermost(_accessor)
            ?? throw new AuditOperationRequiredException("An audit record needs an open audited operation.");
        AuditAppender.Append(entry, auditEvent);
    }
}

/// <summary>Singleton used by store adapters to attribute changes and add automatic events to the innermost open operation of a store.</summary>
internal sealed class AuditChangeSink(IExecutionScopeAccessor accessor) : IAuditChangeSink
{
    private readonly IExecutionScopeAccessor _accessor = Check.Null(accessor);

    public bool Attribute(string storeKey, int changes)
    {
        if (Open(storeKey) is not { } entry)
        {
            return false;
        }

        entry.AddAttributedChanges(changes);
        return true;
    }

    public void MarkRecordWriteFailed(string storeKey) => Open(storeKey)?.MarkRecordWriteFailed();

    public bool Record(string storeKey, AuditEvent auditEvent)
    {
        if (Open(storeKey) is not { } entry)
        {
            return false;
        }

        AuditAppender.Append(entry, auditEvent);
        return true;
    }

    public Option<AuditOperationInfo> Innermost(string storeKey)
        => Open(storeKey) is { } entry ? Option<AuditOperationInfo>.Some(entry.Info) : Option<AuditOperationInfo>.None;

    private AuditOperationEntry? Open(string storeKey)
    {
        var key = AuditStores.Normalize(storeKey);
        return ExecutionScopeEntries<AuditOperationEntry>.Innermost(_accessor, e => string.Equals(e.StoreKey, key, StringComparison.Ordinal));
    }
}
