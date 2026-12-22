using System.Data;

namespace NEvo.Messaging.Transactions;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
public sealed class TransactionalAttribute(TransactionPropagation propagation = TransactionPropagation.Required) : Attribute
{
    public TransactionPropagation Propagation { get; } = propagation;

    /// <summary>
    /// Optional isolation level. <see cref="System.Data.IsolationLevel.Unspecified"/> (default)
    /// inherits the configured default or the active outer transaction's isolation level.
    /// </summary>
    public IsolationLevel IsolationLevel { get; set; } = IsolationLevel.Unspecified;

    /// <summary>
    /// <see langword="null"/> when <see cref="IsolationLevel"/> is <see cref="System.Data.IsolationLevel.Unspecified"/>,
    /// otherwise the explicitly requested level.
    /// </summary>
    public IsolationLevel? GetEffectiveIsolationLevel() =>
        IsolationLevel == IsolationLevel.Unspecified ? null : IsolationLevel;

    public string? StoreKey { get; set; }

    public TransactionRetryMode Retry { get; set; } = TransactionRetryMode.Default;

    /// <summary>The same policy as an equal <see cref="TransactionPolicy"/> argument of <c>ITransactionalExecutor</c>.</summary>
    public TransactionPolicy ToPolicy() => new(Propagation, GetEffectiveIsolationLevel(), StoreKey, Retry);
}
