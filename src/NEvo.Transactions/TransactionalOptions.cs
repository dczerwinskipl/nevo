using System.Data;
using NEvo.Transactions.Extensibility;

namespace NEvo.Transactions;

public sealed class TransactionRetryOptions
{
    public int MaxRetryAttempts { get; set; } = 3;
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromMilliseconds(100);
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(2);
    public bool UseJitter { get; set; } = true;
    public bool RetryOnConcurrencyConflict { get; set; }
    public Func<Exception, TransactionCompletionState, bool>? ShouldRetry { get; set; }
}

/// <summary>
/// Defaults shared by direct execution and Messaging: one instance per container, registered by
/// <c>AddTransactionalExecution()</c>. <c>TransactionalMessagingOptions</c> forwards its shared properties here.
/// </summary>
public sealed class TransactionalOptions
{
    public IsolationLevel? DefaultIsolationLevel { get; set; }
    public string? DefaultStoreKey { get; set; }

    /// <summary>
    /// Applies to re-executable units only: message handlers and service-resolved work. Closures are never retried, so
    /// changing this default never makes a closure call fail.
    /// </summary>
    public TransactionRetryMode DefaultRetryMode { get; set; } = TransactionRetryMode.Disabled;

    public TransactionRetryOptions Retry { get; } = new();
}
