# Audit: NEvo.Audit packages (DEC-22)

**Source.** The owner returned the design on 2026-12-22. The owner wants a separate audit
package that other parts of a system can use easily, instead of the audit complexity
inside NEvo.Iam. This answers note 18d04d42 with its option (b): extract a generic audit
package now, with NEvo.Iam as its first consumer. It also settles notes 105e6841,
669c8605 and 118ca8b8 (§8).

**Precedence.** This document is the design of the audit mechanism. Where
`architecture.md` §7b or `api-draft.md` (NEvo.Iam) describe the same mechanism with IAM
names, this document wins. §9 maps every replaced IAM type.

**Unchanged.** Every semantic guarantee approved for IAM audit stays the same, now for any
audited store:
- atomic success records;
- per-operation completeness;
- failure records after the root's final outcome, in a fresh scope and an audit-only
  transaction;
- `OutcomeUnknown` with reconciliation by `OperationId`;
- the discard and preserve rules across retries;
- rules 1–8;
- redaction;
- the health check and the counter.

## 1. What a developer gets

| Need | How |
|---|---|
| Who changed what, for every change of some entities | `log.RecordChangesOf<TEntity>()`. One event per added, modified or deleted entity, written automatically in the same transaction |
| Audit every command of a module | `AddMessageAudit(o => o.AuditAllCommands = true)`. Each command on a store that has an audit log is an audited operation |
| Audit only selected operations | `[Audited("name")]` on a handler, or `IAuditedExecutor.ExecuteAsync("name", …)` in direct code |
| A business event ("api key rotated", "user locked out") | `IAuditLog.Record(new AuditEvent(...))` inside the operation |
| Denials, failures, rollbacks and uncertain commits | Automatic: one failure record per failed operation, written after the final outcome |
| Forbid unaudited changes to a store | `log.RequireAuditedOperation()` |
| Read the trail | `db.AuditRecords()`, a read-only `IQueryable`, combined with the authorization API (`authorizer.For<P>().Query(db.AuditRecords())…`) |

Application code never sees execution scopes, entries, observers, classification or
failure writers. The compiled examples are in §11.

## 2. Packages and placement

| Package | Contains | References |
|---|---|---|
| **`NEvo.Audit`** (new) | `IAuditedExecutor`, `IAuditLog`, `AuditEvent`, `AuditOutcome`, `[Audited]`, `IAuditReasonCode`, exceptions, `AuditOptions`, `AddNevoAudit`. Internally: operation entries and their scope data, the outcome observer, rules 1–8, the final view, redaction, telemetry and the health check. Extension points (`NEvo.Audit.Extensibility`): `IAuditStore`, `IAuditMetadataEnricher` | `NEvo.Transactions`, `NEvo.Authorization` (actor capture through `IExecutionIdentityAccessor`; no grants), `Microsoft.Extensions.Diagnostics.HealthChecks.Abstractions` |
| **`NEvo.Audit.EntityFramework`** (new) | `AddEntityFrameworkLog<TContext>`, `ApplyNevoAudit` (model), `AuditRecord` (read model), `AuditRecords()`, and the EF `IAuditStore` (success append, the audit-only failure transaction, the `OutcomeUnknown` lookup). Interceptors: change attribution, automatic change events, append-only, `RequireAuditedOperation` | `NEvo.Audit`, `NEvo.EntityFramework`, `Microsoft.EntityFrameworkCore.Relational` |
| **`NEvo.Messaging.Audit`** (new) | `AddMessageAudit`, the handler-stage middlewares (150 entry, 460 execution scope), and the message metadata enricher (message, correlation and causation ids) | `NEvo.Audit`, `NEvo.Messaging` |
| `NEvo.Iam` (changed) | It consumes the three. It keeps only the IAM rules (§9) | adds `NEvo.Audit`, `NEvo.Audit.EntityFramework`, `NEvo.Messaging.Audit` |

Placement, evaluated:
- **Three packages** (chosen). This is the pattern of `NEvo.Transactions` and
  `NEvo.Messaging.Authorization`: direct use needs neither Messaging nor EF, and a store
  adapter carries the provider dependency.
- **Keep the mechanism in NEvo.Iam** (rejected by the owner). A second consumer would copy
  it.
- **Put it in `NEvo.Transactions`** (rejected). Audit is a domain concern with its own
  storage and identity. The transaction foundation receives only the generic pieces of §8.
- **One audit package referencing EF and Messaging** (rejected). It would force both
  dependencies on every user.

Package graph additions (`docs/development/package-boundaries.md`):
- `NEvo.Audit` → `NEvo.Transactions`, `NEvo.Authorization`;
- `NEvo.Audit.EntityFramework` → `NEvo.Audit`, `NEvo.EntityFramework`;
- `NEvo.Messaging.Audit` → `NEvo.Audit`, `NEvo.Messaging`.

`NEvo.Audit` never references EF, ASP.NET or Messaging.

## 3. Concepts

- **Audited operation.** The unit of audit. It has a fresh `OperationId`, a
  `ParentOperationId` (the innermost open audited operation of the flow), a name, and
  metadata captured when the entry is allocated:
  - the actor (`ExecutionIdentity.Actor` from the current authorization frame, or none);
  - the application context (`AuditOptions.ApplicationContext`);
  - the start time (`TimeProvider`);
  - the enrichers' metadata. Messaging adds the message, correlation and causation ids.
    Without Messaging, the correlation id is `Activity.Current`'s trace id.

  An operation is created by:
  - a handler with `[Audited]`;
  - with `AuditAllCommands`, any command handler whose transaction store has a log;
  - each call of `IAuditedExecutor.ExecuteAsync`.

  The entry is allocated **before enforcement** (handler stage 150, or the first step of
  `ExecuteAsync`), so denials are audited.
- **Audit log.** One per transactional store key. Atomicity with the audited change
  requires the record to be in the **same transaction**, so an operation always writes to
  the log of its own transaction's store:
  - `AddEntityFrameworkLog<TContext>()` binds the log to the store key under which
    `TContext` is registered with `AddEntityFrameworkTransactions`;
  - IAM registers its log on `"nevo-iam"`;
  - several logs can coexist (IAM plus application logs). Records never cross stores.
- **Audit event.** `IAuditLog.Record(AuditEvent)`, or an automatic change event. It is
  added to the log's context and commits or rolls back with the operation. `Outcome` is
  `Succeeded` by default. `Denied` is allowed for events whose state change commits, such
  as a lockout counter. `Failed` and `OutcomeUnknown` are reserved for the failure path.
- **Completeness** (`RequireRecords`, on by default). On `Right`, after the final flush,
  an operation that changed tracked state in the log's store must have written at least
  one record carrying **its own** `OperationId`. Otherwise its result becomes
  `Left(AuditRecordMissingException)`. Automatic change events count, so "every change"
  logs are always complete.
- **Final outcome and failure records.** These are written once per root, after every
  commit or rollback under it, by the audit observer (§4.3).

## 4. Runtime

### 4.1 Entry and execution scope

1. **Allocate the entry.** This happens at handler stage 150 (`NEvo.Messaging.Audit`) or at
   `ExecuteAsync` start. The entry is attached to the current execution scope with the
   generic per-scope helper (§8.2).
   - Without an execution scope (transactional messaging not composed) the result is
     `Left(AuditConfigurationException)`.
   - The log is chosen by the store key of the transaction policy: the handler's resolved
     policy, or the call's `TransactionPolicy` (default `Required` with the default store).
   - An explicit `[Audited]` or `ExecuteAsync` on a store with no log returns
     `Left(AuditConfigurationException)` before any work.
   - `AuditAllCommands` skips commands whose store has no log.
2. **Execution scope.** It opens only for an actual invocation: handler stage 460, inside
   the handler inbox (a duplicate never opens one), or inside `ExecuteAsync`'s
   transaction.
   - Pending tracked changes are flushed under the parent before the scope opens.
   - The entry is marked `Invoked` and captures the active transaction.
   - On `Right`, pending changes are flushed under this scope, then completeness is
     decided.
   - The scope closes in `finally`.
3. **Completion.** The entry stores its own result: `Right`, `Left`, or `Duplicate` when
   the handler inbox returned `Right` without invoking. The result is final for that
   attempt.

`IAuditedExecutor` is a thin consumer of `ITransactionalExecutor`, with **identical
overloads and closure rules** (DEC-21):
- the closure form supports `Required`/`Supports` only and is never retried;
- `RequiresNew`, `Suppress` or retry need the service-resolved form;
- each attempt allocates its own entry.

There is no transaction logic of its own. An audited operation needs a transaction for
success records: `Record` without an active transaction on the log's store throws
`AuditOperationRequiredException`. Denials before invocation need none, because they are
recorded on the failure path.

### 4.2 Store adapter (EF)

`AddEntityFrameworkLog<TContext>` registers its interceptors on `TContext` (and on every
`TrackChangesIn<TOther>()`) through `services.ConfigureDbContext<T>`. The host's
`AddDbContext` call stays unchanged. The interceptors resolve the scope accessor from the
application provider, so there is no internal context property.

| Interceptor | Behaviour |
|---|---|
| Attribution (`SavingChanges`) | Counts the added, modified and deleted entries of tracked contexts toward the innermost open operation of the same store. It excludes audit records and `IgnoreChangesOf<T>` types. The counts are applied after `SavedChanges`. A failed save that included audit records marks the operation `AuditWriteFailed` (rule 6 reason `audit-write-failed`) |
| Automatic change events (`RecordChangesOf<T>`) | Before the save, it adds one event per changed `T`: action `"{Entity}.added\|modified\|deleted"`, target = the primary key (`"k1,k2"`), and details = the changed property names. With `includeValues`, it adds the old and new values. Values are redacted like any details |
| Append-only | A modified or deleted `AuditRecord`, or an `AuditRecord` not created by NEvo.Audit, throws `AuditConfigurationException`. `AuditRecord` has no public constructor or setters |
| `RequireAuditedOperation()` | A change to a tracked context with no open audited operation of that store throws `AuditOperationRequiredException`. Migrations and `HasData` seeding are unaffected; runtime seeding runs inside an operation |
| Audit-only mode | The failure transaction's context accepts only added failure records (`Denied`, `Failed`, `OutcomeUnknown`). Anything else throws |

The model comes from `modelBuilder.ApplyNevoAudit(table, schema)` in the host's
`OnModelCreating`. It is explicit, so the host's migrations include the table. Startup
validation fails when a log's context has no audit entity, or when two logs share a store.

### 4.3 Final outcome (observer)

`AuditOutcomeObserver : IExecutionLifecycleObserver`:
- It collects each owned transaction's completion error (`OnTransactionCompletedAsync`).
- In `OnOperationCompletedAsync`, exactly once per root, it builds the **final view**
  through the tree helper (§8.1):
  - entries of non-superseded scopes are kept;
  - entries beneath a replaced attempt are discarded when they never ran in a transaction,
    or ran in that attempt's boundary transaction;
  - entries of independently finalized transactions (`RequiresNew`, isolated boundaries)
    are kept and judged by their own transaction;
  - a final attempt that was refused before its callback is re-created from the earlier
    attempt's metadata, then classified.
- Each kept entry is classified exactly once by rules 1–8 (below), and failures go to
  the store's failure writer.
- Classification and writer errors are logged and never change the caller's result.

Rules, in order. The first that matches decides:

| # | Condition | Record |
|---|---|---|
| 1 | Handler-inbox duplicate | none (the original delivery was audited) |
| 2 | `Left` whose innermost cause is an `UnauthorizedAccessException`, before invocation or before any change | `Denied`, reason `permission-denied` or `identity-unavailable` |
| 3 | Invoked, and the transaction is `CommitOutcomeUncertain` (including cancellation during `COMMIT`) | `OutcomeUnknown`, reason `commit-uncertain` |
| 4 | Invoked, `Right`, and the transaction `Committed` | none (its success records committed) |
| 5 | `RolledBack` by cancellation before `COMMIT`, and the entry's own error is absent or a cancellation | none (logged at Debug) |
| 6 | Invoked, `RolledBack`, own `Left` | `Failed`, reason from the error |
| 7 | Invoked, own `Right`, `RolledBack` with an enclosing transaction | `Failed`, reason `rolled-back-with-enclosing` |
| 8 | Anything else that is not `Right` (not invoked, no transaction, never completed) | `Failed`, reason from the error |

**Reason codes.** An exception in the chain that implements
`IAuditReasonCode.AuditReasonCode` decides first. NEvo.Iam's exceptions implement it, for
example `transaction-required`. Otherwise, in order:
- `audit-write-failed`, `audit-missing`;
- `validation` (`ValidationException`);
- `transaction-guarantee` (any `TransactionGuaranteeException`, including the EF and
  store-guard variants);
- `cancelled`, `timeout`;
- `database-error` (`DbException`/`DbUpdateException`);
- otherwise `error`.

Details carry only the innermost exception type name, never its message.

### 4.4 Failure writer

For each failure, through `IAuditStore.WriteFailureAsync`:
- **Isolation.** It opens a **new DI scope**, a fresh context and its **own** audit-only
  transaction (`RequiresNew`, retry disabled, the log's store). It is bounded by
  `AuditOptions.FailureWriteTimeout`.
- **`OutcomeUnknown`.** It first looks for a `Succeeded` record with the same
  `OperationId`, and writes nothing if one exists (reconciliation).
- **No recursion.** The observer runs after the root, with no execution scope current, so
  the write is never itself an audited operation.
- **On write error:** the error is logged; the counter `nevo.audit.failure_write_errors`
  (tag `store`) is incremented; and the health check **`nevo-audit`** becomes `Degraded`
  (per-store data) until a later failure write succeeds.

### 4.5 Redaction

Detail values under keys that contain a sensitive fragment are stored as `[redacted]`.
The built-in fragments are `password`, `secret`, `token`, `key`, `recovery`, `code`,
`credential`, `hash`, `otp`, `pin`, `cookie` and `certificate`. Hosts add fragments with
`AuditOptions.SensitiveDetailKeyFragments`. This applies to explicit events and to
automatic change values.

## 5. Messaging integration (`NEvo.Messaging.Audit`)

- **Stage 150 (entry).** It applies to handlers with `[Audited]`, and to command handlers
  when `AuditAllCommands` is on and their store has a log. The operation name is the
  attribute's name, otherwise the message type name.
- **Stage 460 (execution scope).** Only for an actual invocation.
- **Enricher.** It adds `MessageId`, `CorrelationId` and `CausationId` from the message
  context.
- **Requirement.** It needs `AddTransactionalMessaging()`. Startup validation fails
  without it when any handler is audited.
- Queries and events are audited only with an explicit `[Audited]`.
- Message stages and the authorization pipeline are unchanged. Denials at handler
  stage 200 are recorded as rule 2, because the entry exists before enforcement.

## 6. Public API

```csharp
namespace NEvo.Audit;

public enum AuditOutcome { Succeeded, Denied, Failed, OutcomeUnknown }

/// An event of the current audited operation; committed or rolled back with the operation's changes.
public sealed record AuditEvent(string Action, string? Target = null, IReadOnlyDictionary<string, string>? Details = null)
{
    public AuditOutcome Outcome { get; init; } = AuditOutcome.Succeeded;   // Succeeded or Denied; Failed/OutcomeUnknown → ArgumentException
    public Principal? Actor { get; init; }                                  // default: the operation's captured actor
    public string? ReasonCode { get; init; }
}

public sealed record AuditOperationInfo(Guid OperationId, Guid? ParentOperationId, string Operation, string StoreKey);

public interface IAuditLog   // scoped
{
    Option<AuditOperationInfo> Current { get; }   // the innermost open audited operation of this flow
    /// Throws AuditOperationRequiredException without an open operation or without an active transaction on its store.
    void Record(AuditEvent auditEvent);
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class AuditedAttribute(string? operation = null) : Attribute { public string? Operation { get; } }

/// Same overloads, defaults and closure rules as ITransactionalExecutor (DEC-21), plus the operation name.
/// Default policy: Required on the default store. The store key selects the audit log.
public interface IAuditedExecutor
{
    Task<Either<Exception, T>> ExecuteAsync<T>(string operation,
        Func<CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default);
    Task<Either<Exception, T>> ExecuteAsync<T>(string operation, TransactionPolicy policy,
        Func<CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default);
    Task<Either<Exception, T>> ExecuteAsync<TService, T>(string operation,
        Func<TService, CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
        where TService : notnull;
    Task<Either<Exception, T>> ExecuteAsync<TService, T>(string operation, TransactionPolicy policy,
        Func<TService, CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
        where TService : notnull;
}

/// Implemented by exceptions that know their audit reason code (e.g. NEvo.Iam's guard exceptions).
public interface IAuditReasonCode { string AuditReasonCode { get; } }

public sealed class AuditOperationRequiredException(string message) : InvalidOperationException(message);
public sealed class AuditRecordMissingException(string operation) : Exception, IAuditReasonCode;   // "audit-missing"
public sealed class AuditConfigurationException(string message) : InvalidOperationException(message);

public sealed class AuditOptions
{
    public string? ApplicationContext { get; set; }
    public TimeSpan FailureWriteTimeout { get; set; } = TimeSpan.FromSeconds(5);
    public ISet<string> SensitiveDetailKeyFragments { get; }          // added to the built-in list
}
public sealed class NevoAuditBuilder
{
    public IServiceCollection Services { get; }
    public NevoAuditBuilder Configure(Action<AuditOptions> configure);
}
// Microsoft.Extensions.DependencyInjection
public static IServiceCollection AddNevoAudit(this IServiceCollection services, Action<NevoAuditBuilder> configure);  // idempotent; calls AddTransactionalExecution()

namespace NEvo.Audit.Extensibility;   // store adapters; not needed by application code
public interface IAuditStore
{
    string StoreKey { get; }
    void Append(AuditOperationInfo operation, AuditEvent auditEvent, AuditMetadata metadata);   // into the operation's transaction
    Task<Either<Exception, Unit>> WriteFailureAsync(AuditFailure failure, CancellationToken cancellationToken);   // own scope + transaction
}
public sealed record AuditMetadata(Principal? Actor, string? MessageId, string? CorrelationId, string? CausationId,
    string? ApplicationContext, DateTimeOffset StartedAt);
public sealed record AuditFailure(Guid OperationId, Guid? ParentOperationId, string Operation, AuditOutcome Outcome, string ReasonCode,
    string? Target, AuditMetadata Metadata, DateTimeOffset CompletedAt, IReadOnlyDictionary<string, string>? Details);
public interface IAuditMetadataEnricher { void Enrich(AuditMetadataBuilder metadata); }   // Messaging: message/correlation/causation ids
public sealed class AuditMetadataBuilder { public string? MessageId { get; set; } public string? CorrelationId { get; set; } public string? CausationId { get; set; } }
// Change attribution reported by adapters:
public interface IAuditChangeSink
{
    /// Counts changes toward the innermost open operation of `storeKey`; false when none is open.
    bool Attribute(string storeKey, int changes);
    void MarkRecordWriteFailed(string storeKey);
}
```

```csharp
namespace NEvo.Audit.EntityFramework;

public sealed class EntityFrameworkAuditLogBuilder<TContext> where TContext : DbContext
{
    public EntityFrameworkAuditLogBuilder<TContext> RecordChangesOf<TEntity>(bool includeValues = false) where TEntity : class;
    public EntityFrameworkAuditLogBuilder<TContext> IgnoreChangesOf<TEntity>() where TEntity : class;      // excluded from completeness
    public EntityFrameworkAuditLogBuilder<TContext> TrackChangesIn<TOtherContext>() where TOtherContext : DbContext;   // same store
    public EntityFrameworkAuditLogBuilder<TContext> RequireAuditedOperation();
    public EntityFrameworkAuditLogBuilder<TContext> RequireRecords(bool required = true);                  // default true
}

/// Read model of the append-only audit table; created only by NEvo.Audit (private constructor and setters).
public sealed class AuditRecord
{
    public Guid Id { get; }
    public Guid OperationId { get; }
    public Guid? ParentOperationId { get; }
    public string Operation { get; }
    public string Action { get; }
    public AuditOutcome Outcome { get; }
    public string? ActorKind { get; }
    public string? ActorId { get; }
    public string? Target { get; }
    public string? ReasonCode { get; }
    public string? Details { get; }            // JSON object, redacted
    public string? MessageId { get; }
    public string? CorrelationId { get; }
    public string? CausationId { get; }
    public string? ApplicationContext { get; }
    public DateTimeOffset StartedAt { get; }
    public DateTimeOffset RecordedAt { get; }
}

public static class AuditModelBuilderExtensions
{
    public static ModelBuilder ApplyNevoAudit(this ModelBuilder modelBuilder, string table = "audit_records", string? schema = null);
}
public static class AuditDbContextExtensions
{
    public static IQueryable<AuditRecord> AuditRecords(this DbContext context);   // AsNoTracking; startup-validated mapping
}
// Microsoft.Extensions.DependencyInjection
public static NevoAuditBuilder AddEntityFrameworkLog<TContext>(this NevoAuditBuilder builder,
    Action<EntityFrameworkAuditLogBuilder<TContext>>? configure = null) where TContext : DbContext;   // relational providers only
```

```csharp
namespace NEvo.Messaging.Audit;

public sealed class MessageAuditOptions { public bool AuditAllCommands { get; set; } }
// Microsoft.Extensions.DependencyInjection
public static NevoAuditBuilder AddMessageAudit(this NevoAuditBuilder builder, Action<MessageAuditOptions>? configure = null);
```

## 7. Error and cancellation contracts

| API | Success | Runtime failure (`Left`) | Throws (programmer error) |
|---|---|---|---|
| `IAuditedExecutor.ExecuteAsync` | the work's `Right`, committed with its records when the call owns the transaction | everything `ITransactionalExecutor` returns; `AuditRecordMissingException` (completeness); `AuditConfigurationException` (no log for the store, no execution scope) | as `ITransactionalExecutor`: `ArgumentException` for closure misuse |
| Audited handler (stages 150/460) | the handler's result | the same, plus the handler's own `Left` | none |
| `IAuditLog.Record` | the record is added to the transaction | n/a | `AuditOperationRequiredException` (no open operation, or no active transaction on its store); `ArgumentException` for a `Failed`/`OutcomeUnknown` outcome |
| EF interceptors | the save proceeds | the save fails with `AuditOperationRequiredException` (`RequireAuditedOperation`) or `AuditConfigurationException` (append-only or audit-only violation), returned as `Left` by the operation | none |
| Failure writer | the record is written, or reconciled | never surfaces to the caller: logged, counted and reported by the health check | none |

Cancellation:
- Cancellation before `COMMIT` is not audited as a failure (rule 5).
- Cancellation during `COMMIT` is `OutcomeUnknown` (rule 3).
- The failure writer ignores the caller's token and uses its own timeout.

## 8. Foundation refinements (notes 105e6841, 669c8605, 118ca8b8: implement)

These three notes describe generic logic that NEvo.Iam had to rebuild. Moving it into the
foundation shrinks NEvo.Audit and gives every library the same behaviour.

1. **Outcome tree interpretation (note 105e6841), `NEvo.Transactions.Extensibility`.**
   - `ExecutionScopeOutcome` gains `IsReplacedAttempt`: an `Attempt` followed by a later
     attempt of the same `Operation`. This is the node itself, not inherited.
     `IsSuperseded` is unchanged.
   - `ExecutionOutcomeTree` gains `bool IsReplacedWork(IExecutionScope scope, Guid?
     transactionId)`. It is true when the scope lies beneath a replaced attempt and the
     work ran in no transaction, or in the boundary transaction of a replaced attempt on
     its ancestor path. Independently finalized transactions are never replaced work.
   - The audit final view is that predicate plus the refused-final-attempt rule.
2. **Typed per-scope data (note 669c8605), `NEvo.Transactions.Extensibility`.**
   - `ExecutionScopeEntries<T> where T : class, IExecutionScopeEntry` provides `Attach(accessor, entry)`, `Visible(accessor)`
     (innermost scope first, newest first), `Innermost(accessor, predicate)` and
     `In(IExecutionScope)` (for observers).
   - `IExecutionScopeEntry` exposes `bool IsOpen`.
   - It is thread-safe for parallel flows of one scope.
   - The singleton-interceptor smell (`IamDbContext.ScopeAccessor`) disappears: the
     interceptors are registered with `ConfigureDbContext` and get the accessor from DI
     (§4.2).
3. **Commit ownership (note 118ca8b8), `NEvo.EntityFramework`.**
   - Every context enlisted by `AddEntityFrameworkTransactions` gets the coordinator's
     `DbTransactionInterceptor`.
   - While the coordinator owns the connection's transaction, a `Begin`, `Commit` or
     `Rollback` **not issued by the coordinator itself** throws
     `EfTransactionGuaranteeException`. The coordinator marks its own calls with a
     per-scope "completing" flag, so there is no reliance on detach-then-commit ordering.
   - This covers transactions opened directly on `IEfTransactionCoordinator` too, the gap
     that was "still undetectable".
   - It is documented as a contract in `docs/development/transaction-model.md` and tested
     in `NEvo.EntityFramework.Tests`.
   - IAM's `IamTransactionOwnershipGuard` is removed. IAM keeps only its rule that a store
     inside an open IAM operation may not begin a transaction of its own; that is now
     covered by the generic interceptor.

## 9. NEvo.Iam after extraction

**IAM keeps:**
- the `"nevo-iam"` log registration;
- `ApplyNevoAudit(schema: "iam")` inside `IamDbContext`;
- `RequireAuditedOperation()`;
- `IgnoreChangesOf` for OpenIddict protocol-state entities, which are allowed only in the
  protocol scope;
- `IamCommandGuard` (per-execution `CommandSource` DML rules) and the protocol scope;
- read-only `IamDbContext` instances;
- startup rows 1–7;
- IAM's operation names and its `Denied` business events (lockout and so on), written with
  `IAuditLog.Record`;
- the IAM exceptions, which implement `IAuditReasonCode`;
- the IAM audit queries over `AuditRecords()` with IAM permissions.

**Replaced types:**

| IAM type (architecture §7b, api-draft) | Now |
|---|---|
| `IIamOperations.RunAsync(op, body, ct, policy)` | `IAuditedExecutor.ExecuteAsync<IServiceProvider, T>(op, policy with StoreKey "nevo-iam", …)`. `IIamOperations` is removed, and `NEvo.Iam.Identity` calls `IAuditedExecutor` |
| `IamOperationContext` | `IAuditLog.Current` (`AuditOperationInfo`) and the service-resolved scope |
| `IIamAuditWriter`, `IamAuditRecord` | `IAuditLog`, `AuditEvent` |
| `IamAuditOutcome` | `AuditOutcome` |
| `IamFailureAuditEntry`, `IIamFailureAuditWriter`, `IamOutcomeObserver`, `IamOutcomeClassifier`, `IamRuntime`, `IamOperationEntry`, `IamScopes`, the stage-150/460 middlewares | `NEvo.Audit` internals (`AuditFailure` and `IAuditStore` for adapters) and `NEvo.Messaging.Audit` |
| `IamAuditRecordEntity` (schema `iam`) | `AuditRecord` mapped by `ApplyNevoAudit(schema: "iam")`, with the same columns plus `Action` and the `Affected` → `Target` rename. No data migration is needed (unreleased, DEC-12) |
| `IamTransactionGuard` (attribution, audit-only, append-only, operation required) | the `NEvo.Audit.EntityFramework` interceptors |
| `IamTransactionOwnershipGuard` | the `NEvo.EntityFramework` commit-ownership interceptor (§8.3) |
| health `nevo-iam-audit`, counter `nevo.iam.audit.failure_write_errors` | `nevo-audit` (per-store data, store `nevo-iam`) and `nevo.audit.failure_write_errors{store}` |
| `IamOptions.FailureAuditTimeout`, `ApplicationSource` | `AuditOptions.FailureWriteTimeout`, `ApplicationContext`. IAM sets them when unset |

## 10. Verification

| # | Test (SQLite file database, real transactions) | Expected |
|---|---|---|
| A1 | IAM suite T1–T31, re-pointed at the NEvo.Audit names | Passes unchanged in substance. IAM is the first consumer |
| A2 | A non-IAM log (`ConfigDbContext`, store `config`), with an audited command, a direct `ExecuteAsync` and a service-resolved `RequiresNew` | Success records atomic with the change. A rollback leaves no success record and writes one `Failed` record. Each record carries its own `OperationId` and the parent id |
| A3 | `RecordChangesOf<Setting>(includeValues: true)`: add, modify, delete; a key containing `token` | One event each, with the action, the target key and the changed properties. Values are present and the sensitive key is redacted. Completeness is satisfied without explicit records |
| A4 | `RequireAuditedOperation()`: a change outside any operation; inside one; migrations | Rejected (`AuditOperationRequiredException`); accepted; unaffected |
| A5 | Two logs (`nevo-iam` and `config`) in one host; an IAM operation and a config operation in parallel and nested | Records land only in their own store. A config operation nested in an IAM operation is a child (`ParentOperationId`) with its own transaction |
| A6 | `AuditAllCommands`: a command on a logged store; a command on a store without a log; an explicit `[Audited]` on a store without a log | Audited; not audited; `Left(AuditConfigurationException)` before the handler |
| A7 | Denial at stage 200; denial inside `ExecuteAsync` before any change | `Denied` (`permission-denied`), written after the rollback |
| A8 | Retry: a transient fault in attempt 1 with a committed `RequiresNew` child, then a commit in attempt 2 | Attempt 1's joined work is discarded. The child's record is kept (its own transaction). One success set from attempt 2 (`IsReplacedWork`, §8.1) |
| A9 | An uncertain commit with and without a committed success record | `OutcomeUnknown`, or nothing (reconciled by `OperationId`) |
| A10 | The failure store is unavailable | The caller's result is unchanged. The error is logged, the counter is incremented, and `nevo-audit` is `Degraded` until the next successful write |
| A11 | Append-only: modify or delete an `AuditRecord`; attach a forged one | Rejected before SQL |
| A12 | `AuditRecords()` through `authorizer.For<P>().Query(...)` | Authorized, ordered and paged; no tracking |
| A13 | Package independence: `NEvo.Audit` + `NEvo.Audit.EntityFramework` without `NEvo.Messaging` (direct use only) | Works; no Messaging assembly loaded |
| A14 | Foundation refinements: the `IsReplacedAttempt`/`IsReplacedWork` matrix; `ExecutionScopeEntries<T>` innermost-open lookup under parallel flows; commit, begin or rollback by a non-coordinator caller on an enlisted context (engine-owned, and coordinator-owned without the engine) | As §8. The commit-ownership checks throw `EfTransactionGuaranteeException` and the transaction stays usable for the coordinator to roll back |
| A15 | Examples §11 | Compile as part of the samples project (F11) |

## 11. Examples

These examples are compiled (`net10.0`, nullable enabled, warnings as errors) together with
the api-draft consumer examples, against the signatures of §6 and of the api-draft
(scratch harness, attempt 18). Application namespaces only.

```csharp
using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Transactions;
using static LanguageExt.Prelude;

namespace Shop.Configuration;

// ===================================================================================================================
// A1. Model: the audit table lives in the module's own DbContext (its own store, its own migrations)
// ===================================================================================================================
public sealed class Setting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

public sealed class FeatureFlag
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; }
}

public sealed class ConfigDbContext(DbContextOptions<ConfigDbContext> options) : DbContext(options)
{
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<FeatureFlag> FeatureFlags => Set<FeatureFlag>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Setting>().HasKey(s => s.Key);
        modelBuilder.Entity<FeatureFlag>().HasKey(f => f.Name);
        modelBuilder.ApplyNevoAudit(schema: "config");                 // append-only audit table in this context
    }
}

public sealed class SettingNotFoundException(string key) : ResourceNotFoundException($"Setting '{key}' not found.");

public sealed class ManageConfiguration : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("configuration.manage", "Manage configuration"); }
public sealed class ReadConfigurationAudit : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("configuration.audit.read", "Read the configuration audit trail"); }

// ===================================================================================================================
// A2. Registration
// ===================================================================================================================
public static class AuditRegistration
{
    public static void Configure(WebApplicationBuilder builder)
    {
        builder.Services.AddDbContext<ConfigDbContext>(o => o.UseSqlite(builder.Configuration.GetConnectionString("Config")));
        builder.Services.AddEntityFrameworkTransactions<ConfigDbContext>(storeKey: "config");

        builder.Services.AddNevoAudit(audit => audit
            .Configure(o => o.ApplicationContext = "config-tool")
            .AddEntityFrameworkLog<ConfigDbContext>(log => log
                .RecordChangesOf<Setting>(includeValues: true)          // "every change": one event per changed setting, automatically
                .RecordChangesOf<FeatureFlag>()
                .RequireAuditedOperation())                            // no change to this store outside an audited operation
            .AddMessageAudit(o => o.AuditAllCommands = true));        // every command on the "config" store is an audited operation
    }
}

// ===================================================================================================================
// A3. "Every change": nothing audit-related in the handler (AuditAllCommands + RecordChangesOf)
// ===================================================================================================================
[RequirePermission<ManageConfiguration>]
public sealed record ChangeSetting(string Key, string Value) : Command;

public sealed class ChangeSettingHandler(ConfigDbContext db) : ICommandHandler<ChangeSetting>
{
    // Success: the change and the event ("Setting.modified", target "<key>", old/new value) commit together.
    // Denied (no permission) / failed / rolled back / uncertain commit: one failure record after the final outcome.
    public async Task<Either<Exception, Unit>> HandleAsync(ChangeSetting command, IMessageContext context, CancellationToken ct)
    {
        var setting = await db.Settings.FindAsync([command.Key], ct);
        if (setting is null)
            return new SettingNotFoundException(command.Key);
        setting.Value = command.Value;
        return unit;
    }
}

// ===================================================================================================================
// A4. "Selected operations": an explicit operation name and a business event
// ===================================================================================================================
public sealed record RotateApiKey(string Client) : Command;

[Audited("configuration.rotate-api-key")]
public sealed class RotateApiKeyHandler(ConfigDbContext db, IAuditLog audit) : ICommandHandler<RotateApiKey>
{
    public Task<Either<Exception, Unit>> HandleAsync(RotateApiKey command, IMessageContext context, CancellationToken ct)
    {
        db.Settings.Add(new Setting { Key = $"api-key:{command.Client}", Value = Guid.NewGuid().ToString("N") });
        audit.Record(new AuditEvent("api-key.rotated", Target: command.Client,
            Details: new Dictionary<string, string> { ["key"] = "new" }));    // "key" matches a sensitive fragment -> stored as [redacted]
        return UnitExt.DefaultEitherTask;
    }
}

// ===================================================================================================================
// A5. Direct use (no Messaging): an import job and an interactive service
// ===================================================================================================================
public sealed record SettingLine(string Key, string Value);

public sealed class SettingsImport(IAuditedExecutor audited, ConfigDbContext db)
{
    // One audited operation, one transaction: every changed Setting gets its automatic event; any Left rolls back and is
    // recorded as Failed after the rollback.
    public Task<Either<Exception, int>> ImportAsync(IReadOnlyList<SettingLine> lines, CancellationToken ct) =>
        audited.ExecuteAsync("configuration.import", async token =>
        {
            foreach (var line in lines)
            {
                var existing = await db.Settings.FindAsync([line.Key], token);
                if (existing is null)
                    db.Settings.Add(new Setting { Key = line.Key, Value = line.Value });
                else
                    existing.Value = line.Value;
            }
            return Right<Exception, int>(lines.Count);
        }, ct);
}

public sealed class FeatureFlagService(IAuditedExecutor audited, IAuthorizer authorizer)
{
    // Service-resolved: the flag store is resolved in the scope the engine chose; RequiresNew keeps the audited change even when
    // the caller later rolls back.
    public Task<Either<Exception, Unit>> ToggleAsync(string name, bool enabled, CancellationToken ct) =>
        authorizer.For<ManageConfiguration>().EnsureGrantedAsync(ct)
            .BindAsync(_ => audited.ExecuteAsync<ConfigDbContext, Unit>("configuration.toggle-flag", TransactionPolicy.RequiresNew,
                async (db, token) =>
                {
                    var flag = await db.FeatureFlags.FindAsync([name], token);
                    if (flag is null)
                        return Left<Exception, Unit>(new ResourceNotFoundException($"Flag '{name}' not found."));
                    flag.Enabled = enabled;
                    return Right<Exception, Unit>(unit);
                }, ct));
}

// ===================================================================================================================
// A6. Reading the audit trail with the authorization API (handle-free common path)
// ===================================================================================================================
public sealed record AuditLine(DateTimeOffset At, string Operation, string Action, AuditOutcome Outcome, string? ActorId, string? Details);

[RequirePermission<ReadConfigurationAudit>]
public sealed record GetSettingHistory(string Key, int Take) : Query<IReadOnlyList<AuditLine>>;

public sealed class GetSettingHistoryHandler(IAuthorizer authorizer, ConfigDbContext db) : IQueryHandler<GetSettingHistory, IReadOnlyList<AuditLine>>
{
    public Task<Either<Exception, IReadOnlyList<AuditLine>>> HandleAsync(GetSettingHistory query, IMessageContext context, CancellationToken ct) =>
        authorizer.For<ReadConfigurationAudit>().Query(db.AuditRecords())
            .Where(r => r.Target == query.Key)
            .OrderByDescending(r => r.RecordedAt)
            .Take(query.Take)
            .Select(r => new AuditLine(r.RecordedAt, r.Operation, r.Action, r.Outcome, r.ActorId, r.Details))
            .ToListAsync(ct);
}

// ===================================================================================================================
// A7. NEvo.Iam as a consumer (internal code, shown for orientation): same API, its own store and guards
// ===================================================================================================================
public sealed class IamStyleConsumer(IAuditedExecutor audited)
{
    // RequiresNew needs the service-resolved form (DEC-21): IAuditLog comes from the scope the engine opened.
    public Task<Either<Exception, Unit>> LockOutAsync(string userId, CancellationToken ct) =>
        audited.ExecuteAsync<IAuditLog, Unit>("iam.lockout", new TransactionPolicy(TransactionPropagation.RequiresNew, StoreKey: "nevo-iam"),
            (audit, token) =>
            {
                audit.Record(new AuditEvent("user.locked-out", Target: $"user:{userId}") { Outcome = AuditOutcome.Denied, ReasonCode = "lockout" });
                return UnitExt.DefaultEitherTask;
            }, ct);
}
```

## 12. Documentation and Task impact

**Documentation:**
- new `docs/usage/audit.md`: when to use each form (§1), registration, the "every change"
  and "selected operations" recipes, reading the trail, and the guarantees and limits
  (raw SQL and `ExecuteUpdate`/`ExecuteDelete` are not auto-recorded: record an explicit
  event);
- new `docs/reference/packages/NEvo.Audit.md`, `NEvo.Audit.EntityFramework.md` and
  `NEvo.Messaging.Audit.md`;
- `docs/development/package-boundaries.md`: the three nodes;
- `extension-points.md`: `IAuditStore`, `IAuditMetadataEnricher`, `IAuditChangeSink`,
  `ExecutionScopeEntries<T>`;
- `transaction-model.md`: commit ownership (§8.3), `IsReplacedWork`;
- `NEvo.Iam.md`: the audit section points to NEvo.Audit and keeps only the IAM rules.

**Task impact** (applied by the breakdown step):
- **New `audit-foundation`**, after `transactions-foundation`. It covers:
  - §8.1 and §8.2 in `NEvo.Transactions`, §8.3 in `NEvo.EntityFramework`;
  - `NEvo.Audit`, `NEvo.Audit.EntityFramework` and `NEvo.Messaging.Audit`, extracted from
    the implemented NEvo.Iam code rather than rewritten;
  - tests A2–A15, docs and package-boundary updates.
- **New `iam-on-audit`**, after `audit-foundation` and `iam-boundary-on-transactions`.
  NEvo.Iam consumes the packages as in §9, removing the moved code; A1.
  `iam-store-and-provider` then depends on it.
- **Callers of `IIamOperations`/`IIamAuditWriter`** (`iam-store-and-provider`,
  `iam-management-bootstrap`, `identity-*`): their Task texts use
  `IAuditedExecutor`/`IAuditLog`.
- **`docs-authorization-iam`**: adds the audit documentation, or references the
  `audit-foundation` docs.
