---
id: packages.nevo-iam
type: reference
title: NEvo.Iam
status: draft
dependencies:
  - NEvo.Authorization
  - NEvo.Messaging.Cqrs
  - NEvo.EntityFramework
  - NEvo.Transactions
summary: >
  Composable Identity and Access Management: the single IamDbContext persistence and transaction
  boundary, its execution-time guards, IAM operations (a thin wrapper over ITransactionalExecutor) with
  atomic success audit, and failure audit written by a lifecycle observer from the foundation's final outcome tree.
read_when:
  - inspecting the IAM persistence and transaction boundary (IamDbContext, store "nevo-iam")
  - inspecting how IAM success and failure audit records are written
  - diagnosing an IamTransactionRequiredException, IamTransactionGuaranteeException or IamAuditMissingException
  - monitoring failure-audit writes (nevo-iam-audit)
---

# NEvo.Iam

## Purpose

`NEvo.Iam` hosts IAM management for an application. This package currently supplies the persistence and
transaction boundary that every IAM module builds on: one relational `IamDbContext`, one coordinator store
(`"nevo-iam"`), guards that reject writes outside that boundary, and the security audit (success records
committed with their change, failure records written after the final outcome). The functional modules
(catalog, roles, access, bootstrap) are built on this boundary.

## Responsibilities

- **The single IAM persistence boundary.** `IamDbContext` (schema `iam`, no public entity sets) is the only
  context for IAM-managed state. Its model is composed from the registered `IIamModelContributor`s. The model
  cache key includes the contributor set, so hosts with and without a module get the right model. No navigation
  crosses modules; each module reads and writes only its own entities through its own internal stores.
- **Transaction ownership.** `NEvo.Transactions` owns every IAM transaction on `IamPersistence.StoreKey`; `NEvo.Iam`
  contains no transaction begin or commit, retry loop or outcome tree of its own. IAM handlers carry
  `[Transactional(StoreKey = IamPersistence.StoreKey)]`. Interactive and hosted operations use
  `IIamOperations.RunAsync`, a thin wrapper over `ITransactionalExecutor`: it runs the body through
  `ExecuteAsync<IServiceProvider, T>` with the policy you pass (default `TransactionPolicy.Required`) on the store
  `"nevo-iam"`. **Interactive flows pass `TransactionPolicy.RequiresNew`**, so the operation commits or rolls back on its
  own, independently of the caller's transaction. Another store key in the policy is rejected
  (`IamTransactionGuaranteeException`). `IamOperationContext.Services` is the DI scope the engine chose (the caller's, an
  isolated scope or a retry attempt's scope).
- **IAM operations, the unit of audit.**
  - A *logical entry* is allocated before enforcement: handler stage 150 (`IamOperationEntryMiddleware`) for IAM
    handlers, or the first step inside the executor's work for `RunAsync` (one entry per execution, so a retried attempt
    allocates its own). The entry is kept in the `Items` of the foundation execution scope that was current when it was
    allocated. It holds a fresh `OperationId`, the parent operation, the actor
    from the authorization frame, the message, correlation and causation ids, `IamOptions.ApplicationSource` and
    the start time from `TimeProvider`.
  - An *execution scope* opens only for an actual invocation: handler stage 460 (`IamOperationExecutionMiddleware`,
    inside the handler inbox and the guard) or the body of `RunAsync`. A handler-inbox duplicate never opens one.
  - Scopes flush pending tracked changes at every boundary: on push (under the parent scope) and on pop (under the
    ending scope). Every security-managed change saved while a scope is innermost, and every
    `ExecuteUpdate`/`ExecuteDelete` execution, is attributed to that scope. Audit inserts are not changes.
  - **Completeness:** after the pop flush, an invocation with attributed changes needs at least one success audit
    record carrying its **own** `OperationId`; otherwise its result is `Left(IamAuditMissingException)` and the
    transaction rolls back. Records of other operations (parent, child or unrelated) never count.
- **Success audit.** `IIamAuditWriter.Record` stamps the current `OperationId` and adds the record to the
  operation's own `IamDbContext`, so it commits atomically with the change. Without an open operation and a
  coordinator transaction on `"nevo-iam"` it throws `IamTransactionRequiredException`. A failed audit insert fails
  the operation and rolls everything back.
- **Final outcome and failure audit.** See below.
- **Guards** on `IamDbContext` (EF interceptors). See below.

### Final outcome and failure audit

- `IamOutcomeObserver` is an `IExecutionLifecycleObserver`. The engine calls it once per root
  (`OnOperationCompletedAsync`), after every commit or rollback and every retry under that root, with the root's
  `ExecutionOutcomeTree`. IAM registers no message stage 350, 410 or 510 middleware and keeps no `AsyncLocal` node stack;
  the foundation's tree already holds the attempts, the transaction of every scope and its final state, and
  `IExecutionScopeAccessor` finds the open IAM operation of the current flow (guards, audit writer). Observer failures
  are logged by the engine and never change the operation's result.
- The observer builds the final view from the tree: the last attempt of every operation is kept whole; for an attempt
  followed by a later attempt (`IsSuperseded`), only the *joined* work is discarded (entries that ran in that
  attempt's boundary transaction or in no transaction), and entries of an independently finalized transaction (an
  isolated `RequiresNew` child) are kept. Each kept entry is classified once, rules in order:
  1. handler-inbox duplicate → none;
  2. the operation's own denial (`PermissionDeniedException`, `IdentityUnavailableException`) before any change →
     `Denied`;
  3. invoked, transaction `CommitOutcomeUncertain` (including cancellation during `COMMIT`) → `OutcomeUnknown`;
  4. invoked, own `Right`, `Committed` → none;
  5. `RolledBack` and the only error of the **transaction the entry ran in** is cancellation (before `COMMIT`) → none (debug log). The observer collects each owned transaction's completion error from `OnTransactionCompletedAsync` and correlates it by transaction id, so a cancelled independent child under a successful root is not a failure;
  6. invoked, `RolledBack`, own `Left` → `Failed` with its reason (`audit-write-failed`, `audit-missing`,
     `validation`, `transaction-guarantee`, `timeout`, …);
  7. invoked, own `Right`, `RolledBack` with an enclosing transaction → `Failed` (`rolled-back-with-enclosing`);
  8. any other failure (not invoked, or invoked without a transaction) → `Failed`.
- A `RunAsync` call the executor refuses before its work runs (for example another store key) is kept in the enclosing
  execution scope when there is one, and classified at root completion, after the enclosing transaction released its
  locks and under the same retry filtering. Only a call with no enclosing scope is recorded immediately.
  When a retried `RunAsync` ran its callback in an earlier attempt but its final attempt failed before the callback
  (for example the transaction could not be opened), the observer re-creates the refusal from the earlier entry's
  metadata in the final attempt and audits it.
- `IIamFailureAuditWriter.RecordAsync` writes each entry in a **new DI scope with a fresh `IamDbContext`** and its
  own `RequiresNew` transaction (through `ITransactionalExecutor`, never retried) in **audit-only mode**: only added `Denied`/`Failed`/`OutcomeUnknown` audit records
  pass; anything else, any `ExecuteUpdate`/`ExecuteDelete` and raw SQL throw `IamTransactionGuaranteeException`. For
  `OutcomeUnknown` it first looks up a success record with the entry's `OperationId` and writes nothing when one
  exists. It opens no IAM operation, so the observer finds nothing to classify for its own root (no recursion), and is bounded by
  `IamOptions.FailureAuditTimeout`, not the caller's token. The caller always receives the original result.

### Guards

| Guard | What it enforces |
|---|---|
| `SavingChanges` | Security-managed changes need an active coordinator transaction on `"nevo-iam"` that this instance is enlisted in, and an open execution scope; otherwise `IamTransactionRequiredException` before any SQL. Audit records are append-only (`IamTransactionGuaranteeException` for a modified or deleted record). Read-only factory instances are never written. |
| `TransactionStarting` / `TransactionCommitting` | Only the coordinator begins and commits. A begin while the coordinator owns the transaction is refused (by EF itself, before interceptors run); a begin or commit issued from inside an open IAM execution scope throws `IamTransactionGuaranteeException`. A commit is also rejected while the foundation's execution scope still shows that transaction as active (the engine detaches it before it commits), so a store committing during the body of an owned transaction is caught even outside an IAM operation. |
| Command guard (`DbCommandInterceptor`, every execution) | By `CommandSource`: `ExecuteUpdate`/`ExecuteDelete` are allowed and attributed inside an execution scope, allowed under the protocol scope only for the active protocol operation's tagged command (once), and rejected otherwise and in audit-only mode. Raw SQL (`ExecuteSqlRaw`, `FromSqlQuery`) and unknown sources are always rejected. Reads, migrations and `SaveChanges` pass. |

The internal protocol primitives `IamProtocolScope` (an `AsyncLocal` flag) and `IamProtocolOperation` (one permit
for one command whose text starts with the tag `nevo-iam:protocol:<operation>:<table>`) are used by the identity
module's OpenIddict stores. Application code cannot open them.

**Verified on EF Core 10.0.16** (see `PersistenceBoundaryTests`):
- EF reports `ExecuteUpdate` and `ExecuteDelete` through the distinct `CommandSource.ExecuteUpdate` and
  `CommandSource.ExecuteDelete` values on every execution, async and sync, including query-cache hits. The guard
  therefore uses `CommandSource` directly; the compile-time tag fallback is not needed.
- `TagWith` is rendered as a leading SQL comment for `ExecuteDelete`, but the SQLite provider does **not** render it
  for `ExecuteUpdate`. A tagged protocol `ExecuteUpdate` on SQLite is therefore rejected (fail closed).

## When to use

When an application hosts IAM management (embedded or standalone) on a relational database.

## When not to use

- Business modules never use or reference `IamDbContext`; they keep their own contexts and stores. IAM and
  business changes are never atomic with each other: an IAM command dispatched inside another store's transaction
  fails with `EfTransactionGuaranteeException` before any IAM write. Dispatch IAM commands as their own messages.
- An application that only checks permissions needs `NEvo.Authorization` (and an access provider), not this package.

## Dependencies

References `NEvo.Authorization`, `NEvo.Messaging.Cqrs`, `NEvo.EntityFramework` and `NEvo.Transactions`, plus
`Microsoft.EntityFrameworkCore.Relational` and `Microsoft.Extensions.Diagnostics.HealthChecks`. It references no
database provider. NuGet audit is enabled. See `src/NEvo.Iam/NEvo.Iam.csproj`. No package references `NEvo.Iam`.

## Public surface

- `AddNevoIam(this IServiceCollection, IConfiguration, Action<IamBuilder>)`; `IamBuilder.UseDbContext(Action<DbContextOptionsBuilder>)`.
- `IamOptions` (section `Iam`): `ApplicationSource`, `BootstrapAdministratorSubject`, `BootstrapNonce`,
  `BootstrapGrants`, `AuditRetention`, `FailureAuditTimeout` (default 10 s).
- `IamPersistence.StoreKey` (`"nevo-iam"`), `IamDbContext`, `IIamModelContributor`.
- `IIamOperations.RunAsync(operation, body, cancellationToken, TransactionPolicy? policy = null)`, `IamOperationContext`
  (`OperationId`, `ParentOperationId`, `Operation`, `Services`).
- `IIamAuditWriter`, `IamAuditRecord`, `IamAuditOutcome`, `IIamFailureAuditWriter`, `IamFailureAuditEntry`, `SubjectRef`.
- `IamTransactionRequiredException`, `IamTransactionGuaranteeException`, `IamAuditMissingException`,
  `IamPersistenceConfigurationException`.

Entities, stores, guards, the outcome observer and the handler middlewares (stages 150 and 460) are internal. See `src/NEvo.Iam/`.

## Configuration

```csharp
services.AddMessages();
services.AddCommands();
services.AddTransactionalMessaging();
services.AddEntityFrameworkMessageTransactions();   // NEvo.Messaging.EntityFramework: the ITransactionProvider adapter
services.AddNevoIam(configuration, iam => iam
    .UseDbContext(options => options.UseSqlServer(configuration.GetConnectionString("Iam"))));
```

`UseDbContext` (exactly once) registers `IamDbContext` as scoped, registers it with transaction coordination under
`"nevo-iam"` and enlists every instance, adds `IDbContextFactory<IamDbContext>` for read-only, non-enlisted
instances, and adds the guards. The host chooses the relational provider, the connection and the migrations; the
IAM database may be the business database or a separate one.

**Rejected configurations** (startup validator; one scope, one `IamDbContext`, no I/O). Each throws
`IamPersistenceConfigurationException` naming the row:

| # | Configuration |
|---|---|
| 3 | `IamDbContext` missing, registered twice, not `Scoped`, replaced, or not enlisted under `"nevo-iam"` |
| 4 | Another `DbContext` or a shared-connection factory under `"nevo-iam"`; an IAM handler with `[Transactional]` on another store key |
| 5 | A replaced or decorated `IIamAuditWriter` or `IIamFailureAuditWriter` |
| 6 | A non-relational or unconfigured provider (`Database.IsRelational()` false) |
| 7 | `UseDbContext` called more than once; `IamDbContext` options replaced or configured again (`AddDbContext<IamDbContext>`) |

Rows 1–2 (Identity and OpenIddict stores) are validated by `NEvo.Iam.Identity`.

**Monitoring failure-audit writes.** A failure-audit write error is never silent:
- an `Error` log with the operation, `OperationId`, outcome, subject and correlation id;
- the counter `nevo.iam.audit.failure_write_errors` (meter `NEvo.Iam`);
- the health check `nevo-iam-audit` (registered by `AddNevoIam`) reports `Degraded` until a later failure-audit
  write succeeds.

Database-level protection of the append-only audit table is a host obligation.

## Limitations

- **Commit ownership.** The guard rejects a commit issued while an IAM execution scope is open, and a commit issued while
  the foundation's execution scope still shows the coordinator transaction as active (the engine is the only completer of
  a transaction it owns and detaches it first). A commit on a transaction opened directly on the coordinator (not by the
  engine) with no IAM scope open cannot be told from the coordinator's own commit and is not intercepted.
- **Fail-closed protocol DML (decision 90bf2fef).** Untagged bulk DML is rejected; no weaker source-and-table fallback
  exists. The protocol mechanism itself is evaluated in `identity-openiddict-server`.
- An IAM handler needs transactional messaging (an execution scope); without it the handler returns
  `IamTransactionRequiredException`.
- `TagWith` is not rendered for `ExecuteUpdate` by the SQLite provider, so tagged protocol `ExecuteUpdate`
  commands fail closed there (see "Guards").
- Relational verification uses SQLite file databases; SQL Server locking, RCSI and provider retry strategies are
  not verified (see `development.testing`).

## Related packages

- [`NEvo.Transactions`](NEvo.Transactions.md): the engine, `ITransactionalExecutor`, the execution scope tree and the lifecycle observer.
- [`NEvo.EntityFramework`](NEvo.EntityFramework.md): the transaction coordinator `IamDbContext` is registered with.
- [`NEvo.Authorization`](NEvo.Authorization.md): the authorization frame the actor is captured from.
- [`NEvo.Messaging.Cqrs`](NEvo.Messaging.Cqrs.md) and [`NEvo.Messaging.EntityFramework`](NEvo.Messaging.EntityFramework.md):
  IAM commands and the EF `ITransactionProvider` adapter.
- `NEvo.Iam.Identity` (Identity and OpenIddict stores on `IamDbContext`) and `NEvo.Iam.Web` (HTTP endpoints).

## Examples and tests

`tests/NEvo.Iam.Tests/` runs the full DI composition over a SQLite file database with test entities, test IAM
operations and test IAM handlers, and verifies durable state from a fresh scope:
- `PersistenceBoundaryTests`: registration, model composition, guard basics, the protocol permit and the
  `CommandSource` check;
- `StartupValidationTests`: rejected configurations 3–7;
- `OperationAuditTests`: success audit, completeness, flush at push and pop (T12, T13, T17, T27, T28);
- `FinalOutcomeTests`: retries, uncertain commits, nested, parallel and `RequiresNew` outcomes (T14, T15, T24, T25,
  T29, T31);
- `FailureAuditWriterTests`: audit-only mode, no recursion and failure-audit monitoring (T18);
- `BulkCommandGuardTests`: per-execution enforcement with a warm query cache (T21);
- `FoundationBoundaryTests`: one classification per root, observer failure, engine commit ownership, interactive
  `RequiresNew`, and the check that `NEvo.Iam` has no transaction mechanics of its own.
