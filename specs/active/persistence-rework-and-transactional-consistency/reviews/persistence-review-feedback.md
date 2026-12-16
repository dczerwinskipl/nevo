# Solution models review — owner feedback

## 1. Overall assessment and direction

The solution options analysis is accepted. Model C is the preferred architectural direction. There is no need to repeat the analysis of alternative models.

However, accepting Model C does not mean accepting every proposed implementation detail. Several architectural inconsistencies and transaction semantics must still be resolved during the architecture approval and subsequent architecture/API design steps.

The primary goal of this specification is to make persistence and transactional behavior across NEvo consistent, predictable, and easy to reason about.

We want to preserve transactional guarantees where they provide value and deliberately avoid transactions where they are unnecessary or inappropriate.

The framework should support both simple services with a single DbContext and modular monoliths with multiple independent DbContexts without imposing unnecessary complexity on either.

The consumer-facing developer experience is at least as important as the internal architectural design.

## 2. Why Model C is preferred

Model A is rejected because ambient TransactionScope introduces too much implicit infrastructure behavior, including resource enlistment, distributed transaction promotion, provider limitations, and conflicts with EF Core execution strategies.

Model B is rejected because requiring a single DbContext across transactional operations conflicts with NEvo's modular-monolith architecture.

Modules should remain responsible for their own persistence models, entity configurations, and migrations. We should not force consumers to merge all module persistence models into a single application-wide DbContext just to achieve transactional consistency.

Model C provides a reasonable foundation for supporting these scenarios through explicit local transaction coordination.

However, NEvo must not become an abstraction layer that attempts to replace EF Core. EF Core already provides change tracking, persistence operations, and Unit of Work functionality.

NEvo should coordinate these mechanisms rather than recreate them.

Do not introduce generic repositories, mandatory repository abstractions, a generic ORM-independent query layer, distributed transaction coordination, or speculative persistence abstractions for storage technologies that are not currently implemented.

## 3. Package boundaries and dependency direction

The proposed dependency from NEvo.Messaging.EntityFramework to NEvo.EntityFramework is approved.

However, the current Model C description contains a contradiction:

- The transaction boundary SPI is placed in NEvo.Messaging.
- NEvo.EntityFramework is described as implementing that SPI.
- NEvo.EntityFramework is expected to depend only on NEvo.Core.

These assumptions cannot all hold simultaneously.

The preferred architecture is:

- NEvo.Messaging owns message transaction policies, propagation semantics, execution orchestration, and the minimal transaction boundary contract required by messaging.
- NEvo.EntityFramework owns reusable EF-specific local transaction coordination, connection ownership, DbContext enlistment, and persistence checkpoints.
- NEvo.Messaging.EntityFramework integrates these two mechanisms through an adapter and provides messaging-specific persistence implementations such as inbox and outbox.
- NEvo.Messaging and NEvo.Messaging.Cqrs remain independent of Entity Framework.
- NEvo.EntityFramework remains independent of messaging.

The reasoning is that EF transaction coordination may also be useful outside the messaging pipeline, including future orchestration implementations.

Do not introduce a separate persistence abstractions package unless the design demonstrates an actual need for it.

The lightweight transitive dependency on Microsoft.Extensions.Hosting.Abstractions is acceptable. There is no need to split migration infrastructure into another package as part of this specification.

## 4. Separate architectural concerns

The following concerns must remain independent:

1. Transaction boundary ownership.
2. Transaction propagation.
3. Persistence and SaveChangesAsync ownership.
4. Message execution strategy and parallelism.
5. Retry and resilience policies.

A transaction must not implicitly determine whether an event is executed sequentially or in parallel.

Similarly, parallel execution must not automatically mean that every handler is non-transactional.

A persistence checkpoint must not be confused with a transaction commit.

Retrying a database operation must not automatically imply that an entire business operation can safely be executed again.

These distinctions should be reflected in the architecture and consumer-facing API.

## 5. Transaction propagation semantics

Prefer a small set of well-understood propagation modes.

### Required

Join an existing transaction when one is available. Otherwise, create a new transaction.

This is the preferred default for commands when transactional processing is enabled.

### Supports

Join an existing transaction when one is available. Otherwise, execute without creating a transaction.

This is the preferred default for queries.

JoinIfActive is an acceptable alternative name, but there is no need to expose both names as separate policies.

### RequiresNew

Create an independent transaction regardless of whether an outer transaction exists.

The independent transaction must have its own appropriate resource lifetime, connection, and execution scope.

If the inner transaction commits successfully and the outer transaction subsequently fails, the inner transaction remains committed.

This is intentional behavior and must be documented clearly.

### Suppress

Execute outside the existing transaction.

The execution must not accidentally reuse an enlisted DbContext or connection from the suppressed transaction.

Suppress does not make writes impossible. It means that those writes are not part of the outer transaction and have no atomicity guarantee with it.

Avoid introducing additional propagation modes such as None unless there is a concrete and necessary semantic distinction.

The exact public API and naming remain subject to architecture/API design.

## 6. Default transaction policies

When transactional processing has explicitly been enabled, the preferred defaults are:

- Commands: Required.
- Queries: Supports.
- Sequential events: Required.
- Parallel events: independent handler execution without a shared transaction, with optional independent per-handler transactions.

All defaults should be configurable.

Sequential events should preserve transactional behavior because a synchronously executed event may represent an integral part of a business operation in a modular monolith.

Using Required rather than Supports for standalone sequential events also preserves the existing transactional behavior where appropriate.

A standalone query should generally not create a framework-managed transaction simply because transactional messaging is enabled.

However, a query executed inside an existing transaction should be able to participate in that transaction and observe previously persisted, uncommitted changes.

Messaging without persistence or transactional processing must continue to work normally without requiring a transaction provider or Entity Framework dependencies.

If the consumer explicitly requests a transaction but no compatible provider is configured, fail explicitly rather than silently executing without a transaction.

Define clear precedence between global defaults, message-type policies, message-level metadata, and handler-level overrides.

Do not allow contradictory overrides to silently produce unexpected behavior.

## 7. Modular-monolith transactional consistency

The following synchronous execution chain should be treated as a primary reference scenario:

CreateOrderCommand → OrderCreatedEvent → ReserveInventoryCommand → InventoryReservedEvent → GetAvailableInventoryQuery.

Orders and Inventory may have separate DbContexts, persistence models, and migrations.

When they use the same compatible transactional store and explicitly participate in the same local transaction:

- The outer operation owns the transaction.
- Nested operations participate according to their propagation policies.
- Changes made by earlier operations are available to subsequent database queries after the relevant persistence checkpoint.
- Handler state, inbox records, and outbox messages participating in the transaction commit atomically.
- A failure in a participating nested operation prevents the entire transaction from committing.

There should be only one final commit for the shared transaction.

Nested handlers must not independently commit the parent transaction.

The same handler implementation should ideally work in both a single-DbContext service and a multi-DbContext modular monolith. Infrastructure differences should primarily be expressed through DI registration and transaction configuration.

If the modules use different databases or incompatible stores, NEvo must not pretend that the operation is still atomic.

In that situation, consumers must explicitly choose a different consistency model, such as independent transactions, outbox-based asynchronous messaging, or future orchestration and compensation mechanisms.

Distributed transactions are not in scope.

## 8. Persistence checkpoints and SaveChangesAsync ownership

Automatic persistence checkpoints are accepted as a direction, subject to clearly defined guarantees and lifecycle rules.

The distinction between the following operations must remain explicit:

- SaveChangesAsync persists tracked changes to the database.
- CommitAsync commits the transaction.
- RollbackAsync rolls back the transaction.

Calling SaveChangesAsync inside an active, enlisted database transaction does not commit that transaction.

Consumers must retain the ability to call SaveChangesAsync explicitly when necessary, for example to obtain database-generated identifiers or execute a subsequent SQL query.

The preferred automatic checkpoints are:

### Before a nested synchronous dispatch participating in the same transaction

Flush pending changes from the relevant enlisted DbContexts before executing the downstream operation.

The motivation is to support synchronous modular-monolith chains without requiring every consumer to remember to call SaveChangesAsync before publishing an internal event or dispatching a command or query.

### Before committing the transaction

Flush remaining pending changes from enlisted DbContexts, including domain state, inbox, and outbox changes.

The framework should avoid redundant database round trips when no changes require persistence.

### Outside a managed transaction

Do not introduce arbitrary implicit persistence of consumer-owned DbContexts.

Normal EF Core behavior should remain available. Consumers remain responsible for explicitly persisting their own changes when no managed transaction is active.

Inbox and outbox implementations must still provide meaningful persistence behavior when invoked independently.

### Required design clarifications

The design must specify:

- How DbContexts become transaction participants.
- Which DbContexts are flushed at each checkpoint.
- How lazily resolved DbContexts are discovered and enlisted.
- How DbContext lifetimes relate to the transaction lifetime.
- How repeated checkpoints avoid redundant work.
- How explicit SaveChangesAsync interacts with automatic checkpoints.
- How persistence failures mark the transaction as rollback-only.
- Whether flushing before a dispatch is necessary when the downstream operation explicitly uses RequiresNew or Suppress.

Avoid unnecessary flushing across unrelated contexts or operations.

Consider both correctness and the number of database round trips.

## 9. Read-your-own-writes guarantee limits

The solution options document currently overstates the read-your-own-writes guarantee.

A shared database transaction and persistence checkpoints can make previously flushed changes visible to subsequent database reads participating in that transaction.

They do not automatically synchronize the change trackers of multiple DbContexts.

For example, one DbContext may already be tracking an entity before another DbContext updates that entity within the same transaction.

A subsequent FindAsync call or tracking query may return the previously tracked instance rather than the current database state.

The framework must not claim to solve this automatically.

The expected guarantee is visibility of flushed transactional changes to database reads that actually observe the database state.

It does not include:

- Automatic synchronization of tracked entities across DbContexts.
- Automatic refreshing of stale tracked instances.
- Automatic consistency of detached domain objects.
- Visibility of unflushed changes to arbitrary SQL queries executed directly inside a handler.

Consumers should retain normal EF Core mechanisms for handling these cases, such as explicit flushing, reloading, appropriate no-tracking queries, or appropriate DbContext lifetimes.

Do not introduce a complex framework-level entity synchronization mechanism.

## 10. Nested failures and rollback-only semantics

Strict AbortOnly semantics are approved.

When a nested operation joins an existing transaction and fails, the shared transaction must be marked as rollback-only.

This applies to operations participating through both Required and Supports.

An outer handler catching or otherwise handling the nested failure must not accidentally make a partially failed shared transaction committable again.

For example:

An outer command dispatches an inner command. The inner command returns Left after performing some database operations. The outer command handles the error and returns Right.

If both commands participated in the same transaction, the final transaction must still fail to commit.

The transaction coordinator must enforce this independently of the outer handler's returned result.

The same principle applies to failed persistence checkpoints and inbox/outbox persistence operations within the shared transaction.

Public nested transaction savepoint support is deferred.

Savepoints introduce additional complexity beyond database rollback, including restoring or invalidating EF change-tracking state and potentially inconsistent in-memory domain state.

This is not required for the initial transaction rework.

This decision does not prohibit EF Core from using its own internal savepoint behavior.

An independently executed RequiresNew or Suppress operation must not automatically mark an unrelated outer transaction as rollback-only. Its result may still influence the outer business operation through normal error propagation.

## 11. Sequential and parallel event execution

The current practice of sharing a scoped DbContext across parallel handlers is not acceptable.

This problem exists independently of transaction propagation because DbContext is not thread-safe.

Sequential handlers participating in the same transaction may reuse an appropriate execution scope and enlisted resources.

Do not introduce a new DI scope for every sequential or nested handler without a concrete reason.

Parallel handlers must execute in isolated DI scopes.

The isolation must include the complete handler execution pipeline, not only the handler instance:

- Handler middleware.
- Inbox processing.
- DbContexts.
- Other scoped dependencies.
- Mutable message execution context.

Logical correlation, causation, and required context metadata must still be propagated correctly.

Parallel handlers must not implicitly share a physical database transaction or DbConnection.

If an execution requests both parallel fan-out and participation in the same existing transaction, the conflicting configuration should be rejected explicitly rather than silently changing the execution strategy.

Parallel handlers may execute without a managed transaction or with their own independent transactions.

If one parallel handler succeeds and commits while another fails, the successful handler's independent transaction remains committed.

This is intentional and must be reflected in event failure semantics.

The design must explicitly address how message-level and handler-level inbox records behave when parallel event processing partially succeeds.

Also define whether sequential transactional event execution continues invoking subsequent handlers after a failure or stops once the transaction becomes rollback-only. Prefer predictable behavior and avoid unnecessary operations against an already doomed transaction.

## 12. Transaction guarantees and fail-fast behavior

The proposed single-store transaction guarantee is accepted.

However, the framework cannot guarantee atomicity of arbitrary code executed inside a handler.

A handler can directly access an independently configured database, call an external HTTP API, publish to a broker, or invoke a storage implementation that does not participate in NEvo's transaction coordination.

The framework cannot generally detect or roll back all such operations.

The correct guarantee is:

NEvo guarantees atomicity for compatible resources explicitly enlisted in the same managed local transaction.

It does not guarantee atomicity for arbitrary side effects occurring during handler execution.

Fail-fast behavior must apply to participants known to the transaction coordination mechanism.

An incompatible participant attempting to enlist must be rejected before performing operations under a false assumption of atomicity.

Examples include:

- An incompatible database connection.
- A second independent transactional store.
- An incompatible transaction provider.
- A request to share one transaction across parallel execution scopes.
- A required transaction with no configured transaction provider.

Do not attempt to solve this by introducing a universal interception mechanism for all possible I/O.

Document the guarantee boundaries clearly for consumers.

## 13. EF Core execution strategies, retries, and resilience

The current analysis correctly identifies the conflict between user-managed transactions and EF Core retrying execution strategies.

However, replacing TransactionScope with BeginTransactionAsync does not automatically resolve this conflict.

The document must not claim that Model C eliminates the DisableRetry workaround until the architecture demonstrates how EF execution strategy compatibility is actually achieved.

There are two distinct requirements:

1. Explicit local transaction management must work correctly with supported EF Core configurations.
2. Retrying an entire message handler pipeline must be a deliberate and safe operation.

Automatic replay of arbitrary message handlers is not an acceptable default.

A handler may perform operations that cannot safely be repeated, including:

- External HTTP calls.
- Independent database writes.
- External message publishing.
- Non-transactional event-store operations.
- Other irreversible side effects.

Full transaction retries should therefore be explicitly enabled through a suitable execution policy.

The design must explain:

- How a non-retrying transaction policy works when the configured EF provider uses a retrying execution strategy.
- How the full transaction boundary is executed when retrying is explicitly enabled.
- How transient exceptions represented as Either.Left reach the retry mechanism.
- How business failures are distinguished from transient infrastructure failures.
- How existing Polly-based messaging middleware interacts with transaction retries.
- How nested retry policies avoid retrying operations inside a transaction that is already rollback-only.

Each retry attempt should receive fresh execution state, including appropriate DI scopes, DbContexts, connections, and transactions.

Simply clearing the EF ChangeTracker is insufficient because handlers and other scoped dependencies may retain state between attempts.

Do not assume that a failed CommitAsync necessarily means that the transaction was rolled back.

If the database connection is lost during commit, the actual outcome may be unknown.

Distinguish between:

- Confirmed successful commit.
- Confirmed rollback or failed transaction.
- Unknown commit outcome.

Do not blindly replay a potentially committed operation.

The initial design does not need to implement a universal exactly-once execution or transaction recovery mechanism. It must, however, avoid presenting uncertain outcomes as confirmed failures.

## 14. Inbox guarantees and duplicate execution

The existing inbox uses a check → execute → register pattern.

This means two concurrent deliveries of the same message may both pass the initial inbox check before either registers successful processing.

Unique database constraints can prevent duplicate inbox records.

When the inbox and business writes participate in the same transaction, those constraints can also prevent duplicate committed business changes.

However, they do not necessarily prevent duplicate handler invocation or duplicate non-transactional side effects.

The architecture must clearly distinguish:

- Duplicate message detection.
- Duplicate handler execution.
- Duplicate committed transactional changes.
- Duplicate non-transactional side effects.

Define the expected behavior when concurrent deliveries attempt to register the same message or handler identity.

Also define how inbox behavior changes between:

- A single transactional command.
- Sequential event processing in one shared transaction.
- Parallel event processing with independent handler transactions.
- Non-transactional execution.

In particular, a failed parallel event followed by redelivery should not unnecessarily repeat previously committed handlers when handler-level inbox guarantees are enabled.

Do not claim exactly-once execution unless the implementation can actually provide it.

Advanced distributed locking and outbox scaling mechanisms remain outside the scope of this specification.

Nevertheless, the inbox correctness guarantees must be explicit, and the basic transactional scenarios should be covered by tests.

## 15. Outbox and external message publishing

The outbox should be the preferred mechanism for reliable external message publishing associated with transactional business operations.

When an outbox message is created inside a managed transaction, its persistence should participate in that transaction alongside the corresponding business changes.

If the transaction rolls back, the outbox message must not survive independently.

If the transaction commits, the outbox message becomes available for subsequent external publishing.

External broker publishing itself is not part of the local database transaction.

Do not present a synchronous external publish or HTTP call as transactionally atomic with database changes.

The existing header serialization and ordering issues should be corrected as part of the persistence alignment.

The full message envelope, payload, and relevant context headers must survive persistence and deserialization.

Outbox partitioning, background publishing workers, advanced locking, and scaling remain separate follow-up topics.

## 16. Cancellation, resource ownership, and failure handling

Preserve the current Either-based failure convention for this specification, including cancellation behavior where consistent with existing messaging contracts.

Do not introduce a framework-wide change to exception or cancellation conventions as a side effect of persistence rework.

The design must define:

- Transaction ownership.
- Connection ownership.
- DbContext ownership and disposal.
- Transaction isolation level and configuration.
- Cancellation during transaction creation, execution, persistence, and commit.
- Rollback and cleanup behavior when the original cancellation token has already been cancelled.
- Behavior when rollback or disposal also fails.
- Preservation of the original failure information.
- Behavior of enlisted resources after rollback or an uncertain commit outcome.

A transaction that has failed must not accidentally be reused for subsequent operations.

Cancellation must not be presented as a guarantee that an already submitted commit did not succeed.

## 17. Dependencies and provider alignment

The proposed dependency changes are approved:

- Align Aspire.Microsoft.EntityFrameworkCore.SqlServer with the existing Aspire 9.0.0 stack.
- Add Microsoft.EntityFrameworkCore.Sqlite 9.0.0 strictly for automated relational tests.
- Remove unnecessary SQL Server-specific dependencies from provider-agnostic persistence packages.

This specification is about aligning the existing technology stack, not upgrading the entire framework to another major .NET, Aspire, or EF Core generation.

Provider-specific optimizations should not leak into provider-agnostic framework packages unless they are explicitly justified.

Do not weaken the production persistence model merely to make it work with SQLite tests.

SQLite is useful for verifying relational transactions, persistence checkpoints, and rollback behavior without containers.

However, successful SQLite tests must not be presented as proof of all SQL Server-specific concurrency, isolation, locking, retry, or schema-generation behavior.

Keep the migration worker minimal. Expanding migration configuration and deployment strategy is not necessary for this specification.

## 18. Forward compatibility without speculative abstractions

Future implementations of NEvo.Ddd.EventSourcing and NEvo.Orchestrating.EntityFramework should be able to benefit from the transaction architecture where appropriate.

For example, a future SQL-based event store or orchestration state repository may participate in the same compatible local transaction.

A future non-SQL event store may require its own independent transaction model.

This does not justify introducing distributed transaction coordination, speculative storage capabilities, or a generic persistence framework now.

Forward compatibility should primarily come from clean package boundaries, limited contracts, and the absence of unnecessary assumptions.

Do not implement persistence for experimental modules as part of this specification.

## 19. Expected consumer-facing API design

Before implementation begins, provide concrete, realistic consumer-facing API examples.

The examples should demonstrate:

1. Messaging without any persistence dependencies.
2. A simple service with one DbContext and transactional commands.
3. Standalone queries without managed transactions.
4. Queries participating in an existing transaction.
5. A modular monolith with multiple independently configured DbContexts sharing one local transaction.
6. A synchronous command → event → command → query chain.
7. Sequential events participating in one transaction.
8. Parallel event handlers with isolated execution scopes and optional independent transactions.
9. Explicit transaction suppression.
10. Explicit independent transaction creation.
11. Atomic business-state, inbox, and outbox persistence.
12. Explicit SaveChangesAsync inside a managed transaction.
13. Automatic persistence checkpoints.
14. Explicit opt-in transaction retry policies.
15. Transactional failure propagation through Either.

Show the actual registration experience, handler implementation, policy configuration, and expected behavior.

The multi-DbContext example is particularly important. The current solution options document primarily shows single-DbContext registration and leaves the shared-connection registration as an unspecified overload.

The architecture must demonstrate that the multi-module scenario can be configured without excessive registration boilerplate or infrastructure responsibilities leaking into business handlers.

Prefer standard EF Core registration and usage wherever reasonably possible.

The consumer should not need to understand the internal transaction coordinator merely to implement a normal command handler.

## 20. Verification expectations

Automated tests should focus on meaningful observable guarantees rather than internal implementation details.

The core scenarios should cover:

- Successful transaction commit.
- Rollback after handler failure.
- Rollback-only behavior after a swallowed nested failure.
- Multiple DbContexts participating in one local transaction.
- Read-your-own-writes through persistence checkpoints.
- Explicit SaveChangesAsync within a managed transaction.
- Atomic inbox, outbox, and business-state persistence.
- Standalone query execution without a managed transaction.
- Independent transaction semantics.
- Transaction suppression.
- Parallel handler scope isolation.
- Partial success across independently executed handlers.
- Rejection of incompatible transaction participants.
- Failure and cancellation cleanup.
- Explicit retry behavior, including fresh execution state.
- Unknown commit outcome handling.

Use focused relational integration tests where they provide meaningful evidence.

Do not expand the scope into a comprehensive container-based infrastructure or testing platform.

Document which provider-specific behaviors remain unverified.

## 21. Final direction

Model C is accepted as the architectural direction.

Proceed with architecture approval and subsequently with architecture and API design.

The objective is not to maximize abstraction flexibility. It is to provide reliable transactional semantics, preserve NEvo's modular architecture, and keep the normal developer experience simple.

Use explicit guarantees rather than implicit assumptions.

Where a simpler design satisfies the confirmed requirements, prefer it over a more generalized or theoretically extensible solution.

Do not begin implementation until the concrete architecture and consumer-facing API have been reviewed.

If a confirmed requirement cannot be satisfied without significantly increasing complexity or introducing new architectural constraints, surface the trade-off for owner review rather than silently expanding the scope.