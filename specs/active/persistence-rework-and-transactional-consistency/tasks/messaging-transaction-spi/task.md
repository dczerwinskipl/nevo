# Messaging transaction SPI, policies, and policy resolver

## Goal
Add the EF-independent transaction boundary SPI and policy model in `NEvo.Messaging.Transactions` (D2, D4, D8, architecture §2, api-draft "Minimal local transaction boundary SPI & policies" and "Typed Messaging Exceptions").

## Scope
- Types: `TransactionPropagation` (exactly 4 modes), `TransactionRetryMode`, `TransactionCompletionState`, `[Transactional]` (single `IsolationLevel` property + `GetEffectiveIsolationLevel()`, `StoreKey`, `Retry`), `TransactionOptions`, `ResolvedTransactionPolicy`, `ITransactionBoundary` (no commit/rollback/dispose), `ITransactionProvider`, `ITransactionContext`, `IMessageTransactionPolicyContributor`, `TransactionRetryOptions`, `TransactionalMessagingOptions` (`ForMessage`, `ForHandler`, `GetOrAddExtension`, `TryGetExtension`), exceptions (`TransactionGuaranteeException`, `TransactionConfigurationException`, `TransactionAbortedException`, `TransactionCommitOutcomeUncertainException`, `DuplicateMessageProcessingException`), `MessageContextExtensions.GetTransactionContext()` (non-null, `IsActive == false` when none).
- Internal policy resolver implementing both resolution chains (message boundary; handler boundary) and the fail-fast contradiction table (conflicting message/handler attributes, parallel + Required/Supports, isolation-level and StoreKey mismatch when joining, handler-level `Retry = Enabled` on event handlers), with cached per-type attribute metadata.
- Unit tests for resolution precedence and every contradiction rule.

## Acceptance criteria
- `NEvo.Messaging` keeps zero EF Core references.
- Resolver results match architecture §2 for Command/Query (via contributors), sequential/parallel events, and other messages.

## Verification
- `dotnet build`
- `dotnet test`
