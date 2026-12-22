using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Core;
using NEvo.Iam.Operations;
using NEvo.Transactions.Extensibility;

namespace NEvo.Iam.Outcomes;

/// <summary>
/// Classifies IAM operations from the foundation's <see cref="ExecutionOutcomeTree"/> exactly once per root, after every
/// commit or rollback under it (<see cref="IExecutionLifecycleObserver.OnOperationCompletedAsync"/>), and writes the failure
/// records. The IAM entries live in the <see cref="IExecutionScope.Items"/> of the scopes they ran in. Observer failures are
/// logged by the engine and never change the operation's result.
/// </summary>
internal sealed class IamOutcomeObserver(IamRuntime runtime, ILoggerFactory? loggerFactory = null) : IExecutionLifecycleObserver
{
    private readonly IamRuntime _runtime = Check.Null(runtime);
    private readonly ILogger _logger = (ILogger?)loggerFactory?.CreateLogger<IamOutcomeObserver>() ?? NullLogger.Instance;

    public async ValueTask OnOperationCompletedAsync(OperationCompleted completed, CancellationToken cancellationToken)
    {
        IReadOnlyList<IamOperationEntry> entries;
        try
        {
            entries = IamOutcomeClassifier.FinalView(completed.Tree);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "The IAM outcome tree of root {Root} could not be read.", completed.Root);
            return;
        }

        if (entries.Count == 0)
            return;

        var boundaryError = completed.Result.MatchUnsafe(_ => (Exception?)null, error => error);
        await _runtime.FinishAsync(entries, boundaryError);
    }
}
