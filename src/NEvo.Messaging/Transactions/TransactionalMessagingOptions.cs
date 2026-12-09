using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics.CodeAnalysis;

namespace NEvo.Messaging.Transactions;

public sealed class TransactionRetryOptions
{
    public int MaxRetryAttempts { get; set; } = 3;
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromMilliseconds(100);
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(2);
    public bool UseJitter { get; set; } = true;
    public bool RetryOnConcurrencyConflict { get; set; }
    public Func<Exception, TransactionCompletionState, bool>? ShouldRetry { get; set; }
}

public sealed class TransactionalMessagingOptions
{
    private readonly ConcurrentDictionary<Type, TransactionRule> _messageRules = new();
    private readonly ConcurrentDictionary<Type, TransactionRule> _handlerRules = new();
    private readonly ConcurrentDictionary<Type, object> _extensions = new();

    public TransactionPropagation DefaultMessagePropagation { get; set; } = TransactionPropagation.Supports;
    public TransactionPropagation DefaultSequentialEventPropagation { get; set; } = TransactionPropagation.Required;
    public TransactionPropagation DefaultParallelEventHandlerPropagation { get; set; } = TransactionPropagation.Suppress;
    public IsolationLevel? DefaultIsolationLevel { get; set; }
    public string? DefaultStoreKey { get; set; }
    public TransactionRetryMode DefaultRetryMode { get; set; } = TransactionRetryMode.Disabled;
    public TransactionRetryOptions Retry { get; } = new();

    public TransactionalMessagingOptions ForMessage<TMessage>(
        TransactionPropagation propagation,
        IsolationLevel? isolationLevel = null,
        string? storeKey = null,
        TransactionRetryMode retryMode = TransactionRetryMode.Default)
        where TMessage : IMessage
    {
        _messageRules[typeof(TMessage)] = new TransactionRule(propagation, isolationLevel, storeKey, retryMode);
        return this;
    }

    public TransactionalMessagingOptions ForHandler<THandler>(
        TransactionPropagation propagation,
        IsolationLevel? isolationLevel = null,
        string? storeKey = null,
        TransactionRetryMode retryMode = TransactionRetryMode.Default)
    {
        _handlerRules[typeof(THandler)] = new TransactionRule(propagation, isolationLevel, storeKey, retryMode);
        return this;
    }

    /// <summary>Gets or creates a typed extension-options instance attached to this object.</summary>
    public TOptions GetOrAddExtension<TOptions>() where TOptions : class, new()
        => (TOptions)_extensions.GetOrAdd(typeof(TOptions), static _ => new TOptions());

    public bool TryGetExtension<TOptions>([NotNullWhen(true)] out TOptions? extension) where TOptions : class
    {
        if (_extensions.TryGetValue(typeof(TOptions), out var value))
        {
            extension = (TOptions)value;
            return true;
        }

        extension = null;
        return false;
    }

    internal bool TryGetMessageRule(Type messageType, out TransactionRule rule) => _messageRules.TryGetValue(messageType, out rule);

    internal bool TryGetHandlerRule(Type handlerType, out TransactionRule rule) => _handlerRules.TryGetValue(handlerType, out rule);
}

internal readonly record struct TransactionRule(
    TransactionPropagation Propagation,
    IsolationLevel? IsolationLevel,
    string? StoreKey,
    TransactionRetryMode RetryMode);
