using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Iam.Outcomes;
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

    /// <summary>Allocates a logical entry with captured metadata and attaches it to the current attempt node.</summary>
    public IamOperationEntry Allocate(string operation, IServiceProvider services, IMessageContext? context, IMessage? message)
    {
        var entry = new IamOperationEntry(
            operation,
            IamExecutionScope.Current?.Entry.OperationId,
            CaptureActor(services),
            message?.Id.ToString(),
            context?.CorrelationId.IfNoneUnsafe((string?)null),
            context?.CausationId.IfNoneUnsafe((string?)null),
            _options.Value.ApplicationSource,
            _time.GetUtcNow());

        IamOutcomeCollector.CurrentAttempt()?.Attach(entry);
        return entry;
    }

    /// <summary>
    /// Runs <paramref name="body"/> as the execution scope of <paramref name="entry"/>: flushes pending tracked changes under
    /// the parent scope, pushes the scope, flushes again under the ending scope and decides completeness.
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

        var scope = IamExecutionScope.Push(entry, context);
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
            scope.Pop();
        }
    }

    /// <summary>
    /// Owner only, after the whole boundary completed: classifies the final view and writes one failure record per failed
    /// entry. Failure-writer errors never change the caller's result.
    /// </summary>
    public async Task FinishOwnerAsync(IamBoundaryNode boundary, Exception? boundaryError)
    {
        foreach (var entry in IamOutcomeClassifier.FinalView(boundary))
        {
            (IamAuditOutcome Outcome, string Reason)? classification;
            try
            {
                classification = IamOutcomeClassifier.Classify(entry, boundaryError);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "IAM operation {Operation} ({OperationId}) could not be classified.", entry.Operation, entry.OperationId);
                continue;
            }

            if (classification is not { } failure)
            {
                if (boundaryError is not null && IamOutcomeClassifier.IsCancellationOnly(boundaryError))
                    _logger.LogDebug("IAM operation {Operation} ({OperationId}) was cancelled before commit.", entry.Operation, entry.OperationId);
                continue;
            }

            await _failureWriter.RecordAsync(IamOutcomeClassifier.ToFailureEntry(entry, failure.Outcome, failure.Reason, Now));
        }
    }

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
