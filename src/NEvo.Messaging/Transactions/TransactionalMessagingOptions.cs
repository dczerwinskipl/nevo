using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using NEvo.Core;

namespace NEvo.Messaging.Transactions;

/// <summary>
/// Message-specific transaction defaults and rules. <see cref="DefaultIsolationLevel"/>, <see cref="DefaultStoreKey"/>,
/// <see cref="DefaultRetryMode"/> and <see cref="Retry"/> forward to the single <see cref="TransactionalOptions"/> instance
/// shared with direct execution (<c>AddTransactionalExecution()</c>), so both paths read one source.
/// </summary>
public sealed class TransactionalMessagingOptions
{
    private readonly ConcurrentDictionary<Type, TransactionRule> _messageRules = new();
    private readonly ConcurrentDictionary<Type, TransactionRule> _handlerRules = new();
    private readonly ConcurrentDictionary<Type, object> _extensions = new();

    public TransactionalMessagingOptions()
        : this(new TransactionalOptions())
    {
    }

    internal TransactionalMessagingOptions(TransactionalOptions shared)
    {
        Shared = Check.Null(shared);
    }

    /// <summary>The shared defaults this instance forwards to.</summary>
    internal TransactionalOptions Shared { get; }

    public TransactionPropagation DefaultMessagePropagation { get; set; } = TransactionPropagation.Supports;
    public TransactionPropagation DefaultSequentialEventPropagation { get; set; } = TransactionPropagation.Required;
    public TransactionPropagation DefaultParallelEventHandlerPropagation { get; set; } = TransactionPropagation.Suppress;

    public IsolationLevel? DefaultIsolationLevel
    {
        get => Shared.DefaultIsolationLevel;
        set => Shared.DefaultIsolationLevel = value;
    }

    public string? DefaultStoreKey
    {
        get => Shared.DefaultStoreKey;
        set => Shared.DefaultStoreKey = value;
    }

    public TransactionRetryMode DefaultRetryMode
    {
        get => Shared.DefaultRetryMode;
        set => Shared.DefaultRetryMode = value;
    }

    public TransactionRetryOptions Retry => Shared.Retry;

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
