using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Iam.Outcomes;
using NEvo.Transactions.Extensibility;
using NEvo.Authorization.Extensibility;

namespace NEvo.Iam.Operations;

/// <summary>
/// Shared IAM operation mechanics: entry allocation, execution scopes (flush at push and pop, completeness check) and the
/// owner's final classification and failure audit.
/// </summary>
internal sealed class IamRuntime(
    TimeProvider timeProvider,
    IOptions<IamOptions> options,
    IIamFailureAuditWriter failureWriter,
    IamHandlerRegistry handlers,
    ILoggerFactory? loggerFactory = null)
{
    private readonly TimeProvider _time = Check.Null(timeProvider);
    private readonly IOptions<IamOptions> _options = Check.Null(options);
    private readonly IIamFailureAuditWriter _failureWriter = Check.Null(failureWriter);
    private readonly ILogger _logger = (ILogger?)loggerFactory?.CreateLogger<IamRuntime>() ?? NullLogger.Instance;

    public IamHandlerRegistry Handlers { get; } = Check.Null(handlers);

    public DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>
    /// Allocates a logical entry with captured metadata. The parent is the innermost open entry of the flow; the caller attaches
    /// the entry to its execution scope (<see cref="IamScopes.Attach"/>).
    /// </summary>
    public IamOperationEntry Allocate(string operation, IExecutionScopeAccessor accessor, IServiceProvider services, IMessageContext? context, IMessage? message)
        => new(
            operation,
            IamScopes.Innermost(accessor)?.OperationId,
            CaptureActor(services),
            message?.Id.ToString(),
            context?.CorrelationId.IfNoneUnsafe((string?)null),
            context?.CausationId.IfNoneUnsafe((string?)null),
            _options.Value.ApplicationSource,
            _time.GetUtcNow());

    /// <summary>
    /// Runs <paramref name="body"/> as the execution scope of <paramref name="entry"/>: flushes pending tracked changes under
    /// the parent scope, opens the scope, flushes again under the ending scope and decides completeness.
    /// </summary>
    public async Task<Either<Exception, T>> ExecuteScopeAsync<T>(
        IamOperationEntry entry, IamDbContext context, Func<Task<Either<Exception, T>>> body, CancellationToken cancellationToken)
    {
        try
        {
            if (context.ChangeTracker.HasChanges())
                await context.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            return exception;
        }

        entry.Open(context);
        try
        {
            var result = await body();
            if (result.IsLeft)
                return result;

            if (context.ChangeTracker.HasChanges())
                await context.SaveChangesAsync(cancellationToken);

            if (entry.AttributedChanges > 0 && entry.OwnAuditRecords == 0)
                return new IamAuditMissingException(entry.Operation);

            return result;
        }
        catch (Exception exception)
        {
            return exception;
        }
        finally
        {
            entry.Close();
        }
    }

    /// <summary>
    /// Once per root, after the whole operation completed: classifies each kept entry and writes one failure record per failed
    /// entry. <paramref name="transactionError"/> gives the completion error of the transaction an entry ran in (rule 5). Classification and writer errors never change the caller's result.
    /// </summary>
    public async Task FinishAsync(IEnumerable<IamOperationEntry> entries, Func<IamOperationEntry, Exception?> transactionError)
    {
        foreach (var entry in entries)
        {
            (IamAuditOutcome Outcome, string Reason)? classification;
            Exception? completionError;
            try
            {
                completionError = transactionError(entry);
                classification = IamOutcomeClassifier.Classify(entry, completionError);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "IAM operation {Operation} ({OperationId}) could not be classified.", entry.Operation, entry.OperationId);
                continue;
            }

            if (classification is not { } failure)
            {
                if (completionError is not null && IamOutcomeClassifier.IsCancellationOnly(completionError))
                    _logger.LogDebug("IAM operation {Operation} ({OperationId}) was cancelled before commit.", entry.Operation, entry.OperationId);
                continue;
            }

            await _failureWriter.RecordAsync(IamOutcomeClassifier.ToFailureEntry(entry, failure.Outcome, failure.Reason, Now));
        }
    }

    /// <summary>An entry that never reached an execution scope (the executor refused the work): classified on its own.</summary>
    public Task RecordUnattachedAsync(IamOperationEntry entry, Exception? error) => FinishAsync([entry], _ => error);

    private static SubjectRef? CaptureActor(IServiceProvider services)
    {
        try
        {
            var identity = services.GetService<IAuthorizationExecutionStateProvider>()?.Current.Identity;
            return identity is { } some
                ? some.MatchUnsafe(i => ToSubject(i.Actor), () => (SubjectRef?)null)
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static SubjectRef ToSubject(Principal principal)
    {
        var key = principal.ToKey();
        return new SubjectRef(key[..key.IndexOf(':')], principal.Id);
    }
}

/// <summary>The IAM handlers (stage 150/460 apply only to them) and their operation names.</summary>
internal sealed class IamHandlerRegistry
{
    private readonly Dictionary<Type, string> _handlers = [];

    public IReadOnlyCollection<Type> HandlerTypes
    {
        get { lock (_handlers) { return [.. _handlers.Keys]; } }
    }

    public void Add(Type handlerType, string operation)
    {
        lock (_handlers) { _handlers[handlerType] = operation; }
    }

    public bool Contains(Type handlerType)
    {
        lock (_handlers) { return _handlers.ContainsKey(handlerType); }
    }

    public string? OperationFor(Type handlerType)
    {
        lock (_handlers) { return _handlers.TryGetValue(handlerType, out var operation) ? operation : null; }
    }
}
