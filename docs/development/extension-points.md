---
id: development.extension-points
type: architecture
title: Extension points
status: current
read_when:
  - adding a new handler-type kind (not just a new handler)
  - implementing a custom IMessageHandlerFactory
  - evaluating whether an extension approach is safe
  - plugging storage or audit into NEvo.Transactions
  - adding a check that runs before a commit
summary: >
  The IMessageHandlerFactory contract a third-party handler-type author must implement,
  and a consolidated list of extension approaches that look plausible but are unsafe or
  unsupported today.
related:
  - development.messaging-pipeline
  - development.processing-model
---

# Extension points

## Intended extension points

### `IMessageHandlerFactory` — adding a new handler-type kind

Defined in `src/NEvo.Messaging/Handling/IMessageHandlerFactory.cs`:

```csharp
public interface IMessageHandlerFactory
{
    public Type ForInterface { get; }
    IMessageHandler Create(MessageHandlerDescription messageHandlerDescription);
    IEnumerable<MessageHandlerDescription> GetMessageHandlerDescriptions(Type handlerType, Type handlerInterface);
}
```

This is the contract for adding a **new kind** of handler interface to NEvo (the way
`NEvo.Messaging.Cqrs` adds `ICommandHandler<TMessage>` on top of the generic
`IMessageHandler` pipeline) — distinct from a consumer simply writing a handler for an
existing kind (`ICommandHandler<T>`/`IEventHandler<T>`), which is a usage-guide topic
(see `docs/usage/commands.md`/`docs/usage/events.md`), not this document's concern.

- `ForInterface` declares which handler interface type this factory adapts (e.g.
  `ICommandHandler<>`).
- `GetMessageHandlerDescriptions` is called during reflection-based startup discovery to
  find every method on a candidate type that should be treated as a handler for
  `handlerInterface`, returning one `MessageHandlerDescription` per match.
- `Create` builds the `IMessageHandler` adapter instance from a `MessageHandlerDescription`
  — the object the messaging pipeline actually invokes via `IMessageHandler.HandleAsync`.

Discovery and registration: `MessageHandlerExtractor`
(`src/NEvo.Messaging/Handling/MessageHandlerExtractor.cs`) takes `IEnumerable<IMessageHandlerFactory>`
from DI and indexes them by `ForInterface`. Registering a new handler-type kind means
implementing `IMessageHandlerFactory` and registering it in DI alongside NEvo's built-in
factories (e.g. `CommandHandlerAdapterFactory`, registered by `NEvo.Messaging.Cqrs`'s
`AddCommands()`) — there is no separate discovery mechanism to configure beyond normal DI
registration.

### `ITransactionProvider` — plugging storage into the transaction engine

Defined in `src/NEvo.Transactions/Extensibility/ITransactionProvider.cs`
(`NEvo.Transactions.Extensibility`). The engine calls `ExecuteInTransactionAsync` to open
a boundary (one call per owned transaction) and `IsTransientFailure` to classify failures
for retry. `TranslateConflict` turns the conflict exception of the store into
[`ConcurrencyConflictException`](../reference/packages/NEvo.Transactions.md#concurrency-conflicts),
with the original as its inner exception, and returns every other exception unchanged. NEvo
calls it when an error leaves a message handler; the provider applies it itself to what leaves
its transaction. The default changes nothing. A provider that wraps another one must forward the
call, otherwise a publisher sees the exception of the store. The `ITransactionBoundary` it passes to the action is what nested units join;
its `CheckpointAsync` flushes pending work (e.g. dirty EF contexts) before a nested unit
reads, and `MarkRollbackOnly` records a joined failure. Register it scoped. `NEvo.EntityFramework` ships
`EfTransactionProvider` through `AddEntityFrameworkTransactions<TDbContext>()`; a custom
store implements the same interface and must report `TransactionCompletionState`
faithfully (`Committed`, `RolledBack`, `CommitOutcomeUncertain`). The provider never
decides propagation or retry; the engine does. See the
[transaction model](transaction-model.md).

### `ITransactionValidator` — a check before a commit

Defined in `src/NEvo.Transactions/Extensibility/ITransactionValidator.cs`. Register any number as scoped services. The
engine asks them after the open changes are saved and before the commit; an error rolls back the local transaction. A
validator only reads and answers, and `Abandon` only forgets what it noted: neither undoes work of another system. Order,
failure and cost are in the [transaction model](transaction-model.md#validators-before-a-commit), the contract in the
[package reference](../reference/packages/NEvo.Transactions.md#validators-before-a-commit). `NEvo.Ddd.EntityFramework`
ships one for forgotten domain events; an application that stores aggregates elsewhere registers its own with
[`AddCustomDomainEventCheck`](../reference/packages/NEvo.Messaging.Ddd.md#a-check-of-your-own).

### `IExecutionLifecycleObserver` — audit and diagnostics of transactional work

Defined in `src/NEvo.Transactions/Extensibility/ExecutionLifecycle.cs`. Register any
number of implementations in DI. For every root operation, from Messaging or
`ITransactionalExecutor`, the engine reports `TransactionCompleted` per opened
transaction, `AttemptCompleted` per attempt (with `WillRetry`) and one
`OperationCompleted` with the `ExecutionOutcomeTree` (superseded attempts marked
`IsSuperseded`). All methods have empty defaults. Observers run sequentially after
the root completes, with `CancellationToken.None`; their exceptions are logged and
never change the result. Per-scope state for observers lives in
`IExecutionScope.Items`, reachable through `IExecutionScopeAccessor.Current`.

### `ExecutionScopeEntries<T>` — per-scope state with an open/closed flag

`NEvo.Transactions.Extensibility.ExecutionScopeEntries<T>` attaches entries that implement `IExecutionScopeEntry`
(`IsOpen`) to the current `IExecutionScope`, and finds the visible or innermost one (innermost scope first, newest first).
`NEvo.Audit` uses it for audited operations. An entry is open while its body runs; code that needs "the current entry"
must check `IsOpen`.

### `NEvo.Audit.Extensibility` — audit extension points

Defined in `src/NEvo.Audit/Extensibility/`.

- `IAuditStore`: one per store key. `Append` adds a record to the open transaction; `WriteFailureAsync` writes a final
  failure record in its own transaction and reconciles an `OutcomeUnknown` record by operation id. `RequireRecords` (default
  true) turns off the completeness check for stores that do not require a record per change.
  `AttachPendingRecords` runs before each flush of an operation and puts back records the application dropped from its
  unit of work (for example with `ChangeTracker.Clear()`); `PendingRecords` after the final flush must be zero, otherwise the
  operation fails with `AuditRecordMissingException` (`audit-missing`) and rolls back.
- `IAuditMetadataEnricher`: adds message, correlation and causation ids (`NEvo.Messaging.Audit` registers one).
- `IAuditChangeSink`: how a store adapter attributes automatic changes and records change events to the innermost open
  operation of its store.
- `IAuditWriteExemption` (`NEvo.Audit.EntityFramework`): a narrow write outside an audited operation, consulted last, per
  execution; it can never admit audit rows or recorded types.

See [`NEvo.Audit`](../reference/packages/NEvo.Audit.md) and
[`NEvo.Audit.EntityFramework`](../reference/packages/NEvo.Audit.EntityFramework.md).

### `NEvo.Authorization.Extensibility` — authorization extension points

Application code uses the `NEvo.Authorization` namespace only. The types that extend authorization live in
`NEvo.Authorization.Extensibility` (`src/NEvo.Authorization/`), so ordinary development never sees snapshot
management or executors:

- `IAccessProvider` (with `AccessRequest`, `AccessSource`, `RoleDefinition`, `RoleAssignment`, `ScopeConstraint`,
  `GrantProvenance`, `AccessProviderCapabilities`): supplies raw access input for an identity. Return `Left`, never
  `Right`, on an outage. `GrantNormalizer` (and its results) normalizes that input; `AccessSnapshot` and
  `AccessSnapshotMemo` hold one frame's snapshot (lazy, refreshed on expiry, fail closed).
- `IAuthorizationExecutionState` and `IAuthorizationExecutionStateProvider`: the innermost authorization frame;
  `IExecutionIdentitySource` and `IExecutionIdentityAccessor`: where the identity comes from; `IPermissionRegistry`.
- `IAuthorizedQueryExecutor` with `AuthorizedUpdatePlan<T>`, `AuthorizedAssignment<T>`,
  `IAuthorizedAssignmentVisitor<T, TResult>`, `ProtectedPath` and `UpdateDisjointness`: one executor per query provider.
  It must finish materialization and dispose every reader before its task completes, never retain an expression, and
  return `Proven` from `ProveUpdateDisjoint` only for a real proof. See
  [`NEvo.Authorization`](../reference/packages/NEvo.Authorization.md) and
  [`NEvo.Authorization.EntityFramework`](../reference/packages/NEvo.Authorization.EntityFramework.md).

`Grant`, `IAuthorizer`, `PermissionRequest`, `AuthorizedQuery<T>` and the other application types stay in
`NEvo.Authorization`.

### `IInboundHeaderPolicy` — admitting inbound message envelopes

`NEvo.Messaging.Context.IInboundHeaderPolicy` is consulted by `NEvo.Messaging.Web` at `/dispatch` ingress with the
names of the reserved headers it removed; a `Left` ends the request. The default admits all, and
`AddMessageAuthorization` installs one that rejects any `nevo-auth-*` key. See
[Message context](message-context.md#reserved-headers).

### `IOperationStore` and `IOperationCaller` — repeatable operations

Defined in `NEvo.Messaging.Operations` (`src/NEvo.Messaging/Operations/OperationContracts.cs`):

- `IOperationStore`: persistence contract for repeatable operations (`ClaimAsync`, `SetResultAsync`, `RemoveAsync`).
  `ClaimAsync` and `SetResultAsync` must participate in the message's active shared transaction and fail if none is
  active or if the store belongs to another connection/store. `NEvo.Messaging.EntityFramework` ships
  `EntityFrameworkOperationStore` and its hourly bounded cleanup service via `AddEntityFrameworkOperations<TDbContext>()`.
- `IOperationCaller`: resolves a stable caller key (`Either<Exception, string>`) after handler permission enforcement
  (stage 200). `NEvo.Messaging.Authorization` registers the default implementation via `AddMessageAuthorization()`,
  using `Principal.ToKey()` and rejecting scoped permissions that lack a message binding. Register a custom
  `IOperationCaller` before `AddMessageAuthorization()` to override it.

### Scope bindings and conditions

Application extension points of authorization, registered with `AddScopeBindings<T>()`: `IScopeBindingProvider`
binds dimensions per resource type and adds expressible conditions (`Condition<TPermission>`) and point-only ones
(`IPointCondition<T>`). See the [authorization guide](../usage/authorization.md).

### Audience boundary

A `*.Extensibility` namespace (`NEvo.Transactions.Extensibility`, `NEvo.Audit.Extensibility`,
`NEvo.Authorization.Extensibility`) holds what a library author implements or observes. Application code needs only the
root namespace of a package, so keep new application-facing types out of `Extensibility` and new plug-in contracts out
of the root (DEC-21). NEvo.Iam has no public extension contract yet; see
[IAM extensibility](iam-extensibility.md).

### New processing strategies

See `docs/development/processing-model.md` § "Intended extension points" — implement
`IMessageProcessingStrategy` and add it to `IMessageProcessingStrategyFactory`. Strategy
registration order matters (first matching `ShouldApply` wins).

## Forbidden or unsafe extension approaches

- **Do not rely on `PersistentStepExecutor` (`NEvo.Orchestrating`) for real state
  persistence today.** No `IOrchestratorStateRepository` implementation exists anywhere
  in this repository — not in `NEvo.Orchestrating`, not in
  `NEvo.Orchestrating.EntityFramework` (which provides only an EF entity shape and table
  configuration, no working repository). Supplying `PersistentStepExecutor` without
  writing your own `IOrchestratorStateRepository` implementation will not persist
  anything.
- **Do not concatenate the raw results of several access sources in one `IAccessProvider`.** Roles with the same id
  are merged by normalization, so two systems' roles add up. See [IAM extensibility](iam-extensibility.md).
- **Do not add a new project reference or external package without a specification and
  owner approval.** Both are explicit owner-approval gates (see
  `docs/development/package-boundaries.md` § "Changing a dependency" and § "External
  dependency ownership", and `.nevo/agent-instructions.md`).
- **Do not modify transaction, session, or `DbContext` lifetime behavior** without a
  specification and owner approval — see `docs/development/transaction-model.md`.
- Choose an explicit `MessageProcessingStage` or `MessageProcessingHandlerStage`
  for middleware that must wrap another stage. Both registration helpers default
  to `Custom`. Registration order only resolves ties. See the
  [pipeline table](messaging-pipeline.md).
- Use `IMessageTransactionPolicyContributor` for category defaults and
  `ITransactionProvider` for local transaction ownership. Follow the
  [transaction model](transaction-model.md) for joins and checkpoints.

## Required tests

`dotnet build` confirms an `IMessageHandlerFactory`/`IMessageProcessingStrategy`
implementation satisfies its interface. Beyond that, add characterization tests per
`docs/development/testing-strategy.md` before changing existing extension-point
behavior — do not change behavior and write tests simultaneously.
