namespace NEvo.Transactions.Extensibility;

public enum TransactionCompletionState
{
    Active = 0,
    Committed = 1,
    RolledBack = 2,
    CommitOutcomeUncertain = 3
}
