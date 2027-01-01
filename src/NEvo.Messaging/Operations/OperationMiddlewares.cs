using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.Operations;

internal static class OperationCodes
{
    public const string Expired = "operation.expired";
    public const string Reused = "operation.reused";
    public const string TryAgain = OperationTryAgainException.Code;
}

internal static class OperationOutcomes
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static Type? GetResultType(Type messageType) =>
        messageType.GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IMessage<>))
            ?.GetGenericArguments()[0];

    public static string? SerializeResult(IMessage message, object? value)
    {
        var resultType = GetResultType(message.GetType());
        if (resultType is null || resultType == typeof(Unit))
        {
            return null;
        }

        return JsonSerializer.Serialize(value, resultType, JsonOptions);
    }

    public static Either<Exception, object> Reconstruct(OperationEntry entry, IMessage message)
    {
        if (entry.Code is not null)
        {
            if (string.Equals(entry.Code, ConcurrencyConflictException.Code, StringComparison.Ordinal))
            {
                return new OutdatedVersionException(entry.Detail);
            }

            return new MessageRefusedException(entry.Code, entry.Detail ?? string.Empty);
        }

        var resultType = GetResultType(message.GetType());
        if (resultType is null || resultType == typeof(Unit))
        {
            return Unit.Default;
        }

        if (entry.Result is null)
        {
            return new InvalidOperationException(
                $"Stored operation '{entry.Key.OperationId}' for '{message.GetType().Name}' has no serialized result.");
        }

        var deserialized = JsonSerializer.Deserialize(entry.Result, resultType, JsonOptions);
        return deserialized!;
    }

    public static bool TryGetFinalRefusal(Exception exception, out string code, out string detail)
    {
        if (ConcurrencyConflictException.Find(exception) is OutdatedVersionException outdated)
        {
            code = ConcurrencyConflictException.Code;
            detail = outdated.Message;
            return true;
        }

        var current = exception;
        while (current is not null)
        {
            switch (current)
            {
                case MessageRefusedException refused:
                    code = refused.Code;
                    detail = refused.Message;
                    return true;
                case TransactionCommitOutcomeUncertainException:
                case UnauthorizedAccessException:
                case AggregateException { InnerExceptions.Count: not 1 }:
                    code = string.Empty;
                    detail = string.Empty;
                    return false;
                case AggregateException { InnerExceptions.Count: 1 } single:
                    current = single.InnerExceptions[0];
                    break;
                case TransactionAbortedException aborted:
                    current = aborted.InnerException;
                    break;
                default:
                    code = string.Empty;
                    detail = string.Empty;
                    return false;
            }
        }

        code = string.Empty;
        detail = string.Empty;
        return false;
    }

    public static bool IsTryAgain(Exception exception)
    {
        if (ConcurrencyConflictException.Find(exception) is { } conflict)
        {
            return conflict is not OutdatedVersionException;
        }

        return IsDatabaseTimeout(exception);
    }

    internal static bool IsDatabaseTimeout(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            switch (current)
            {
                case UnauthorizedAccessException:
                case TransactionCommitOutcomeUncertainException:
                case OperationCanceledException:
                    return false;
                case TimeoutException:
                    return true;
                case AggregateException aggregate:
                    return aggregate.InnerExceptions.Count > 0
                        && aggregate.InnerExceptions.All(IsDatabaseTimeout);
                case DbException dbEx when IsDbTimeout(dbEx):
                    return true;
            }
        }

        return false;
    }

    private static bool IsDbTimeout(DbException dbException)
    {
        if (dbException.SqlState is "HYT00" or "HYT01")
        {
            return true;
        }

        var type = dbException.GetType();
        if (type.GetProperty("Number")?.GetValue(dbException) is int sqlNumber && sqlNumber is -2 or 1222)
        {
            return true;
        }

        if (type.GetProperty("SqliteErrorCode")?.GetValue(dbException) is int sqliteCode && sqliteCode is 5 or 6)
        {
            return true;
        }

        return false;
    }
}

/// <summary>
/// Message stage 350: validates the UUIDv7 operation id before any transaction or audit starts, passes nested messages
/// through unchanged, records final refusals in a separate short transaction after rollback, and maps exhausted races
/// or database timeouts to 503 <c>operation.try-again</c> for repeatable messages only.
/// </summary>
internal sealed class OperationMessageProcessingMiddleware(
    IServiceScopeFactory scopeFactory,
    TimeProvider? timeProvider = null,
    ILogger<OperationMessageProcessingMiddleware>? logger = null) : IMessageProcessingMiddleware
{
    private static readonly TimeSpan RefusalWriteTimeout = TimeSpan.FromSeconds(5);

    private readonly IServiceScopeFactory _scopeFactory = Check.Null(scopeFactory);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    public async Task<Either<Exception, object>> ExecuteAsync(
        IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        if (message is not IRepeatableMessage repeatable)
        {
            return await next();
        }

        var previous = context.GetFeature<OperationExecutionFeature>();

        // Only a message sent by a handler inside another message's transaction passes through as an ordinary message.
        // A repeatable message dispatched inside an external transaction (e.g. ITransactionalExecutor, even from a
        // [Transactional(Suppress)] handler) cannot own its transaction or record refusals separately, so it is refused.
        if (context.GetActiveTransaction() is { } active)
        {
            if (context.GetFeature<MessageOwnedTransactionFeature>().TransactionId != active.TransactionId)
            {
                return new TransactionGuaranteeException(
                    $"Repeatable message '{message.GetType().Name}' cannot run inside an external transaction; it must own its transaction.");
            }

            context.SetFeature(new OperationExecutionFeature());
            try
            {
                return await next();
            }
            finally
            {
                context.SetFeature(previous);
            }
        }

        var validatedId = OperationId.Validate(repeatable.OperationId, _timeProvider.GetUtcNow());
        if (validatedId.IsLeft)
        {
            return validatedId.Map(object (_) => Unit.Default);
        }

        var idTimestamp = validatedId.Match(Right: ts => ts, Left: _ => default);
        var state = new OperationExecutionFeature { Message = message, IdTimestamp = idTimestamp };
        context.SetFeature(state);
        try
        {
            var result = await next();
            if (result.IsRight)
            {
                return result;
            }

            var error = result.Match(Right: _ => null!, Left: ex => ex);
            if (state.ShouldRecordRefusal
                && state.Caller is not null
                && state.Fingerprint is not null
                && OperationOutcomes.TryGetFinalRefusal(error, out var code, out var detail))
            {
                return await RecordRefusalAsync(repeatable, state, code, detail, error, cancellationToken);
            }

            if (!state.Replayed && OperationOutcomes.IsTryAgain(error))
            {
                return new OperationTryAgainException(error);
            }

            return result;
        }
        finally
        {
            context.SetFeature(previous);
        }
    }

    private async Task<Either<Exception, object>> RecordRefusalAsync(
        IRepeatableMessage message,
        OperationExecutionFeature state,
        string code,
        string detail,
        Exception originalError,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(RefusalWriteTimeout);

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var store = scope.ServiceProvider.GetService<IOperationStore>();
            if (store is null)
            {
                return originalError;
            }

            var entry = new OperationEntry(
                new OperationKey(state.Caller!, message.OperationId),
                state.Fingerprint!,
                state.ExpiresAt,
                Code: code,
                Detail: detail);

            var executor = scope.ServiceProvider.GetService<ITransactionalExecutor>();
            var recorded = executor is not null
                ? await executor.ExecuteAsync<IOperationStore, Option<OperationEntry>>(
                    new TransactionPolicy(TransactionPropagation.RequiresNew, StoreKey: state.StoreKey, RetryMode: TransactionRetryMode.Disabled),
                    (txStore, ct) => txStore.ClaimAsync(entry, ct),
                    timeoutCts.Token)
                : await store.ClaimAsync(entry, timeoutCts.Token);

            return recorded.Match(
                Right: existingOption => existingOption.Match(
                    Some: existing => string.Equals(existing.Fingerprint, state.Fingerprint, StringComparison.Ordinal)
                        ? OperationOutcomes.Reconstruct(existing, message)
                        : Either<Exception, object>.Left(originalError),
                    None: () => Either<Exception, object>.Left(originalError)),
                Left: writeError =>
                {
                    _logger.LogWarning(writeError, "Failed to record refusal '{Code}' for repeatable operation {OperationId}.", code, message.OperationId);
                    return Either<Exception, object>.Left(originalError);
                });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record refusal '{Code}' for repeatable operation {OperationId}.", code, message.OperationId);
            return originalError;
        }
    }
}

/// <summary>
/// Handler stage 350: runs inside the transaction and after permission enforcement (200). Identifies the caller,
/// checks retention, claims or replays the operation in <see cref="IOperationStore"/>, and stores the serialized
/// result in the same transaction on success.
/// </summary>
internal sealed class OperationHandlerMiddleware(
    IOptions<OperationOptions> options,
    IOperationCaller? caller = null,
    IOperationStore? store = null,
    TimeProvider? timeProvider = null) : IMessageProcessingHandlerMiddleware
{
    private readonly OperationOptions _options = Check.Null(options).Value;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<Either<Exception, object>> ExecuteAsync(
        IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        if (message is not IRepeatableMessage repeatable)
        {
            return await next();
        }

        var state = context.GetFeature<OperationExecutionFeature>();
        if (!ReferenceEquals(state.Message, message))
        {
            return await next();
        }

        state.Replayed = false;
        state.ShouldRecordRefusal = false;

        if (caller is null)
        {
            return new InvalidOperationException(
                "Repeatable operations require an IOperationCaller (for example AddMessageAuthorization()).");
        }

        var identified = caller.Identify(messageHandler, message, context);
        if (identified.IsLeft)
        {
            return identified.Map(object (_) => Unit.Default);
        }

        if (store is null)
        {
            return new InvalidOperationException(
                "Repeatable operations require an IOperationStore (for example AddEntityFrameworkOperations<TDbContext>()).");
        }

        var now = _timeProvider.GetUtcNow();
        if (now - state.IdTimestamp > _options.Retention)
        {
            return new MessageRefusedException(
                OperationCodes.Expired,
                "The operation has expired and can no longer be carried out.");
        }

        var callerKey = identified.Match(Right: c => c, Left: _ => string.Empty);
        var computedFingerprint = OperationFingerprint.TryCompute(message);
        if (computedFingerprint.IsLeft)
        {
            return computedFingerprint.Map(object (_) => Unit.Default);
        }

        var fingerprint = computedFingerprint.Match(Right: fp => fp, Left: _ => string.Empty);
        var expiresAt = (state.IdTimestamp > now ? state.IdTimestamp : now) + _options.Retention;
        var key = new OperationKey(callerKey, repeatable.OperationId);

        state.Caller = callerKey;
        state.Fingerprint = fingerprint;
        state.ExpiresAt = expiresAt;
        state.StoreKey = context.GetActiveTransaction()?.StoreKey;

        var claim = await store.ClaimAsync(new OperationEntry(key, fingerprint, expiresAt), cancellationToken);
        if (claim.IsLeft)
        {
            return claim.Map(object (_) => Unit.Default);
        }

        var existing = claim.Match(Right: opt => opt, Left: _ => Option<OperationEntry>.None);
        if (existing.IsSome)
        {
            var entry = existing.Match(Some: e => e, None: () => null!);
            if (!string.Equals(entry.Fingerprint, fingerprint, StringComparison.Ordinal))
            {
                return new MessageRefusedException(
                    OperationCodes.Reused,
                    "This operation id was already used for a different request.");
            }

            state.Replayed = true;
            Activity.Current?.SetTag("nevo.operation.replayed", true);
            return OperationOutcomes.Reconstruct(entry, message);
        }

        state.ShouldRecordRefusal = true;
        var outcome = await next();
        if (outcome.IsLeft)
        {
            return outcome;
        }

        state.ShouldRecordRefusal = false;
        var value = outcome.Match(Right: v => v, Left: _ => null!);
        var resultJson = OperationOutcomes.SerializeResult(message, value);
        if (resultJson is not null)
        {
            var saved = await store.SetResultAsync(key, resultJson, cancellationToken);
            if (saved.IsLeft)
            {
                return saved.Map(object (_) => Unit.Default);
            }
        }

        return outcome;
    }
}
