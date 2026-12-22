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
| Who changed what, for every change of some entities | `log.RecordChangesOf<TEntity>()`. One event per added, modified or deleted entity, written automatically in the same transaction. Changes of `TEntity` must happen inside an audited operation (a command, `[Audited]` or `ExecuteAsync`); a save outside one is rejected before SQL |
| Audit every command of a module | `AddMessageAudit(o => o.AuditAllCommands = true)`. Each command on a store that has an audit log is an audited operation |
| Audit only selected operations | `[Audited("name")]` on a handler, or `IAuditedExecutor.ExecuteAsync("name", …)` in direct code |
| A business event ("api key rotated", "user locked out") | `IAuditLog.Record(new AuditEvent(...))` inside the operation |
| Denials, failures, rollbacks and uncertain commits | Automatic: one failure record per failed operation, written after the final outcome |
| Forbid unaudited changes to a store | `log.RequireAuditedOperation()`. A narrow maintenance path outside operations is admitted with `log.AllowOutsideOperation<TExemption>()` (§4.2, rows 7–8) |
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

**Naming** follows the existing NEvo convention (`docs/development/package-boundaries.md`):
- a **storage adapter** is a suffix, `NEvo.<Capability>.<Store>`, like
  `NEvo.Authorization.EntityFramework` and `NEvo.Orchestrating.EntityFramework`. Hence
  `NEvo.Audit.EntityFramework`;
- an **integration into another package's pipeline** is prefixed by that host,
  `NEvo.<Host>.<Capability>`, like `NEvo.Messaging.Authorization` and
  `NEvo.Web.Authorization`. Hence `NEvo.Messaging.Audit`.

The reversed forms (`NEvo.Audit.Messaging`, `NEvo.EntityFramework.Audit`) would break that
convention. The rule is added to `package-boundaries.md` (§12).

**Test projects: one per package** (repository pattern `tests/<Package>.Tests`). Each is
added to the solution and to the package-reference check. Agents put each test where this
table says:

| Test project | New or existing | Tests (§10) |
|---|---|---|
| `NEvo.Audit.Tests` | new | Logic without EF or Messaging, on an in-memory test `IAuditStore`: rules 1–8 and reason codes, the final view under retry (A8), redaction and capture options (unit level of A19), the `IAuditedExecutor` propagation and closure rules (A16 executor rows), failure-write errors, the counter and health (A10) |
| `NEvo.Audit.EntityFramework.Tests` | new (SQLite file database) | A2–A5, A9, A11, A12, A17–A21, A23 |
| `NEvo.Messaging.Audit.Tests` | new | A6, A7 (stage-200 denial), stages 150/460 and the inbox duplicate, the metadata enricher, the messaging path of A8, the A16 handler rows (startup validation, handler not entered) |
| `NEvo.Audit.Independence.Tests` | new (pattern of `NEvo.Transactions.Independence.Tests`) | A13 |
| `NEvo.Transactions.Tests` | existing | A14: §8.1 and §8.2 |
| `NEvo.EntityFramework.Tests` | existing | A14: §8.3 (commit ownership) |
| `NEvo.Iam.Tests` | existing | A1, A22 (IAM protocol exemption under both rule sets) |
| `NEvo.Documentation.Samples.Tests` | existing | A15 |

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
  - **Store selection is the transaction's store selection.** It is the effective store
    key of the operation's policy:
    - an explicit key (`[Transactional(StoreKey = …)]`, `TransactionPolicy.StoreKey`);
    - otherwise `TransactionalOptions.DefaultStoreKey`;
    - otherwise the default (unnamed) store.

    An application whose own log is on a named store, next to IAM, sets
    `DefaultStoreKey = "config"`. Its unannotated handlers and executor calls then audit
    into `config`. IAM always passes `"nevo-iam"` explicitly (§11 A2). Work whose effective
    store has no log, but is explicitly audited, fails before it runs (§4.1).
- **Audit event.** `IAuditLog.Record(AuditEvent)`, or an automatic change event. It is
  added to the log's context and commits or rolls back with the operation. `Outcome` is
  `Succeeded` by default. `Denied` is allowed for events whose state change commits, such
  as a lockout counter. `Failed` and `OutcomeUnknown` are reserved for the failure path.
  Every row carries an unambiguous **write path**, `AuditRecord.Source`:
  - `Operation`: written inside the operation's transaction, any outcome;
  - `FinalOutcome`: written by the failure writer.

  Reconciliation uses the source, never the outcome (§4.4).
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
- the closure form supports only `Required` here (audit also forbids `Supports`, below) and is never retried;
- `RequiresNew`, `Suppress` or retry need the service-resolved form;
- each attempt allocates its own entry.

There is no transaction logic of its own.

**An effective transaction on the log's store is required before audited work runs**
(atomicity of the audit and the state):
- **Propagation.** An audited operation's effective propagation must be `Required` or
  `RequiresNew`.
  - `IAuditedExecutor` throws `ArgumentException` at the call for `Supports` or
    `Suppress`, in both forms and in any context. This is a programmer error,
    deterministic, and independent of whether a transaction happens to be active.
  - For audited handlers (`[Audited]`, or `AuditAllCommands` on a logged store), the
    **resolved** handler policy is checked by startup validation (`ValidateOnStart`,
    `AuditConfigurationException`). An audited query or event handler therefore needs
    `[Transactional]` (`Required` or `RequiresNew`). A command on a logged store that
    `AuditAllCommands` would cover, but that resolves to `Supports` or `Suppress`, also
    fails startup. It is never silently unaudited.
- **Runtime check before invocation.** At handler stage 460, and inside `ExecuteAsync`
  before the callback, the scope verifies three things:
  - an active coordinator transaction is visible;
  - its `StoreKey` equals the log's store;
  - the store has a log.

  Otherwise the result is `Left`, **without entering the handler or callback**:
  - `AuditConfigurationException` when there is no log or no transaction;
  - `TransactionGuaranteeException` for a joined transaction on another store, which the
    engine already reports on join.

  So no audited code can `SaveChanges` outside the transaction that will carry its records.
- **Denials before invocation** (handler stage 200) need no transaction: they are recorded
  on the failure path, as before.
- `IAuditLog.Record` without an open operation, or without an active transaction on its
  store, still throws `AuditOperationRequiredException`, as defense in depth.

### 4.2 Store adapter (EF): enforcement at execution time

`AddEntityFrameworkLog<TContext>` registers three interceptors on `TContext`, and on every
`TrackChangesIn<TOther>()` context (together, the **tracked contexts** of the log), through
`services.ConfigureDbContext<T>`. The host's `AddDbContext` call stays unchanged. The
interceptors resolve the scope accessor from the application provider, so there is no
internal context property.

**Admission: one decision per write, made in one place.** Every `SaveChanges` and every
command on a tracked context gets **one** admission decision. Only the NEvo.Audit.EntityFramework
interceptors make it. No other NEvo package installs its own admission interceptor on a
tracked context. NEvo.Iam's protocol rules, once a separate `IamCommandGuard`, are now an
exemption (row 7, §9). The rows are checked in order and the first match decides:

| # | Condition | Decision |
|---|---|---|
| 0 | A read or schema command (`LinqQuery`, `Migrations`, `Scaffolding`, `ValueGenerator`) | allowed |
| 1 | **Append-only.** A tracked modify or delete of an `AuditRecord`; an added `AuditRecord` that NEvo.Audit did not create; `ExecuteUpdate`/`ExecuteDelete` rooted at `AuditRecord` (rejected at compilation, (b)) | rejected, `AuditConfigurationException`. **Unconditional:** no mode, operation, option or exemption can change it |
| 2 | **Audit-only mode**: the failure writer's own transaction (§4.4), which has no audited operation | allowed only when the save contains nothing but added `FinalOutcome` records created by NEvo.Audit. Any other entry, and every bulk or raw command, is rejected (`AuditConfigurationException`). Rows 3 to 8 are not consulted, so `RequireAuditedOperation` and exemptions never affect it |
| 3 | `ExecuteSqlRaw`, `FromSqlQuery` or an unknown source, when the log has `RejectRawSql()` | rejected, `AuditConfigurationException` |
| 4 | An **open audited operation of the log's store**, with an active coordinator transaction on that store | allowed and attributed to the innermost operation (except `AuditRecord` and `IgnoreChangesOf<T>` entries) |
| 5 | **Recorded types**, outside an audited operation: a pending entry of a `RecordChangesOf<T>` type; or, on a log with any `RecordChangesOf`, **any** `ExecuteUpdate`/`ExecuteDelete` (the target of a bulk command is not reliably visible per execution, so this fails closed) | rejected **before SQL**, `AuditOperationRequiredException`. This applies **with or without** `RequireAuditedOperation`, and no exemption can lift it (see "Automatic change events") |
| 6 | The log has **no** `RequireAuditedOperation()` | allowed, not attributed (there is no operation) |
| 7 | An **exemption** registered with `AllowOutsideOperation<TExemption>()` admits the write (`AllowsSave` for the whole pending set, `AllowsCommand` for one command execution). The first that admits wins. `AllowOutsideOperation` without `RequireAuditedOperation()` fails startup validation (`AuditConfigurationException`), because row 6 would make the exemption dead code | allowed, not attributed |
| 8 | Otherwise | rejected **before SQL**, `AuditOperationRequiredException` |

**Composition rules.**
- **An exemption can only lift row 8.** Rows 1 to 5 are decided before any exemption is
  consulted. An exemption therefore never admits an audit-row write, a write in audit-only
  mode, rejected raw SQL or an unaudited change of a recorded type.
- **A save is admitted as a whole.** `AuditSaveRequest.Changes` holds every pending added,
  modified or deleted entry of the context. If one of them does not qualify, the exemption
  returns `false`. The whole save is then rejected and nothing is written.
- **A command is admitted per execution.** `AllowsCommand` runs on every execution,
  including query-cache hits. An exemption may consume a one-shot permit there (NEvo.Iam
  does). The call comes last, so a permit is consumed only when the command is really sent.
- **Exemption failures close the write.** An exemption that throws rejects the write. Its
  exception propagates, and nothing is sent.
- **`IgnoreChangesOf<T>` governs only attribution and completeness, never admission.** It
  matters inside an operation (row 4), where changes of `T` do not count toward
  completeness. It never admits a write outside one.
- **Other interceptors.** A host's own interceptors can add further rejections (logical
  AND). The NEvo decision never depends on another interceptor allowing a write.

**(a) `SaveChanges` interceptor** (`SavingChanges`, `SavedChanges`, `SaveChangesFailed`):

| Rule | Behaviour |
|---|---|
| Admission | Rows 1–8 above, decided in `SavingChanges` before any SQL. Append-only: NEvo.Audit's own `AuditRecord` instances are registered in a `ConditionalWeakTable`, and `AuditRecord` has no public constructor or setters |
| Attribution | Under row 4, added, modified and deleted entries (excluding `AuditRecord` and `IgnoreChangesOf<T>` types) are counted toward the innermost open operation of the store. The counts are applied after `SavedChanges`. A failed save that included audit records marks the operation `AuditWriteFailed` |
| Automatic change events | See "Automatic change events" below |

**(b) Query-compilation interceptor** (`IQueryExpressionInterceptor.QueryCompilationStarting`):
- An `ExecuteUpdate` or `ExecuteDelete` whose query root is the `AuditRecord` entity type
  throws `AuditConfigurationException` **during compilation**.
- A query that fails to compile is never put into EF's query cache, so **every execution,
  including repeated ones, is rejected before SQL**.
- This is the append-only rule for set-based DML. It does not depend on SQL text.
- (b) decides only what is true for **every** execution of a query: the root type. It
  never decides operation-dependent rules, because a query compiled inside an operation is
  cached and reused outside one. Those rules are applied per execution in (c).
- **Query tags are not used for admission.** Tags are diagnostic metadata. The SQLite
  provider drops them on `ExecuteUpdate`, and the owner ruled that they are no security
  contract (note 4e72c5c7, decision 90bf2fef). So the generic rules never depend on a tag
  or on SQL text. Row 5 for bulk DML is therefore per log ("any `RecordChangesOf`"), not
  per entity type. This is fail-closed: bulk DML on such a log runs inside an audited
  operation, and the operation then needs an explicit `IAuditLog.Record` for it.

**(c) Command interceptor** (`DbCommandInterceptor`). It runs on **every execution**,
including executions served from the query cache. It applies rows 0 to 8 by
`CommandEventData.CommandSource` before the command is sent:

| Source | Rule |
|---|---|
| `LinqQuery`, `Migrations`, `Scaffolding`, `ValueGenerator` | row 0 |
| `SaveChanges` | allowed here; the save was already admitted by (a) |
| `ExecuteUpdate`, `ExecuteDelete` | rows 2 and 4 to 8. Inside an operation it counts as one attributed change, so completeness then needs an explicit `IAuditLog.Record`; bulk statements produce no automatic events |
| `ExecuteSqlRaw`, `FromSqlQuery`, unknown | row 3. Otherwise like bulk DML (rows 2 and 4 to 8; row 5 per log as for bulk DML), with one attributed change |

**Trust boundary.**
- NEvo does not parse SQL. Raw SQL allowed by the rules above, and commands sent directly
  on the `DbConnection` without EF, are trusted code. They can modify the audit table or
  bypass attribution.
- The guarantees hold for EF tracked changes and EF set-based DML on tracked contexts.
- For tamper resistance against trusted code, the documentation recommends database
  permissions: the application role gets `INSERT` and `SELECT` only on the audit table.
- `RejectRawSql()` closes the EF raw-SQL path for stores that need it. Without it, raw
  SQL inside an audited operation is trusted to write its own explicit record.

**Automatic change events (`RecordChangesOf<T>`): captured with final keys, written before
commit.**

**A recorded change needs an audited operation; there is no implicit boundary.**
- Outside an audited operation, no transaction would carry the record, and no operation
  would append and flush it. EF's own implicit `SaveChanges` transaction may already have
  committed by `SavedChanges`.
- So a pending change of a recorded type outside an operation is **rejected in
  `SavingChanges`, before any SQL** (row 5, `AuditOperationRequiredException`). This holds
  with or without `RequireAuditedOperation()`. On such a log, every bulk command outside an
  operation is rejected the same way ((c)).
- NEvo does not wrap a bare `SaveChanges` in a framework-owned transaction or operation:
  - that would open a second, hidden transaction model next to the engine (DEC-19/21);
  - it would conflict with commit ownership (§8.3).
- The developer's way in is the usual one: a command under `AuditAllCommands`,
  `[Audited]`, or `IAuditedExecutor.ExecuteAsync`.
- `RecordChangesOf<T>` therefore implies "every change of `T` is inside an audited
  operation". Other entities of the store follow `RequireAuditedOperation()` (rows 6–8).
  Test A22.

Inside an operation:
1. **`SavingChanges`.** For each added, modified or deleted `T`, the interceptor captures:
   - the entity reference and its state;
   - the changed property names (all mapped scalars for `Added`/`Deleted`; modified ones
     for `Modified`);
   - with `IncludeValues()`, the original and current values. Redaction and exclusion
     (§4.5, on original and current classification) are applied **at capture, before
     anything is serialized**.

   The innermost open operation of the store is captured too. Keys are **not** read yet:
   store-generated keys may still be temporary.
2. **`SavedChanges`** (the save succeeded, still inside the coordinator transaction). The
   interceptor reads the **finalized** primary key of each captured entity and builds one
   `Operation`-source record per entity:
   - action `"{EntityType}.added|modified|deleted"`;
   - target = the key: the invariant string of a single key value, or
     `"Prop1=v1,Prop2=v2"` in key-property order for a composite key;
   - details = the changed property names and, if captured, the redacted values.

   A key that is still temporary at this point throws `AuditConfigurationException`
   (programmer error). The records are **added** to the log's context; nothing is written
   yet.
3. **Written in the same transaction before commit.** The added records are flushed by the
   operation's scope-end flush (§4.1). That flush covers the log context and every tracked
   context. The coordinator's pre-commit checkpoint flush covers them too. Completeness is
   decided after that flush, so automatic records count.
4. **Failure semantics.**
   - If the save fails, nothing is captured (`SaveChangesFailed` discards the capture).
   - If the later flush of the records fails, the operation is marked `AuditWriteFailed`,
     returns `Left`, and the transaction rolls back together with the change. That is
     rule 6, reason `audit-write-failed`.
   - If the operation fails for any other reason, the pending records roll back with it.
   - No automatic record can commit without its change, or the other way round.
5. `RecordChangesOf<T>` on a keyless entity type fails startup validation.

**Model.** `modelBuilder.ApplyNevoAudit(table, schema)` goes in the host's
`OnModelCreating`. It is explicit, so the host's migrations include the table. Startup
validation fails when:
- a log's context has no audit entity;
- two logs share a store;
- a tracked context is not enlisted on the log's store.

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
- `audit-write-failed`, `audit-missing`, `operation-required` (from `IAuditReasonCode`);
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
- **`OutcomeUnknown`.** It first looks for **any record with the same `OperationId` and
  `Source = Operation`**, whatever its outcome. If one exists, the commit happened and
  nothing is written (reconciliation).
  - This covers operations whose only committed events are `Denied` (a lockout).
  - Completeness guarantees such a record for every operation that changed state.
  - An operation that changed nothing and wrote nothing has nothing to reconcile, so
    `OutcomeUnknown` is recorded.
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

Name-based redaction cannot protect a value whose property name is harmless, such as
`Setting.Value` holding an API key. So automatic change events have **per-entry and
per-property rules, applied at capture, before serialization** (§4.2):
- **Values are off by default.** `RecordChangesOf<T>()` records the names of changed
  properties only. Values need `IncludeValues()`.
- `Exclude(x => x.P)`: `P` is never captured, neither its name nor its values.
- `Redact(x => x.P)`: `P`'s old and new values are always `[redacted]`.
- `RedactValuesWhen(entity => …)`: a **per-entry** predicate. When it is true, every
  captured value of that entry, old and new, is `[redacted]`. This is the rule for
  **dynamic names**, such as settings whose key is data:
  `RedactValuesWhen(s => s.IsSecret || AuditRedaction.IsSensitiveName(s.Key))`.
  - **It is evaluated on both classifications.** A change can reclassify the entry in the
    same save. For example, `IsSecret` goes from `true` to `false` together with `Value`,
    or `Key` is renamed from `smtp.password` to `ui.note`. Judging only the current state
    would then store the previous secret under a harmless name. So at capture the
    predicate is evaluated on:
    - the **current** instance (for `Added` and `Modified`);
    - an **original** instance (for `Modified` and `Deleted`), materialized from the
      entry's original values (`entry.OriginalValues.ToObject()`).
    - If **either** result is true, all old and new values of the entry are redacted.
  - **When the original classification is unavailable, the entry is redacted.** This is
    the conservative rule, applied in three cases:
    - the original instance cannot be materialized;
    - the predicate throws on either instance (logged at Warning, never rethrown into the
      save);
    - the original values are not store values. This happens when an entry is attached
      as `Modified` (`Update`/`Attach` plus a state change), which EF reports as every
      non-key property marked modified with original equal to current.
  - A false result on both, with both evaluations available, is the only path that keeps
    values.
- `AuditRedaction.IsSensitiveName(string)` exposes the built-in and configured fragment
  check for such predicates.
- A value removed by these rules is never written. A19 asserts that neither the old nor
  the new secret appears anywhere in the audit table.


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
/// Propagation must be Required or RequiresNew (Supports/Suppress → ArgumentException); the effective store selects the log.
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

public static class AuditRedaction
{
    public const string Redacted = "[redacted]";
    public static bool IsSensitiveName(string name);   // built-in + AuditOptions fragments
}

public sealed class AuditOperationRequiredException(string message) : InvalidOperationException(message), IAuditReasonCode;   // "operation-required"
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
    public EntityFrameworkAuditLogBuilder<TContext> RecordChangesOf<TEntity>(Action<ChangeRecordOptions<TEntity>>? configure = null) where TEntity : class;
    public EntityFrameworkAuditLogBuilder<TContext> RejectRawSql();                                       // ExecuteSqlRaw/FromSql/unknown always rejected
    public EntityFrameworkAuditLogBuilder<TContext> IgnoreChangesOf<TEntity>() where TEntity : class;      // attribution/completeness only; never admission
    public EntityFrameworkAuditLogBuilder<TContext> TrackChangesIn<TOtherContext>() where TOtherContext : DbContext;   // same store
    public EntityFrameworkAuditLogBuilder<TContext> RequireAuditedOperation();                             // admission rows 6/8 (§4.2)
    public EntityFrameworkAuditLogBuilder<TContext> AllowOutsideOperation<TExemption>()                   // admission row 7; resolved from DI
        where TExemption : class, IAuditWriteExemption;
    public EntityFrameworkAuditLogBuilder<TContext> RequireRecords(bool required = true);                  // default true
}

/// Capture rules of automatic change events (§4.5); applied at capture, before serialization.
public sealed class ChangeRecordOptions<TEntity> where TEntity : class
{
    public ChangeRecordOptions<TEntity> IncludeValues();                                              // default: names only
    public ChangeRecordOptions<TEntity> Exclude<TProperty>(Expression<Func<TEntity, TProperty>> property);  // never captured
    public ChangeRecordOptions<TEntity> Redact<TProperty>(Expression<Func<TEntity, TProperty>> property);   // values always redacted
    public ChangeRecordOptions<TEntity> RedactValuesWhen(Func<TEntity, bool> predicate);              // per entry, on original AND current; all values redacted
}

/// A narrowly permitted write outside an audited operation (§4.2 row 7). Consulted last: it can lift only row 8, never
/// append-only, audit-only mode, RejectRawSql or recorded types. A throwing exemption rejects the write.
public interface IAuditWriteExemption
{
    bool AllowsSave(AuditSaveRequest request);         // the whole pending set of the save; false → the save is rejected
    bool AllowsCommand(AuditCommandRequest request);   // one execution (also query-cache hits); may consume a one-shot permit
}
public sealed record AuditSaveRequest(string StoreKey, DbContext Context, IReadOnlyList<EntityEntry> Changes);   // added/modified/deleted entries
public sealed record AuditCommandRequest(string StoreKey, DbContext? Context, DbCommand Command, CommandSource Source);

public enum AuditRecordSource { Operation, FinalOutcome }   // write path; reconciliation uses it (§4.4)

/// Read model of the append-only audit table; created only by NEvo.Audit (private constructor and setters).
public sealed class AuditRecord
{
    public Guid Id { get; }
    public Guid OperationId { get; }
    public Guid? ParentOperationId { get; }
    public string Operation { get; }
    public string Action { get; }
    public AuditOutcome Outcome { get; }
    public AuditRecordSource Source { get; }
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
| `IAuditedExecutor.ExecuteAsync` | the work's `Right`, committed with its records when the call owns the transaction | everything `ITransactionalExecutor` returns; `AuditRecordMissingException` (completeness); `AuditConfigurationException` (no log for the effective store, no execution scope, no active transaction). The callback is not entered in these cases | as `ITransactionalExecutor`: `ArgumentException` for closure misuse, plus `ArgumentException` for `Supports`/`Suppress` |
| Audited handler (stages 150/460) | the handler's result | the same, plus the handler's own `Left`; the stage-460 check fails without entering the handler | startup: `AuditConfigurationException` when an audited handler resolves to `Supports`/`Suppress` |
| `IAuditLog.Record` | the record is added to the transaction | n/a | `AuditOperationRequiredException` (no open operation, or no active transaction on its store); `ArgumentException` for a `Failed`/`OutcomeUnknown` outcome |
| EF interceptors (§4.2) | the save or command proceeds | the save or command fails before SQL with `AuditOperationRequiredException` (admission rows 5 and 8: a recorded type outside an operation, or `RequireAuditedOperation` without an admitting exemption, tracked or bulk); an exemption's own exception or `AuditConfigurationException` (append-only, including set-based DML on audit rows at compilation, audit-only mode, rejected raw SQL), returned as `Left` by the operation | `AuditConfigurationException`: a temporary key at `SavedChanges`, or keyless `RecordChangesOf` (startup) |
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
- `IgnoreChangesOf` for OpenIddict protocol-state entities: protocol changes made inside
  an IAM operation (a password grant that also updates a lockout counter, administrative
  revocation) do not count toward completeness. It admits nothing;
- `RejectRawSql()`;
- no `RecordChangesOf`: IAM's events are explicit, so row 5 never blocks protocol bulk
  DML;
- the protocol scope, and its rules as **one exemption**,
  `AllowOutsideOperation<IamProtocolExemption>()`. It replaces the separate
  `IamCommandGuard` interceptor, so one admission decision covers both rule sets (§4.2):
  - `AllowsSave` is true only inside an `IamProtocolScope`, and only when every pending
    entry is an OpenIddict token or authorization entity. That covers issuance,
    redemption and rotation;
  - `AllowsCommand` is true only for `ExecuteUpdate`/`ExecuteDelete` inside an active,
    unused `IamProtocolOperation` that the command matches. It consumes the single-use
    permit. The matching is IAM's own approved rule and **stays fail-closed**: today it
    is the leading tag, so on SQLite a tagged `ExecuteUpdate` is rejected. Per the
    owner's decision 90bf2fef (note 4e72c5c7), Task `identity-openiddict-server` owns any
    replacement: tracked revocation through `SaveChanges`, or an explicitly authorized
    single-use mechanism that does not rely on SQL comments. The exemption interface does
    not change either way. That covers `PruneAsync`, the pruning hosted service and the bulk revocation
    overrides (architecture §7b);
  - everything else under protocol scope reaches row 8 and is rejected before SQL. That
    includes management entities, Identity users, an untagged or mismatched command, and
    a second command under a used permit. Audit rows and the failure writer are decided
    by rows 1–2 before the exemption is consulted;
  - exceptions: admission rejections on `IamDbContext` are the generic ones. Rows 5 and 8
    give `AuditOperationRequiredException`, reason `operation-required`; rows 1–3 give
    `AuditConfigurationException`. IAM tests T9 and T30 (A1) expect these names in place
    of `IamTransactionRequiredException`/`IamTransactionGuaranteeException` for
    admission. Their substance (rejected before SQL, nothing committed) is unchanged;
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
| `IamTransactionGuard` (attribution, audit-only, append-only, operation required) | the `NEvo.Audit.EntityFramework` interceptors (admission rows 1, 2, 4, 8) |
| `IamCommandGuard` (a separate `DbCommandInterceptor`) and the protocol-scope `SavingChanges` exception | `IamProtocolExemption : IAuditWriteExemption` (row 7). There is no second admission interceptor on `IamDbContext` |
| `IamTransactionOwnershipGuard` | the `NEvo.EntityFramework` commit-ownership interceptor (§8.3) |
| health `nevo-iam-audit`, counter `nevo.iam.audit.failure_write_errors` | `nevo-audit` (per-store data, store `nevo-iam`) and `nevo.audit.failure_write_errors{store}` |
| `IamOptions.FailureAuditTimeout`, `ApplicationSource` | `AuditOptions.FailureWriteTimeout`, `ApplicationContext`. IAM sets them when unset |

## 10. Verification

| # | Test (SQLite file database, real transactions) | Expected |
|---|---|---|
| A1 | IAM suite T1–T31, re-pointed at the NEvo.Audit names | Passes unchanged in substance. IAM is the first consumer |
| A2 | A non-IAM log (`ConfigDbContext`, store `config`), with an audited command, a direct `ExecuteAsync` and a service-resolved `RequiresNew` | Success records atomic with the change. A rollback leaves no success record and writes one `Failed` record. Each record carries its own `OperationId` and the parent id |
| A3 | `RecordChangesOf<Setting>(c => c.IncludeValues())`: add, modify, delete; a key containing `token` | One event each, with the action, the target key and the changed properties. Values are present and the sensitive key is redacted. Completeness is satisfied without explicit records |
| A4 | `RequireAuditedOperation()`: a change outside any operation; inside one; migrations | Rejected (`AuditOperationRequiredException`); accepted; unaffected |
| A5 | Two logs (`nevo-iam` and `config`) in one host; an IAM operation and a config operation in parallel and nested | Records land only in their own store. A config operation nested in an IAM operation is a child (`ParentOperationId`) with its own transaction |
| A6 | `AuditAllCommands`: a command on a logged store; a command on a store without a log; an explicit `[Audited]` on a store without a log | Audited; not audited; `Left(AuditConfigurationException)` before the handler |
| A7 | Denial at stage 200; denial inside `ExecuteAsync` before any change | `Denied` (`permission-denied`), written after the rollback |
| A8 | Retry: a transient fault in attempt 1 with a committed `RequiresNew` child, then a commit in attempt 2 | Attempt 1's joined work is discarded. The child's record is kept (its own transaction). One success set from attempt 2 (`IsReplacedWork`, §8.1) |
| A9 | An uncertain commit with and without a committed `Operation`-source record | `OutcomeUnknown`, or nothing (reconciled by `OperationId` and `Source`; see A18) |
| A10 | The failure store is unavailable | The caller's result is unchanged. The error is logged, the counter is incremented, and `nevo-audit` is `Degraded` until the next successful write |
| A11 | Append-only: modify or delete an `AuditRecord`; attach a forged one | Rejected before SQL |
| A12 | `AuditRecords()` through `authorizer.For<P>().Query(...)` | Authorized, ordered and paged; no tracking |
| A13 | Package independence: `NEvo.Audit` + `NEvo.Audit.EntityFramework` without `NEvo.Messaging` (direct use only) | Works; no Messaging assembly loaded |
| A14 | Foundation refinements: the `IsReplacedAttempt`/`IsReplacedWork` matrix; `ExecutionScopeEntries<T>` innermost-open lookup under parallel flows; commit, begin or rollback by a non-coordinator caller on an enlisted context (engine-owned, and coordinator-owned without the engine) | As §8. The commit-ownership checks throw `EfTransactionGuaranteeException` and the transaction stays usable for the coordinator to roll back |
| A15 | Examples §11 | Compile as part of the samples project (F11) |
| A16 | **Transaction before work:** `IAuditedExecutor` with `Supports` or `Suppress` (both forms); an audited query handler on default `Supports`; `[Audited]` on a store without a log; a joined transaction on another store | `ArgumentException` at the call; startup validation failure; `Left(AuditConfigurationException)`; `Left(TransactionGuaranteeException)`. **In every case the callback or handler is not entered** (a probe asserts it) and the store has **no durable change** (re-read in a fresh scope) |
| A17 | **Execution-time enforcement** on the `config` store with `RequireAuditedOperation()`: `ExecuteDelete`/`ExecuteUpdate` on `AuditRecords()`, executed twice (a cache hit) inside and outside an operation; bulk DML on `Setting` outside an operation, then the same compiled query inside one; tracked modify or delete of an `AuditRecord`; a forged added `AuditRecord`; `ExecuteSqlRaw` with and without `RejectRawSql()`; bulk DML in the audit-only failure transaction | Audit-row DML rejected on both executions, before SQL (a command interceptor spy sees nothing). `Setting` bulk DML rejected outside (`AuditOperationRequiredException`) and allowed and attributed inside (completeness then needs an explicit record). Tracked and forged audit writes rejected. Raw SQL follows §4.2 (c). Audit-only bulk rejected. Every rejected case leaves the tables unchanged |
| A18 | **Reconciliation by write path:** an operation whose only committed record is a `Denied` event (a lockout), with a commit fault injected after the database committed (commit-then-throw); the same with the commit really not done; a `Succeeded`-only operation | First: `CommitOutcomeUncertain`, and **no** `OutcomeUnknown` record (an `Operation`-source record with the `OperationId` exists). Second: one `OutcomeUnknown` record (source `FinalOutcome`). Third: as the first |
| A19 | **Secret values:** `RecordChangesOf<Setting>(IncludeValues + RedactValuesWhen(IsSecret or a sensitive name))`; create, rotate and delete `api-key:c1` (`IsSecret`); change a setting with a dynamic sensitive name (`smtp.password`) and one without (`ui.theme`) | For the secret and sensitive settings, **neither the old nor the new value appears anywhere in the audit table**: a full-text scan of every column of every row for both values finds nothing, and the values show `[redacted]`. `ui.theme` keeps its old and new values. `Exclude(x => x.P)` omits `P` from names and values. **Reclassification in one save, both directions:** `IsSecret` true→false with a new `Value`; `IsSecret` false→true with a new `Value`; `Key` renamed `smtp.password`→`ui.note` with a new `Value`, and the reverse rename. In each case both the old and the new value are absent from the table (full scan). **Unknown original:** a detached `Setting` attached with `Update` (original values not from the store), and a predicate that throws, give fully redacted entries and a Warning log; the save still succeeds |
| A20 | **Finalized keys:** an entity with a store-generated `int` key; one with a composite key (`TenantId`, `Code`); one with a client `Guid` key; then a failing flush of the automatic records (an injected `DbUpdateException` on the audit table) | The targets are the generated value (never a temporary negative value), `"TenantId=…,Code=…"` and the GUID, each written in the operation's transaction before commit. The failing flush gives `Left` with `audit-write-failed`, and both the entities and the records roll back |
| A21 | **Admission composition** (generic, test exemption `TestMaintenanceExemption` with `RequireAuditedOperation()`, on `config` with `RecordChangesOf<Setting>` and on a store `jobs` without `RecordChangesOf`): admitted save of an exempt entity outside an operation; the same save containing one non-exempt entry; on `jobs`, an admitted bulk command with a one-shot permit, executed twice (cache hit); on `config`, the same bulk command admitted by the exemption; the exemption admitting everything while the save also modifies an `AuditRecord`, adds a forged one, or changes a recorded `Setting`; `ExecuteDelete` on `AuditRecords()` with the exemption admitting everything; `ExecuteSqlRaw` under `RejectRawSql()`; an exemption that throws; the failure writer with the exemption installed (a denial before invocation) | Exempt save persisted, no attribution, no record. Mixed save rejected as a whole, before SQL. On `jobs` the bulk command is sent once and the second execution rejected (permit used); the spy sees one command. On `config` it is rejected by row 5 although the exemption admits. Audit-row, forged, recorded-type, audit DML and raw SQL rejected **although the exemption admits**, with the tables unchanged. The throwing exemption rejects the write with its exception. **The failure-only `Denied` record (`FinalOutcome`) is persisted** in the audit-only transaction (row 2), and a re-read in a fresh scope finds exactly that row |
| A22 | **IAM, both rule sets installed** (`NEvo.Iam.Tests`, real OpenIddict server, `RequireAuditedOperation`, `RejectRawSql`, `IamProtocolExemption`): authorization-code and refresh-token issuance at the token endpoint; the pruning hosted service run (tagged `PruneAsync` override) twice with a warm cache; administrative revocation inside an IAM operation; under protocol scope, a `SaveChanges` that updates an Identity user and one that adds an IAM role; an untagged `ExecuteUpdate` on tokens and a tagged one on users; a management command (`UserManager.UpdateAsync`) outside the runner and outside protocol scope; a denied management command (failure-only record) | Issuance, redemption and rotation persisted without an audited operation. Pruning (`ExecuteDelete`) removes the expired rows on both runs, one command per permit. On SQLite a tagged protocol `ExecuteUpdate` stays rejected (fail-closed, note 4e72c5c7) until `identity-openiddict-server` replaces the matching. Revocation committed with its operation record. The user and role saves, the untagged and mismatched commands and the unprotected management write are rejected before SQL (`AuditOperationRequiredException`); a command spy sees none of them and a fresh-scope re-read shows the rows unchanged. The denial persists one `Denied` `FinalOutcome` record in schema `iam` |
| A23 | **Recorded type without `RequireAuditedOperation`** (`RecordChangesOf<Setting>` only): a standalone `db.SaveChanges()` adding a `Setting` (store-generated-key variant included); an unrecorded `SettingDraft` saved standalone; `ExecuteUpdate` on `Setting` outside an operation, twice; the same `Setting` save inside `ExecuteAsync` | Standalone recorded save rejected in `SavingChanges` with `AuditOperationRequiredException`: the command spy sees no `INSERT`, and a fresh-scope re-read finds neither the setting nor a record. The unrecorded entity is saved (row 6). Bulk on `Setting` (and on any entity of this log) rejected on both executions, before SQL. Inside the operation: one `Setting.added` event with the **final** key, committed atomically with the setting |


## 11. Examples

These examples are compiled (`net10.0`, nullable enabled, warnings as errors) together with
the api-draft consumer examples, against the signatures of §6 and of the api-draft
(scratch harness, attempt 20). Application namespaces only.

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
    public bool IsSecret { get; set; }
}

public sealed class SettingDraft                                       // not audited: unpublished drafts that expire
{
    public Guid Id { get; set; }
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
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
    public DbSet<SettingDraft> SettingDrafts => Set<SettingDraft>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Setting>().HasKey(s => s.Key);
        modelBuilder.Entity<FeatureFlag>().HasKey(f => f.Name);
        modelBuilder.Entity<SettingDraft>().HasKey(d => d.Id);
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
        // Store selection: application work without an explicit store key runs on "config", so it is audited in the "config" log.
        // NEvo.Iam always passes "nevo-iam" explicitly; a single handler can still override with [Transactional(StoreKey = ...)].
        builder.Services.AddTransactionalExecution(o => o.DefaultStoreKey = "config");

        builder.Services.AddNevoAudit(audit => audit
            .Configure(o => o.ApplicationContext = "config-tool")
            .AddEntityFrameworkLog<ConfigDbContext>(log => log
                .RecordChangesOf<Setting>(c => c                        // "every change": one event per changed setting, automatically;
                                                                       // a Setting save outside an audited operation is rejected before SQL
                    .IncludeValues()                                   // old and new values, but never for secrets:
                    .RedactValuesWhen(s => s.IsSecret || AuditRedaction.IsSensitiveName(s.Key)))   // per entry, on original AND current values
                .RecordChangesOf<FeatureFlag>()                        // names of changed properties only (no values)
                .RequireAuditedOperation()                             // no change to this store outside an audited operation...
                .AllowOutsideOperation<ExpiredDraftCleanup>())         // ...except this one narrow maintenance path (A8)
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
        db.Settings.Add(new Setting { Key = $"api-key:{command.Client}", Value = Guid.NewGuid().ToString("N"), IsSecret = true });   // automatic event: values redacted
        audit.Record(new AuditEvent("api-key.rotated", Target: command.Client,
            Details: new Dictionary<string, string> { ["generation"] = "new" }));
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

// ===================================================================================================================
// A8. A permitted maintenance path outside audited operations (the store requires them): a write exemption
// ===================================================================================================================
public sealed class ExpiredDraftCleanup(TimeProvider time) : IAuditWriteExemption
{
    // Consulted only when no audited operation is open; it can never admit audit rows or recorded types (Setting, FeatureFlag).
    // Every pending change of the save must qualify, otherwise the whole save is rejected before SQL.
    public bool AllowsSave(AuditSaveRequest request) =>
        request.Changes.All(e => e.State == EntityState.Deleted && e.Entity is SettingDraft d && d.ExpiresAt < time.GetUtcNow());

    public bool AllowsCommand(AuditCommandRequest request) => false;     // no bulk DML outside audited operations
}

public sealed class DraftCleanupJob(ConfigDbContext db, TimeProvider time)
{
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var expired = await db.SettingDrafts.Where(d => d.ExpiresAt < now).ToListAsync(ct);
        db.SettingDrafts.RemoveRange(expired);
        return await db.SaveChangesAsync(ct);                            // admitted by ExpiredDraftCleanup; no audit record
    }
}
```

## 12. Documentation and Task impact

**Documentation:**
- new `docs/usage/audit.md`: when to use each form (§1), registration, the "every change"
  and "selected operations" recipes, reading the trail, and the guarantees and limits
  (raw SQL and `ExecuteUpdate`/`ExecuteDelete` are not auto-recorded: record an explicit
  event), the trust boundary for raw and direct SQL, the database-permission
  recommendation, and secret-value capture rules (original and current classification);
  the admission order (§4.2) and how to write a narrow `IAuditWriteExemption`; and why a
  recorded change needs an audited operation;
- new `docs/reference/packages/NEvo.Audit.md`, `NEvo.Audit.EntityFramework.md` and
  `NEvo.Messaging.Audit.md`;
- `docs/development/package-boundaries.md`: the three nodes, and the naming rule
  (storage adapter suffix, host-integration prefix);
- `extension-points.md`: `IAuditStore`, `IAuditMetadataEnricher`, `IAuditChangeSink`,
  `IAuditWriteExemption`,
  `ExecutionScopeEntries<T>`;
- `transaction-model.md`: commit ownership (§8.3), `IsReplacedWork`;
- `NEvo.Iam.md`: the audit section points to NEvo.Audit and keeps only the IAM rules.

**Task impact** (applied by the breakdown step):
- **New `audit-foundation`**, after `transactions-foundation`. It covers:
  - §8.1 and §8.2 in `NEvo.Transactions`, §8.3 in `NEvo.EntityFramework`;
  - `NEvo.Audit`, `NEvo.Audit.EntityFramework` and `NEvo.Messaging.Audit`, extracted from
    the implemented NEvo.Iam code rather than rewritten;
  - tests A2–A21 and A23 in the four test projects of §2 (new: `NEvo.Audit.Tests`,
    `NEvo.Audit.EntityFramework.Tests`, `NEvo.Messaging.Audit.Tests`,
    `NEvo.Audit.Independence.Tests`), docs and package-boundary updates, including the
    naming rule of §2.
- **New `iam-on-audit`**, after `audit-foundation` and `iam-boundary-on-transactions`.
  NEvo.Iam consumes the packages as in §9, removing the moved code (including
  `IamCommandGuard`, replaced by `IamProtocolExemption`); A1 and A22.
  `iam-store-and-provider` then depends on it.
- **Callers of `IIamOperations`/`IIamAuditWriter`** (`iam-store-and-provider`,
  `iam-management-bootstrap`, `identity-*`): their Task texts use
  `IAuditedExecutor`/`IAuditLog`.
- **`docs-authorization-iam`**: adds the audit documentation, or references the
  `audit-foundation` docs.
