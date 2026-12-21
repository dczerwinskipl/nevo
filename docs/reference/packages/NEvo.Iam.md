---
id: packages.nevo-iam
type: reference
title: NEvo.Iam
status: draft
dependencies:
  - NEvo.Authorization
  - NEvo.Messaging.Cqrs
  - NEvo.EntityFramework
summary: >
  Composable Identity and Access Management: the single IamDbContext persistence and transaction
  boundary, its execution-time guards, IAM operations with atomic success audit, and failure audit
  written from the owning boundary's final outcome.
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
- **Transaction ownership.** The NEvo coordinator owns every IAM transaction on `IamPersistence.StoreKey`. IAM
  handlers carry `[Transactional(StoreKey = IamPersistence.StoreKey)]`; interactive and hosted operations use
  `IIamOperations.RunAsync`, which joins the caller's coordinator transaction on that store or opens one.
- **IAM operations, the unit of audit.**
  - A *logical entry* is allocated before enforcement: handler stage 150 (`IamOperationEntryMiddleware`) for IAM
    handlers, or the first step of `RunAsync`. It holds a fresh `OperationId`, the parent operation, the actor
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

- `IamOperationOutcomeMiddleware` (message stage 350) pushes a message-boundary node of the outcome tree; the first
  one on an empty stack (or the outermost `RunAsync`) owns it. `IamAttemptMiddleware` (stage 410, inside
  `TransactionRetry`) starts a new attempt per execution; `IamAttemptTransactionMiddleware` (stage 510, inside the
  message transaction) stores the attempt's coordinator transaction. The tree's position flows through an
  `AsyncLocal` node stack, so parallel siblings, isolated `RequiresNew` boundaries and nested in-process messages
  attach to the right node.
- After the whole boundary completed (retries done, committed or rolled back) the owner builds the final view: the
  last attempt of every boundary is kept whole; in a superseded attempt, entries that ran in that attempt's
  boundary transaction or in no transaction are discarded, and entries of an independently finalized transaction
  (an isolated `RequiresNew` child) are kept. Each kept entry is classified once, rules in order:
  1. handler-inbox duplicate → none;
  2. the operation's own denial (`PermissionDeniedException`, `IdentityUnavailableException`) before any change →
     `Denied`;
  3. invoked, transaction `CommitOutcomeUncertain` (including cancellation during `COMMIT`) → `OutcomeUnknown`;
  4. invoked, own `Right`, `Committed` → none;
  5. `RolledBack` and the only error of the boundary is cancellation (before `COMMIT`) → none (debug log);
  6. invoked, `RolledBack`, own `Left` → `Failed` with its reason (`audit-write-failed`, `audit-missing`,
     `validation`, `transaction-guarantee`, `timeout`, …);
  7. invoked, own `Right`, `RolledBack` with an enclosing transaction → `Failed` (`rolled-back-with-enclosing`);
  8. any other failure (not invoked, or invoked without a transaction) → `Failed`.
- `IIamFailureAuditWriter.RecordAsync` writes each entry in a **new DI scope with a fresh `IamDbContext`** and its
  own coordinator transaction in **audit-only mode**: only added `Denied`/`Failed`/`OutcomeUnknown` audit records
  pass; anything else, any `ExecuteUpdate`/`ExecuteDelete` and raw SQL throw `IamTransactionGuaranteeException`. For
  `OutcomeUnknown` it first looks up a success record with the entry's `OperationId` and writes nothing when one
  exists. It opens no IAM operation, is never classified (no recursion), and is bounded by
  `IamOptions.FailureAuditTimeout`, not the caller's token. The caller always receives the original result.

### Guards

| Guard | What it enforces |
|---|---|
| `SavingChanges` | Security-managed changes need an active coordinator transaction on `"nevo-iam"` that this instance is enlisted in, and an open execution scope; otherwise `IamTransactionRequiredException` before any SQL. Audit records are append-only (`IamTransactionGuaranteeException` for a modified or deleted record). Read-only factory instances are never written. |
| `TransactionStarting` / `TransactionCommitting` | Only the coordinator begins and commits. A begin while the coordinator owns the transaction is refused (by EF itself, before interceptors run); a begin or commit issued from inside an open IAM execution scope throws `IamTransactionGuaranteeException`. |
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

References `NEvo.Authorization`, `NEvo.Messaging.Cqrs` and `NEvo.EntityFramework`, plus
`Microsoft.EntityFrameworkCore.Relational` and `Microsoft.Extensions.Diagnostics.HealthChecks`. It references no
database provider. NuGet audit is enabled. See `src/NEvo.Iam/NEvo.Iam.csproj`. No package references `NEvo.Iam`.

## Public surface

- `AddNevoIam(this IServiceCollection, IConfiguration, Action<IamBuilder>)`; `IamBuilder.UseDbContext(Action<DbContextOptionsBuilder>)`.
- `IamOptions` (section `Iam`): `ApplicationSource`, `BootstrapAdministratorSubject`, `BootstrapNonce`,
  `BootstrapGrants`, `AuditRetention`, `FailureAuditTimeout` (default 10 s).
- `IamPersistence.StoreKey` (`"nevo-iam"`), `IamDbContext`, `IIamModelContributor`.
- `IIamOperations.RunAsync`, `IamOperationContext` (`OperationId`, `ParentOperationId`, `Operation`).
- `IIamAuditWriter`, `IamAuditRecord`, `IamAuditOutcome`, `IIamFailureAuditWriter`, `IamFailureAuditEntry`, `SubjectRef`.
- `IamTransactionRequiredException`, `IamTransactionGuaranteeException`, `IamAuditMissingException`,
  `IamPersistenceConfigurationException`.

Entities, stores, guards, the outcome tree and the middlewares are internal. See `src/NEvo.Iam/`.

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

- The commit-ownership guard distinguishes the coordinator's commit by position: the coordinator commits only after
  the operation's execution scope has been popped. A commit issued while a coordinator transaction is active but no
  IAM execution scope is open (for example from a non-IAM handler sharing the message transaction) is not
  intercepted. Inside an IAM operation, every independent begin or commit is rejected.
- `TagWith` is not rendered for `ExecuteUpdate` by the SQLite provider, so tagged protocol `ExecuteUpdate`
  commands fail closed there (see "Guards").
- Relational verification uses SQLite file databases; SQL Server locking, RCSI and provider retry strategies are
  not verified (see `development.testing`).

## Related packages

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
- `BulkCommandGuardTests`: per-execution enforcement with a warm query cache (T21).
