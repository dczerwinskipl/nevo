namespace NEvo.Transactions;

/// <summary>How an operation relates to an already active local transaction.</summary>
public enum TransactionPropagation
{
    Required = 0,
    Supports = 1,
    RequiresNew = 2,
    Suppress = 3
}

public enum TransactionRetryMode
{
    Default = 0,
    Disabled = 1,
    Enabled = 2
}
