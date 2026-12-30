using System.Collections.Concurrent;
using System.Data;
using System.Reflection;
using NEvo.Core;
using NEvo.Messaging.Events;

namespace NEvo.Messaging.Transactions;

/// <summary>
/// Resolves the effective <see cref="TransactionPolicy"/> for the message boundary and the handler boundary
/// and applies the fail-fast contradiction rules. Never throws for runtime configuration problems; returns <c>Left</c>.
/// </summary>
internal sealed class TransactionPolicyResolver(
    TransactionalMessagingOptions options,
    IEnumerable<IMessageTransactionPolicyContributor> contributors)
{
    private readonly TransactionalMessagingOptions _options = Check.Null(options);
    private readonly IMessageTransactionPolicyContributor[] _contributors = Check.Null(contributors).ToArray();

    /// <summary>
    /// Message-boundary resolution. <paramref name="singleHandlerType"/> is set only for single-handler messages
    /// (Command / Query) so the handler's rule and attribute take part. <paramref name="activeTransaction"/> is the
    /// transaction a joining operation would participate in.
    /// </summary>
    public Either<Exception, TransactionPolicy> ResolveMessagePolicy(
        IMessage message,
        EventExecutionMode? eventExecutionMode,
        Type? singleHandlerType = null,
        MethodInfo? singleHandlerMethod = null,
        ITransactionBoundary? activeTransaction = null)
    {
        Check.Null(message);
        var messageType = message.GetType();
        var isParallelEvent = message is Event && eventExecutionMode == EventExecutionMode.Parallel;

        // 1. category / global defaults
        var (propagation, isolation, storeKey, retry) = ResolveBaseline(message, eventExecutionMode);
        var explicitIsolation = default(IsolationLevel?);
        var explicitStoreKey = default(string?);
        var explicitPropagation = false;

        // 2. message DI rule
        if (_options.TryGetMessageRule(messageType, out var messageRule))
        {
            Apply(messageRule);
        }

        // 3. message attribute
        var messageAttribute = TransactionalMetadata.Get(messageType);
        if (messageAttribute is not null)
        {
            Apply(ToRule(messageAttribute));
        }

        // 4. single handler
        if (singleHandlerType is not null)
        {
            var handlerAttribute = TransactionalMetadata.Get(singleHandlerType, singleHandlerMethod);

            if (messageAttribute is not null && handlerAttribute is not null)
            {
                var conflict = FindConflict(messageAttribute, handlerAttribute);
                if (conflict is not null)
                {
                    return Configuration($"Message '{messageType.Name}' and handler '{singleHandlerType.Name}' declare conflicting [Transactional] attributes ({conflict}).");
                }
            }

            if (RejectEventHandlerRetry(singleHandlerType, handlerAttribute, _options) is { } retryError)
            {
                return Left(retryError);
            }

            if (_options.TryGetHandlerRule(singleHandlerType, out var handlerRule))
            {
                Apply(handlerRule);
            }

            if (handlerAttribute is not null)
            {
                Apply(ToRule(handlerAttribute));
            }
        }

        if (isParallelEvent && explicitPropagation && propagation is TransactionPropagation.Required or TransactionPropagation.Supports)
        {
            return Guarantee($"Parallel event '{messageType.Name}' cannot use {propagation}; only Suppress and RequiresNew are valid.");
        }

        return Finish(propagation, isolation, storeKey, retry == TransactionRetryMode.Default ? _options.DefaultRetryMode : retry, explicitIsolation, explicitStoreKey, activeTransaction, messageType.Name, isParallelEvent);

        void Apply(TransactionRule rule)
        {
            propagation = rule.Propagation;
            explicitPropagation = true;
            if (rule.IsolationLevel is { } level && level != IsolationLevel.Unspecified)
            {
                isolation = explicitIsolation = level;
            }

            if (rule.StoreKey is not null)
            {
                storeKey = explicitStoreKey = rule.StoreKey;
            }

            if (rule.RetryMode != TransactionRetryMode.Default)
            {
                retry = rule.RetryMode;
            }
        }

    }

    /// <summary>Handler-boundary resolution for multi-handler event handlers.</summary>
    public Either<Exception, TransactionPolicy> ResolveHandlerPolicy(
        Type handlerType,
        EventExecutionMode eventExecutionMode,
        MethodInfo? handlerMethod = null,
        ITransactionBoundary? activeTransaction = null)
    {
        Check.Null(handlerType);
        var isParallel = eventExecutionMode == EventExecutionMode.Parallel;

        // 1. execution-mode baseline
        // Sequential baseline is Supports relative to the boundary the event resolved; DefaultSequentialEventPropagation applies only at the message boundary.
        var propagation = isParallel ? _options.DefaultParallelEventHandlerPropagation : TransactionPropagation.Supports;
        var isolation = _options.DefaultIsolationLevel;
        var storeKey = _options.DefaultStoreKey;
        var retry = TransactionRetryMode.Default;
        var explicitIsolation = default(IsolationLevel?);
        var explicitStoreKey = default(string?);

        var attribute = TransactionalMetadata.Get(handlerType, handlerMethod);

        if (RejectEventHandlerRetry(handlerType, attribute, _options, forceEventHandler: true) is { } retryError)
        {
            return Left(retryError);
        }

        // 2. handler DI rule, 3. handler attribute
        if (_options.TryGetHandlerRule(handlerType, out var rule))
        {
            Apply(rule);
        }

        if (attribute is not null)
        {
            Apply(ToRule(attribute));
        }

        if (isParallel && propagation is TransactionPropagation.Required or TransactionPropagation.Supports)
        {
            return Guarantee($"Parallel event handler '{handlerType.Name}' cannot use {propagation}; only Suppress and RequiresNew are valid.");
        }

        // Retry is owned by the message boundary; handler boundaries never retry.
        return Finish(propagation, isolation, storeKey, TransactionRetryMode.Disabled, explicitIsolation, explicitStoreKey, activeTransaction, handlerType.Name, isParallel);

        void Apply(TransactionRule r)
        {
            propagation = r.Propagation;
            if (r.IsolationLevel is { } level && level != IsolationLevel.Unspecified)
            {
                isolation = explicitIsolation = level;
            }

            if (r.StoreKey is not null)
            {
                storeKey = explicitStoreKey = r.StoreKey;
            }

            if (r.RetryMode != TransactionRetryMode.Default)
            {
                retry = r.RetryMode;
            }
        }
    }

    private (TransactionPropagation, IsolationLevel?, string?, TransactionRetryMode) ResolveBaseline(IMessage message, EventExecutionMode? mode)
    {
        TransactionPropagation propagation;
        var isolation = _options.DefaultIsolationLevel;
        var storeKey = _options.DefaultStoreKey;
        var retry = TransactionRetryMode.Default;

        // An in-process message always joins the transaction of its publisher, whatever the host configured (D16). Without
        // one it opens its own, which is never retried: replaying belongs to the publisher.
        if (message is IInProcessMessage)
        {
            return (TransactionPropagation.Required, isolation, storeKey, TransactionRetryMode.Disabled);
        }

        if (message is Event)
        {
            propagation = mode == EventExecutionMode.Parallel ? TransactionPropagation.Suppress : _options.DefaultSequentialEventPropagation;
            return (propagation, isolation, storeKey, retry);
        }

        foreach (var contributor in _contributors)
        {
            if (contributor.TryGetDefaultPolicy(message, mode, out var policy))
            {
                return (policy.Propagation, policy.IsolationLevel ?? isolation, policy.StoreKey ?? storeKey, policy.RetryMode); // Default = unspecified
            }
        }

        return (_options.DefaultMessagePropagation, isolation, storeKey, retry);
    }

    private static Either<Exception, TransactionPolicy> Finish(
        TransactionPropagation propagation,
        IsolationLevel? isolation,
        string? storeKey,
        TransactionRetryMode retry,
        IsolationLevel? explicitIsolation,
        string? explicitStoreKey,
        ITransactionBoundary? active,
        string subject,
        bool isParallel)
    {
        var joins = !isParallel && active is not null && propagation is TransactionPropagation.Required or TransactionPropagation.Supports;
        if (joins)
        {
            if (explicitIsolation is { } requested && active!.IsolationLevel != requested)
            {
                return Guarantee($"'{subject}' requests isolation level {requested} but joins an active transaction with {active.IsolationLevel?.ToString() ?? "provider default"}.");
            }

            if (explicitStoreKey is not null && explicitStoreKey != active!.StoreKey)
            {
                return Guarantee($"'{subject}' requests store key '{explicitStoreKey}' but joins an active transaction on store '{active.StoreKey ?? "(default)"}'.");
            }

            isolation = active!.IsolationLevel;
            storeKey = active.StoreKey;
        }

        return new TransactionPolicy(
            propagation,
            isolation,
            storeKey,
            retry == TransactionRetryMode.Default ? TransactionRetryMode.Disabled : retry); // never Default
    }

    private static TransactionRule ToRule(TransactionalAttribute a)
        => new(a.Propagation, a.GetEffectiveIsolationLevel(), a.StoreKey, a.Retry);

    private static Either<Exception, TransactionPolicy> Left(Exception e)
        => Either<Exception, TransactionPolicy>.Left(e);

    private static Exception? RejectEventHandlerRetry(Type handlerType, TransactionalAttribute? attribute, TransactionalMessagingOptions options, bool forceEventHandler = false)
    {
        var retryEnabled = attribute is { Retry: TransactionRetryMode.Enabled }
            || (options.TryGetHandlerRule(handlerType, out var rule) && rule.RetryMode == TransactionRetryMode.Enabled);
        if (retryEnabled && (forceEventHandler || TransactionalMetadata.IsEventHandler(handlerType)))
        {
            return new TransactionConfigurationException($"Event handler '{handlerType.Name}' declares Retry = Enabled; full-transaction retry is owned by the message boundary.");
        }

        return null;
    }

    // Only two explicit, different values conflict. Unspecified isolation, null store key and Default retry
    // take the other side's explicit value; Propagation always counts as explicit.
    private static string? FindConflict(TransactionalAttribute message, TransactionalAttribute handler)
    {
        var conflicts = new List<string>();
        if (message.Propagation != handler.Propagation) conflicts.Add("Propagation");
        if (message.IsolationLevel != IsolationLevel.Unspecified && handler.IsolationLevel != IsolationLevel.Unspecified
            && message.IsolationLevel != handler.IsolationLevel) conflicts.Add("IsolationLevel");
        if (message.StoreKey is not null && handler.StoreKey is not null && message.StoreKey != handler.StoreKey) conflicts.Add("StoreKey");
        if (message.Retry != TransactionRetryMode.Default && handler.Retry != TransactionRetryMode.Default
            && message.Retry != handler.Retry) conflicts.Add("Retry");
        return conflicts.Count == 0 ? null : string.Join(", ", conflicts);
    }

    private static Either<Exception, TransactionPolicy> Configuration(string message)
        => Either<Exception, TransactionPolicy>.Left(new TransactionConfigurationException(message));

    private static Either<Exception, TransactionPolicy> Guarantee(string message)
        => Either<Exception, TransactionPolicy>.Left(new TransactionGuaranteeException(message));
}

/// <summary>Cached per-type <see cref="TransactionalAttribute"/> metadata.</summary>
internal static class TransactionalMetadata
{
    private static readonly ConcurrentDictionary<Type, TransactionalAttribute?> TypeCache = new();
    private static readonly ConcurrentDictionary<MethodInfo, TransactionalAttribute?> MethodCache = new();
    private static readonly ConcurrentDictionary<Type, bool> EventHandlerCache = new();

    /// <summary>Method-level attribute wins over the class-level attribute.</summary>
    public static TransactionalAttribute? Get(Type type, MethodInfo? method = null)
    {
        if (method is not null)
        {
            var onMethod = MethodCache.GetOrAdd(method, static m => m.GetCustomAttribute<TransactionalAttribute>(false));
            if (onMethod is not null)
            {
                return onMethod;
            }
        }

        return TypeCache.GetOrAdd(type, static t => t.GetCustomAttribute<TransactionalAttribute>(false));
    }

    /// <summary>True when the declared <see cref="TransactionalAttribute"/> demands a transaction (Required or RequiresNew).</summary>
    public static bool RequiresTransaction(Type type, MethodInfo? method = null)
        => Get(type, method) is { Propagation: TransactionPropagation.Required or TransactionPropagation.RequiresNew };

    public static bool IsEventHandler(Type type)
        => EventHandlerCache.GetOrAdd(type, static t => t.GetInterfaces()
            .Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEventHandler<>)));
}
