using System.Data;
using System.Data.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Core;
using NEvo.Transactions.Extensibility;

namespace NEvo.Transactions.Engine;

/// <summary>One transaction-boundary decision of an execution host.</summary>
/// <param name="Name">Name of the Operation scope.</param>
/// <param name="Policy">Resolved policy: isolation and store final (the active transaction's when joining), retry never Default.</param>
/// <param name="Active">The transaction a joining operation participates in, or null.</param>
/// <param name="UseAttempts">An owned transaction runs through the retry loop (direct execution; Messaging retries at stage 400).</param>
/// <param name="IsolateSuppress">Suppress with an active transaction runs in a fresh DI scope.</param>
/// <param name="Isolated">The Operation scope hides any parent transaction even when it does not isolate itself.</param>
/// <param name="CheckpointOnJoin">Flush the joined transaction before the participant runs (pre-nested-dispatch checkpoint).</param>
/// <param name="KeepsJoinedTransaction">A joined failure for which this returns true does not mark the transaction rollback-only.</param>
/// <param name="Failure">A precondition failure: returned as <c>Left</c> and marks <paramref name="Active"/> rollback-only.</param>
internal sealed record BoundaryRequest(
    string? Name,
    TransactionPolicy Policy,
    TransactionHolder? Active,
    bool UseAttempts = false,
    bool IsolateSuppress = true,
    bool Isolated = false,
    bool CheckpointOnJoin = false,
    Func<Exception, bool>? KeepsJoinedTransaction = null,
    Exception? Failure = null);

/// <summary>
/// The single transaction engine of NEvo: propagation (join, open, isolate, run without), strict AbortOnly, the retry loop,
/// the execution scope tree (the only ambient transaction holder) and lifecycle notifications. Direct execution
/// (<see cref="ITransactionalExecutor"/>) and Messaging (stages 400/500 and handler stage 300) are its execution hosts.
/// </summary>
internal sealed class TransactionEngine
{
    private static readonly AsyncLocal<ExecutionScope?> Ambient = new();

    private readonly IExecutionLifecycleObserver[] _observers;
    private readonly ILogger _logger;

    public TransactionEngine(
        TransactionalOptions options,
        IEnumerable<IExecutionLifecycleObserver>? observers = null,
        ILogger<TransactionEngine>? logger = null)
    {
        Options = Check.Null(options);
        _observers = observers?.ToArray() ?? [];
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    public TransactionalOptions Options { get; }

    /// <summary>The current execution scope of this flow.</summary>
    public static ExecutionScope? Current => Ambient.Value;

    /// <summary>The nearest live transaction of the current flow, whatever DI scope owns it.</summary>
    public static TransactionHolder? FindActive() => Current?.FindVisible();

    /// <summary>The live transaction of the current flow when <paramref name="services"/> is its owner's DI scope.</summary>
    public static TransactionHolder? FindActiveIn(IServiceProvider? services)
        => services is not null && FindActive() is { } holder && IsSameScope(holder, services) ? holder : null;

    public static ITransactionBoundary? GetActiveTransaction(IServiceProvider? services) => FindActiveIn(services)?.Boundary;

    /// <summary>A transaction is visible in the current flow but is owned by another DI scope than <paramref name="services"/>.</summary>
    public static bool HasForeignTransaction(IServiceProvider? services)
        => FindActive() is { } holder && (services is null || !IsSameScope(holder, services));

    public static object? TokenOf(IServiceProvider? services)
    {
        try
        {
            return services?.GetService(typeof(ExecutionServiceScopeToken));
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
    }

    public static bool IsSameScope(TransactionHolder holder, IServiceProvider services)
    {
        var token = TokenOf(services);
        return token is not null || holder.ScopeToken is not null
            ? ReferenceEquals(token, holder.ScopeToken)
            : ReferenceEquals(services, holder.Services);
    }

    /// <summary>Makes <paramref name="scope"/> current until disposed. Used by hosts that only need isolation and by tests.</summary>
    public static IDisposable Enter(ExecutionScope scope)
    {
        var previous = Ambient.Value;
        Ambient.Value = Check.Null(scope);
        return new Restore(previous);
    }

    /// <summary>
    /// Runs <paramref name="body"/> in an isolated Operation scope when a transaction is visible, so a fresh DI scope
    /// (for example a parallel event handler) never sees a parent transaction.
    /// </summary>
    public static Task<Either<Exception, T>> RunIsolatedAsync<T>(Func<string?> name, IServiceProvider? services, Func<Task<Either<Exception, T>>> body)
    {
        var current = Current;
        if (current is null)
        {
            return body();
        }

        return RunInScopeAsync(new ExecutionScope(ExecutionScopeKind.Operation, name(), current, isolated: true, 0, services), body);
    }

    // ------------------------------------------------------------------ direct execution

    /// <summary>Policy resolution and validation shared by the closure and service-resolved overloads.</summary>
    public Task<Either<Exception, T>> ExecuteDirectAsync<T>(
        string? name,
        TransactionPolicy policy,
        bool closure,
        ExecutionHost<T> host,
        CancellationToken cancellationToken)
    {
        var explicitIsolation = policy.IsolationLevel is { } level && level != IsolationLevel.Unspecified ? level : (IsolationLevel?)null;
        var retry = closure
            ? TransactionRetryMode.Disabled
            : policy.RetryMode == TransactionRetryMode.Default ? Options.DefaultRetryMode : policy.RetryMode;
        var resolved = new TransactionPolicy(
            policy.Propagation,
            explicitIsolation ?? Options.DefaultIsolationLevel,
            policy.StoreKey ?? Options.DefaultStoreKey,
            retry == TransactionRetryMode.Default ? TransactionRetryMode.Disabled : retry);

        var active = FindActive();
        Exception? failure = null;
        if (active is not null && policy.Propagation is TransactionPropagation.Required or TransactionPropagation.Supports)
        {
            failure = closure && !IsSameScope(active, host.Services)
                ? new TransactionGuaranteeException(
                    "A closure can join only a transaction owned by its own DI scope; the active transaction belongs to another scope. "
                    + "Use ExecuteAsync<TService, T> so the work is resolved from the owner's scope.")
                : JoinMismatch(name ?? "Transactional execution", explicitIsolation, policy.StoreKey, active.Boundary);
            resolved = resolved with { IsolationLevel = active.Boundary.IsolationLevel, StoreKey = active.Boundary.StoreKey };
        }

        return ExecuteBoundaryAsync(new BoundaryRequest(name, resolved, active, UseAttempts: true, Failure: failure), host, cancellationToken);
    }

    private static TransactionGuaranteeException? JoinMismatch(string subject, IsolationLevel? isolation, string? storeKey, ITransactionBoundary active)
    {
        if (isolation is { } requested && active.IsolationLevel != requested)
        {
            return new TransactionGuaranteeException(
                $"'{subject}' requests isolation level {requested} but joins an active transaction with {active.IsolationLevel?.ToString() ?? "provider default"}.");
        }

        if (storeKey is not null && storeKey != active.StoreKey)
        {
            return new TransactionGuaranteeException(
                $"'{subject}' requests store key '{storeKey}' but joins an active transaction on store '{active.StoreKey ?? "(default)"}'.");
        }

        return null;
    }

    // ------------------------------------------------------------------ boundaries (both paths)

    /// <summary>One boundary decision in its own Operation scope: join, open, isolate or run without a transaction.</summary>
    public Task<Either<Exception, T>> ExecuteBoundaryAsync<T>(BoundaryRequest request, ExecutionHost<T> host, CancellationToken cancellationToken)
    {
        Check.Null(request);
        Check.Null(host);

        var policy = request.Policy;
        var active = request.Active;
        var joins = active is not null && policy.Propagation is TransactionPropagation.Required or TransactionPropagation.Supports;
        var opens = !joins && policy.Propagation is TransactionPropagation.Required or TransactionPropagation.RequiresNew;
        var isolates = active is not null
            && (policy.Propagation == TransactionPropagation.RequiresNew
                || (policy.Propagation == TransactionPropagation.Suppress && request.IsolateSuppress));

        var scope = new ExecutionScope(ExecutionScopeKind.Operation, request.Name, Current, isolates || request.Isolated, 0, host.Services);
        return RunScopeAsync(scope, async () =>
        {
            if (request.Failure is { } failure)
            {
                active?.Boundary.MarkRollbackOnly(failure);
                return failure;
            }

            if (joins)
            {
                if (request.CheckpointOnJoin)
                {
                    var checkpoint = await active!.Boundary.CheckpointAsync(cancellationToken);
                    if (checkpoint.IsLeft)
                    {
                        var error = checkpoint.Match(Right: _ => null!, Left: e => e);
                        active.Boundary.MarkRollbackOnly(error);
                        return error;
                    }
                }

                return await JoinAsync(scope, active!, () => host.RunJoinedAsync(active!, cancellationToken), request.KeepsJoinedTransaction);
            }

            if (opens)
            {
                Task<Either<Exception, T>> Open(ExecutionHost<T> target) => request.UseAttempts
                    ? RunAttemptsAsync(scope, policy, target,
                        (attempt, attemptHost) => OpenAsync(attempt, policy, attemptHost.Services, () => attemptHost.RunAsync(cancellationToken), cancellationToken),
                        cancellationToken)
                    : OpenAsync(scope, policy, target.Services, () => target.RunAsync(cancellationToken), cancellationToken);

                return isolates
                    ? await host.RunInNewScopeAsync(Open, cancellationToken)
                    : await Open(host);
            }

            return isolates
                ? await host.RunInNewScopeAsync(isolated => isolated.RunAsync(cancellationToken), cancellationToken)
                : await host.RunAsync(cancellationToken);
        });
    }

    /// <summary>
    /// A message chain (Messaging stage 400): its Operation scope and, when it owns a transaction, the retry loop. Each
    /// attempt continues the chain through <paramref name="host"/>; the transaction is opened further in (stage 500).
    /// </summary>
    public Task<Either<Exception, T>> ExecuteChainAsync<T>(
        string? name,
        TransactionPolicy policy,
        bool ownsTransaction,
        ExecutionHost<T> host,
        CancellationToken cancellationToken)
    {
        Check.Null(policy);
        Check.Null(host);

        var scope = new ExecutionScope(ExecutionScopeKind.Operation, name, Current, isolated: false, 0, host.Services);
        return RunScopeAsync(scope, () => ownsTransaction
            ? RunAttemptsAsync(scope, policy, host, (_, attemptHost) => attemptHost.RunAsync(cancellationToken), cancellationToken)
            : host.RunAsync(cancellationToken));
    }

    // ------------------------------------------------------------------ mechanics

    /// <summary>
    /// Retry loop of an owned transaction: one attempt in place without retry; with retry every attempt runs in a fresh DI
    /// scope and is replayed only after a confirmed <see cref="TransactionCompletionState.RolledBack"/> with a transient failure.
    /// </summary>
    private async Task<Either<Exception, T>> RunAttemptsAsync<T>(
        ExecutionScope operation,
        TransactionPolicy policy,
        ExecutionHost<T> host,
        Func<ExecutionScope, ExecutionHost<T>, Task<Either<Exception, T>>> attemptBody,
        CancellationToken cancellationToken)
    {
        if (policy.RetryMode != TransactionRetryMode.Enabled)
        {
            var single = new ExecutionScope(ExecutionScopeKind.Attempt, operation.Name, operation, isolated: false, 1, host.Services);
            var result = await RunInScopeAsync(single, () => attemptBody(single, host));
            single.Enqueue(new AttemptCompleted(single, ToUnit(result), single.TransactionState, WillRetry: false));
            return result;
        }

        var retry = Options.Retry;
        try
        {
            for (var retries = 0; ; retries++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ExecutionScope? attempt = null;
                var willRetry = false;
                var number = retries + 1;
                var result = await host.RunInNewScopeAsync(async attemptHost =>
                {
                    attempt = new ExecutionScope(ExecutionScopeKind.Attempt, operation.Name, operation, isolated: true, number, attemptHost.Services);
                    var attemptResult = await RunInScopeAsync(attempt, () => attemptBody(attempt, attemptHost));
                    willRetry = number <= retry.MaxRetryAttempts
                        && attempt.TransactionState == TransactionCompletionState.RolledBack
                        && attemptResult.Match(Right: _ => false, Left: error => IsTransient(error, attemptHost.Services));
                    return attemptResult;
                }, cancellationToken);

                attempt?.Enqueue(new AttemptCompleted(attempt, ToUnit(result), attempt.TransactionState, willRetry));
                if (!willRetry)
                {
                    return result;
                }

                var delay = Math.Min(retry.MaxDelay.TotalMilliseconds, retry.BaseDelay.TotalMilliseconds * Math.Pow(2, retries));
                if (retry.UseJitter)
                {
                    delay *= Random.Shared.NextDouble();
                }

                await Task.Delay(TimeSpan.FromMilliseconds(delay), cancellationToken);
            }
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private bool IsTransient(Exception error, IServiceProvider services)
    {
        var wrapped = false;
        var conflict = false;
        for (var cause = error; cause is not null; cause = cause.InnerException)
        {
            // The execution strategy of EF Core hides database errors in this type, so it is looked through.
            if (cause.GetType() == typeof(InvalidOperationException) && HasDatabaseCause(cause))
            {
                wrapped = true;
                continue;
            }

            // Exactly the general conflict is not refused as an InvalidOperationException; a derived type is.
            if (cause.GetType() == typeof(ConcurrencyConflictException))
            {
                conflict = true;
                continue;
            }

            if (cause is OperationCanceledException or TransactionGuaranteeException or TransactionConfigurationException
                or TransactionCommitOutcomeUncertainException or TransactionAbortedException
                or InvalidOperationException or System.ComponentModel.DataAnnotations.ValidationException)
            {
                return false;
            }
        }

        const TransactionCompletionState state = TransactionCompletionState.RolledBack;
        var provider = services.GetService(typeof(ITransactionProvider)) as ITransactionProvider;

        // Only the provider knows the rules for a wrapped error. ShouldRetry has never been asked about such an error.
        if (wrapped)
        {
            return provider?.IsTransientFailure(error, state) == true;
        }

        return error is TimeoutException or DbException { IsTransient: true }
            || (conflict && Options.Retry.RetryOnConcurrencyConflict)
            || provider?.IsTransientFailure(error, state) == true
            || Options.Retry.ShouldRetry?.Invoke(error, state) == true;
    }

    private static bool HasDatabaseCause(Exception exception)
    {
        for (var cause = exception.InnerException; cause is not null; cause = cause.InnerException)
        {
            if (cause is DbException)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Opens a transaction through the <see cref="ITransactionProvider"/> of <paramref name="services"/>, makes it the visible
    /// transaction of <paramref name="holder"/> while <paramref name="body"/> runs and enforces strict AbortOnly: a <c>Right</c>
    /// result of a transaction already marked rollback-only becomes <see cref="TransactionAbortedException"/>.
    /// </summary>
    private async Task<Either<Exception, T>> OpenAsync<T>(
        ExecutionScope holder,
        TransactionPolicy policy,
        IServiceProvider services,
        Func<Task<Either<Exception, T>>> body,
        CancellationToken cancellationToken)
    {
        if (services.GetService(typeof(ITransactionProvider)) is not ITransactionProvider provider)
        {
            return new TransactionConfigurationException(
                $"Transaction propagation {policy.Propagation} requires a transaction, but no {nameof(ITransactionProvider)} is registered.");
        }

        ITransactionBoundary? opened = null;
        Either<Exception, T> result;
        try
        {
            result = await provider.ExecuteInTransactionAsync(
                new TransactionOptions(policy.IsolationLevel, policy.StoreKey, policy.RetryMode),
                async (boundary, token) =>
                {
                    opened = boundary;
                    holder.AttachOwned(boundary, services);
                    try
                    {
                        return await RunAndValidateAsync(boundary, services, body, token);
                    }
                    finally
                    {
                        holder.Detach();
                    }
                },
                cancellationToken);
        }
        catch (Exception exception)
        {
            result = exception;
        }

        if (opened is not null)
        {
            // Only the provider knows the final outcome, after the action has returned.
            var state = opened.State;
            holder.RecordTransactionState(opened, state);
            holder.Enqueue(new TransactionCompleted(holder, opened.TransactionId, opened.StoreKey, state,
                result.MatchUnsafe(Right: _ => (Exception?)null, Left: e => e)));
        }

        return result;
    }

    /// <summary>
    /// The body of an owned transaction, then the validators when it can still commit. When it cannot, the validators
    /// abandon what they noted.
    /// </summary>
    private async Task<Either<Exception, T>> RunAndValidateAsync<T>(
        ITransactionBoundary boundary,
        IServiceProvider services,
        Func<Task<Either<Exception, T>>> body,
        CancellationToken cancellationToken)
    {
        ITransactionValidator[] validators = [];
        try
        {
            validators = services.GetServices<ITransactionValidator>().ToArray();
            var outcome = await body();
            if (validators.Length == 0 || !outcome.IsRight || boundary.IsRollbackOnly)
            {
                return Complete(boundary, outcome);
            }

            var validation = await ValidateAsync(boundary, validators, cancellationToken);
            return Complete(boundary, validation.Bind(_ => outcome));
        }
        catch (Exception exception)
        {
            boundary.MarkRollbackOnly(exception);
            return exception;
        }
        finally
        {
            if (boundary.IsRollbackOnly)
            {
                Abandon(boundary, validators);
            }
        }
    }

    private static async Task<Either<Exception, Unit>> ValidateAsync(
        ITransactionBoundary boundary, ITransactionValidator[] validators, CancellationToken cancellationToken)
    {
        var result = await boundary.CheckpointAsync(cancellationToken);
        foreach (var validator in validators)
        {
            if (result.IsLeft || boundary.IsRollbackOnly)
            {
                break;
            }

            result = await validator.ValidateAsync(boundary, cancellationToken);
        }

        return result;
    }

    private void Abandon(ITransactionBoundary boundary, ITransactionValidator[] validators)
    {
        foreach (var validator in validators)
        {
            try
            {
                validator.Abandon(boundary);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Transaction validator {Validator} failed during rollback cleanup.", validator.GetType().Name);
            }
        }
    }

    /// <summary>Participates in an already active transaction; a <c>Left</c> result marks it rollback-only.</summary>
    private static async Task<Either<Exception, T>> JoinAsync<T>(
        ExecutionScope scope,
        TransactionHolder active,
        Func<Task<Either<Exception, T>>> body,
        Func<Exception, bool>? keepsTransaction)
    {
        scope.AttachJoined(active);
        try
        {
            Either<Exception, T> result;
            try
            {
                result = await body();
            }
            catch (Exception exception)
            {
                result = exception;
            }

            result.IfLeft(exception =>
            {
                if (keepsTransaction?.Invoke(exception) != true)
                {
                    active.Boundary.MarkRollbackOnly(exception);
                }
            });
            return result;
        }
        finally
        {
            scope.Detach();
        }
    }

    private static Either<Exception, T> Complete<T>(ITransactionBoundary boundary, Either<Exception, T> result)
        => result.Match(
            Right: value => boundary.IsRollbackOnly
                ? Either<Exception, T>.Left(new TransactionAbortedException(
                    boundary.TransactionId,
                    "The transaction was marked rollback-only by a nested failure and cannot be committed.",
                    boundary.RollbackReason))
                : Either<Exception, T>.Right(value),
            Left: exception =>
            {
                boundary.MarkRollbackOnly(exception);
                return Either<Exception, T>.Left(exception);
            });

    // ------------------------------------------------------------------ scopes and lifecycle

    private async Task<Either<Exception, T>> RunScopeAsync<T>(ExecutionScope scope, Func<Task<Either<Exception, T>>> body)
    {
        var result = await RunInScopeAsync(scope, body);
        if (scope.Parent is null)
        {
            await NotifyAsync(scope);
        }

        return result;
    }

    private static async Task<Either<Exception, T>> RunInScopeAsync<T>(ExecutionScope scope, Func<Task<Either<Exception, T>>> body)
    {
        var previous = Ambient.Value;
        Ambient.Value = scope;
        Either<Exception, T> result;
        try
        {
            result = await body();
        }
        catch (Exception exception)
        {
            result = exception;
        }
        finally
        {
            Ambient.Value = previous;
        }

        scope.Complete(ToUnit(result));
        return result;
    }

    /// <summary>Delivers the root's notifications sequentially, after every transaction under it has completed.</summary>
    private async Task NotifyAsync(ExecutionScope root)
    {
        var events = root.DrainEvents();
        if (_observers.Length == 0)
        {
            return;
        }

        foreach (var lifecycleEvent in events)
        {
            foreach (var observer in _observers)
            {
                await NotifyAsync(observer, lifecycleEvent switch
                {
                    TransactionCompleted completed => o => o.OnTransactionCompletedAsync(completed, CancellationToken.None),
                    AttemptCompleted completed => o => o.OnAttemptCompletedAsync(completed, CancellationToken.None),
                    _ => _ => default
                });
            }
        }

        var operation = new OperationCompleted(root, root.Result, BuildTree(root));
        foreach (var observer in _observers)
        {
            await NotifyAsync(observer, o => o.OnOperationCompletedAsync(operation, CancellationToken.None));
        }
    }

    private async Task NotifyAsync(IExecutionLifecycleObserver observer, Func<IExecutionLifecycleObserver, ValueTask> notification)
    {
        try
        {
            await notification(observer);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Execution lifecycle observer {Observer} failed; the result is unchanged.", observer.GetType().Name);
        }
    }

    internal static ExecutionOutcomeTree BuildTree(ExecutionScope root)
    {
        var outcomes = new List<ExecutionScopeOutcome>();
        Visit(root, superseded: false);
        return new ExecutionOutcomeTree(outcomes.AsReadOnly());

        void Visit(ExecutionScope scope, bool superseded)
        {
            var parentAttempts = scope.Parent?.Children.Where(c => c.Kind == ExecutionScopeKind.Attempt).Select(c => c.AttemptNumber).DefaultIfEmpty(0).Max() ?? 0;
            var replaced = scope.Kind == ExecutionScopeKind.Attempt && scope.AttemptNumber < parentAttempts;
            outcomes.Add(new ExecutionScopeOutcome(scope, scope.Result, scope.TransactionId, scope.TransactionState, superseded || replaced, replaced));
            foreach (var child in scope.Children)
            {
                Visit(child, superseded || replaced);
            }
        }
    }

    private static Either<Exception, Unit> ToUnit<T>(Either<Exception, T> result) => result.Map(_ => Unit.Default);

    private sealed class Restore(ExecutionScope? previous) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                Ambient.Value = previous;
            }
        }
    }
}
