using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Core;
using NEvo.Iam.Operations;
using NEvo.Transactions.Extensibility;

namespace NEvo.Iam.Outcomes;

/// <summary>
/// Classifies IAM operations from the foundation's <see cref="ExecutionOutcomeTree"/> exactly once per root, after every
/// commit or rollback under it (<see cref="IExecutionLifecycleObserver.OnOperationCompletedAsync"/>), and writes the failure
/// records. The IAM entries live in the <see cref="IExecutionScope.Items"/> of the scopes they ran in. The completion error of
/// every owned transaction is collected from <see cref="IExecutionLifecycleObserver.OnTransactionCompletedAsync"/> (delivered
/// before the root completes) and correlated by transaction id: rule 5 judges the transaction an entry ran in, never the
/// root's result. Observer failures are logged by the engine and never change the operation's result.
/// </summary>
internal sealed class IamOutcomeObserver(IamRuntime runtime, ILoggerFactory? loggerFactory = null) : IExecutionLifecycleObserver
{
    private readonly IamRuntime _runtime = Check.Null(runtime);
    private readonly ILogger _logger = (ILogger?)loggerFactory?.CreateLogger<IamOutcomeObserver>() ?? NullLogger.Instance;
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, Exception?>> _errors = new();

    public ValueTask OnTransactionCompletedAsync(TransactionCompleted completed, CancellationToken cancellationToken)
    {
        _errors.GetOrAdd(completed.Scope.Root.ScopeId, _ => new()).TryAdd(completed.TransactionId, completed.Error);
        return default;
    }

    public async ValueTask OnOperationCompletedAsync(OperationCompleted completed, CancellationToken cancellationToken)
    {
        _errors.TryRemove(completed.Root.ScopeId, out var errors);

        IReadOnlyList<IamOperationEntry> entries;
        try
        {
            entries = IamOutcomeClassifier.FinalView(completed.Tree, _runtime.Now);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "The IAM outcome tree of root {Root} could not be read.", completed.Root);
            return;
        }

        if (entries.Count == 0)
            return;

        await _runtime.FinishAsync(entries, entry =>
            entry.Transaction is { } transaction && errors is not null && errors.TryGetValue(transaction.TransactionId, out var error) ? error : null);
    }
}
