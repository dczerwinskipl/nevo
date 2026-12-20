namespace NEvo.Messaging.Transactions;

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

public enum TransactionCompletionState
{
    Active = 0,
    Committed = 1,
    RolledBack = 2,
    CommitOutcomeUncertain = 3
}
