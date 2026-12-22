using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Core;
using NEvo.Transactions.Extensibility;

namespace NEvo.Audit.Internal;

/// <summary>
/// Classifies audited operations from the foundation's <see cref="ExecutionOutcomeTree"/> exactly once per root, after every
/// commit or rollback under it, and writes the failure records. The completion error of every owned transaction is collected from
/// <see cref="IExecutionLifecycleObserver.OnTransactionCompletedAsync"/> and correlated by transaction id (rule 5). Observer
/// failures are logged by the engine and never change the operation's result.
/// </summary>
internal sealed class AuditOutcomeObserver(AuditRuntime runtime, ILoggerFactory? loggerFactory = null) : IExecutionLifecycleObserver
{
    private readonly AuditRuntime _runtime = Check.Null(runtime);
    private readonly ILogger _logger = (ILogger?)loggerFactory?.CreateLogger<AuditOutcomeObserver>() ?? NullLogger.Instance;
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, Exception?>> _errors = new();

    public ValueTask OnTransactionCompletedAsync(TransactionCompleted completed, CancellationToken cancellationToken)
    {
        _errors.GetOrAdd(completed.Scope.Root.ScopeId, _ => new()).TryAdd(completed.TransactionId, completed.Error);
        return default;
    }

    public async ValueTask OnOperationCompletedAsync(OperationCompleted completed, CancellationToken cancellationToken)
    {
        _errors.TryRemove(completed.Root.ScopeId, out var errors);

        IReadOnlyList<AuditOperationEntry> entries;
        try
        {
            entries = AuditOutcomeClassifier.FinalView(completed.Tree, _runtime.Now);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "The audit outcome tree of root {Root} could not be read.", completed.Root);
            return;
        }

        if (entries.Count == 0)
        {
            return;
        }

        await _runtime.FinishAsync(entries, entry =>
            entry.Transaction is { } transaction && errors is not null && errors.TryGetValue(transaction.TransactionId, out var error) ? error : null);
    }
}
