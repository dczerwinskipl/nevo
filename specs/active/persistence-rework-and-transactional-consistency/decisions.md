# Decisions

## Context

This document records the authoritative architectural decisions made at `architecture-gate` (and refined by `reviews/persistence-review-feedback.md`) for **Persistence Rework and Transactional Consistency** (`spec.persistence-rework-and-transactional-consistency`).

All downstream artifacts (`architecture.md`, `api-draft.md`, task breakdown, implementation, and documentation updates) are governed by the decisions below. Where the earlier pre-gate `solution-options.md` Model C sketch differed on specific details (for example, direct SPI implementation in `NEvo.EntityFramework`, a `None` propagation mode, `JoinIfActive` naming, overstated read-your-own-writes claims, or unverified `DisableRetry` removal claims), this document supersedes those details in accordance with the owner's review feedback.

## Options considered

Three genuinely distinct architectural models were evaluated in `solution-options.md`:

- **Model A — Policy-Driven Ambient `TransactionScope` Pipeline:** Rejected. Implicit ambient enlistment introduces MSDTC promotion hazards on multi-connection modular monoliths and non-Windows hosts, breaks EF Core retrying execution strategies (forcing `DisableRetry = true`), blocks synchronously on `Dispose()`, cannot fail fast proactively before non-enlisting stores run, and cannot be integration-tested with SQLite.
- **Model B — Single-`DbContext` EF Core Unit of Work:** Rejected. Requiring a single application-wide `DbContext` conflicts with NEvo's modular-monolith architecture where each module owns its own persistence model, entity configurations, and migrations (`docs/development/transaction-model.md`). It also couples messaging transaction orchestration directly to EF Core.
- **Model C — Policy-Driven Local Transaction Boundary with Shared-Connection EF Core Coordination:** **Approved** (subject to the explicit constraints and refinements recorded below).

## Approved decision & basis

### D1 — Approved architectural model (Model C)

Adopt **Model C**: policy-driven local transaction boundary orchestration in `NEvo.Messaging`, reusable EF Core local transaction coordination in `NEvo.EntityFramework`, and an integration adapter plus provider-agnostic inbox/outbox in `NEvo.Messaging.EntityFramework`.

**Decision basis:** Model C preserves NEvo's modular-monolith design (independent module `DbContext`s, configurations, and migrations), opt-in modularity, and provider-independent messaging without introducing distributed transactions, generic repositories, or speculative persistence abstractions.

### D2 — Package boundaries & dependency direction

Reconciling the contradiction identified in `reviews/persistence-review-feedback.md` §3:

- **`NEvo.Core`** remains free of NEvo project dependencies (only adding optional `Order` support to `MiddlewareConfig<TInput, TResult>` for deterministic pipeline staging).
- **`NEvo.Messaging`** owns message transaction policies, propagation semantics, execution orchestration, stage-ordered middleware, isolated scope execution, and the **minimal local transaction boundary SPI** (`ITransactionProvider`, `ITransactionBoundary`, `ITransactionContext`). It remains **100% independent of Entity Framework**.
- **`NEvo.Messaging.Cqrs`** integrates `Command` and `Query<TResult>` policy defaults with `NEvo.Messaging` and remains **100% independent of Entity Framework**.
- **`NEvo.EntityFramework`** remains **100% independent of messaging** (depends only on `NEvo.Core`) and owns reusable EF-specific persistence primitives: `IDbContext` (moved from `NEvo.Messaging.EntityFramework`), `IEfTransactionCoordinator`, `IEfTransaction`, `IEfConnectionScope`, `DbContext` enlistment, persistence checkpoints, EF `IExecutionStrategy` suspension/compatibility, and the minimal `MigrationBackgroundService<TDbContext>`.
- **`NEvo.Messaging.EntityFramework`** adds a downward `ProjectReference` to **`NEvo.EntityFramework`** (alongside its existing reference to `NEvo.Messaging`), removes its `Microsoft.EntityFrameworkCore.SqlServer` dependency in favor of `Microsoft.EntityFrameworkCore.Relational`, provides the thin **adapter** (`EfMessagingTransactionProvider`) bridging `NEvo.Messaging`'s SPI to `NEvo.EntityFramework`'s coordinator, and provides provider-agnostic `EntityFrameworkMessageInbox` and `EntityFrameworkMessageOutbox`.
- **No new abstractions package** is introduced.
- Accepting `Microsoft.Extensions.Hosting.Abstractions` as a lightweight transitive reference from `NEvo.EntityFramework` (via `MigrationBackgroundService`) is approved; migration infrastructure is kept minimal and not split out.

### D3 — Separation of five independent concerns

The architecture and public API keep five concerns explicitly separate:

1. **Transaction boundary ownership** (who opens, checkpoints, commits, or rolls back the local transaction).
2. **Transaction propagation** (`Required`, `Supports`, `RequiresNew`, `Suppress`).
3. **Persistence & `SaveChangesAsync` ownership** (explicit handler flushes vs. automatic pre-nested-dispatch and pre-commit checkpoints — never conflated with `CommitAsync`).
4. **Message execution strategy & parallelism** (`Sequential` vs. `Parallel` event fan-out is configured explicitly; transactions and inbox middleware must never silently force single-threaded execution via `ForceSingleThread()`).
5. **Retry & resilience policies** (EF Core execution strategy compatibility for non-retrying transactions vs. explicitly opt-in full-transaction retries with fresh DI scopes).

### D4 — Transaction propagation modes & default policies

- **Supported propagation modes (exact set of 4):** `Required`, `Supports`, `RequiresNew`, `Suppress`. Redundant modes (`None`, separate `JoinIfActive`) are not exposed.
- **Configurable defaults when transactional processing is enabled:**
  - `Command`: `Required`
  - `Query<TResult>`: `Supports` (participates in an active outer transaction; creates no transaction when standalone)
  - Sequential `Event`: `Required`
  - Parallel `Event` handlers: independent execution without a shared transaction (`Suppress` by default, configurable to `RequiresNew` for independent per-handler transactions; requesting shared-transaction participation in parallel fan-out fails fast)
- **Sequential event handler baseline (R7.5):** `DefaultSequentialEventPropagation` applies only at the event's message boundary. A sequential handler's baseline is `Supports` relative to the boundary the event resolved: the handler joins the transaction the event left active, and runs non-transactionally when the event resolved to `Suppress`, or to `Supports` without a transaction. Handler DI rules and handler `[Transactional]` still override it.
- **Retry mode resolution (R7.2):** `TransactionRetryMode.Default` means "not specified" at every precedence level (contributor policy, DI rule, attribute), so `ResolvedTransactionPolicy.RetryMode` defaults to `Default`. The highest-precedence explicit value (`Enabled` or `Disabled`) wins. Only if none is explicit does `TransactionalMessagingOptions.DefaultRetryMode` apply. The policy returned by the resolver always carries `Enabled` or `Disabled`.
- Messaging without `AddTransactionalMessaging()` and without `[Transactional]` requirements continues to work with zero transaction provider and zero EF Core dependency.
- Explicitly requesting a transaction (`Required` / `RequiresNew`) when no `ITransactionProvider` is configured fails fast with `TransactionConfigurationException` rather than silently running non-transactionally.

### D5 — Persistence checkpoints & read-your-own-writes limits

- Automatic persistence checkpoints run ONLY inside an active managed transaction at two points:
  1. **Before a nested synchronous dispatch that participates in the same transaction** (`Required` / `Supports` joining the active transaction). No pre-dispatch flush runs when the downstream operation uses `RequiresNew` or `Suppress`.
  2. **Before committing the transaction** (flushing any remaining dirty enlisted `DbContext`s).
- Checkpoints inspect `ChangeTracker.HasChanges()` and skip clean contexts to avoid redundant database round-trips.
- Consumers retain full ability to call `SaveChangesAsync()` explicitly inside a managed transaction (flushes inside the open `DbTransaction` without committing).
- Outside a managed transaction, the framework performs **no** implicit `SaveChangesAsync` on consumer `DbContext`s.
- **Explicit read-your-own-writes guarantee limit:** Checkpoints make flushed writes visible to subsequent database reads participating in the same transaction. NEvo does **not** synchronize `ChangeTracker` instances across multiple `DbContext`s, refresh stale tracked entities, synchronize detached objects, or make unflushed changes visible to direct mid-handler SQL queries.

### D6 — Strict `AbortOnly` nested failure semantics

- Any failure in an operation participating in a shared transaction (`Required` or `Supports`), or in any persistence checkpoint / inbox / outbox write within that transaction, irreversibly marks the shared transaction **`RollbackOnly`** (`AbortOnly`).
- Even if an outer handler catches or handles the nested `Left` and returns `Right`, the transaction coordinator refuses to commit, rolls back the shared transaction, and returns `Left(TransactionAbortedException)`.
- In `SequentialEventProcessingStrategy`, once an active shared transaction becomes `RollbackOnly`, subsequent handlers are short-circuited to avoid unnecessary work against a doomed transaction.
- Independent `RequiresNew` and `Suppress` operations do **not** automatically mark an unrelated outer transaction as `RollbackOnly` (their `Left` still flows through normal error propagation to the caller).
- **Isolated sequential event handlers (R7.1, owner-approved 2026-12-11):** This applies to a sequential event handler that runs in an isolated handler boundary (`RequiresNew`, or `Suppress`).
  - Its failure is wrapped in the public `IsolatedHandlerException` and still makes the event return `Left`.
  - **Isolated-only failure:** if every failure of an event is an `IsolatedHandlerException`, the event's join into an active shared transaction does **not** mark that transaction `RollbackOnly`. The publisher decides whether to fail.
  - **Mixed failure:** if any failure belongs to the shared path (a handler that joined the transaction, handler-level inbox on the shared path, a checkpoint, inbox or outbox write, or cancellation), the shared transaction is marked `RollbackOnly` as above.
  - Siblings are not short-circuited by an isolated failure, because the shared transaction is not doomed.
  - **Event owns its transaction:** when the sequential event is itself the root transaction owner (no outer transaction), the normal owner rule applies. An isolated-only failure still yields `Left`, so the event's shared transaction rolls back (owner-approved).
- **Public savepoints are deferred** (EF Core's own internal savepoint usage is unaffected).

### D7 — Scope isolation for parallel events, `RequiresNew`, `Suppress`, and retries

- Parallel event handlers, `RequiresNew` boundaries, `Suppress` boundaries (when an outer transaction is active), and each attempt of a full-transaction retry execute in an **isolated DI scope** (`IServiceScopeFactory.CreateAsyncScope()`) with a **cloned child `IMessageContext`** (new `MessageContextHeaders` dictionary preserving `CorrelationId`/`CausationId`/headers, safe ambient features preserved, parent transaction excluded).
- Parallel handler isolation covers the **entire** handler execution pipeline (handler middleware, handler-level inbox, `DbContext`s, scoped dependencies, and mutable message context).
- Sequential nested handlers participating in the same transaction reuse the existing DI scope and enlisted resources without creating unnecessary scopes.

### D8 — Explicit guarantee limits & fail-fast enforcement

- **Guarantee:** NEvo guarantees atomicity **only** for compatible resources explicitly enlisted in the same managed local transaction (e.g., 1..N EF `DbContext`s sharing one `DbConnection`/`DbTransaction`, including domain writes, inbox, and in-band outbox).
- **Non-guarantee:** NEvo does not guarantee atomicity for arbitrary side effects (independent unregistered databases, outbound HTTP calls, external brokers, non-enlisted stores).
- **Fail-fast:** Known incompatible participants (mismatched `DbConnection`/store, parallel + shared-transaction conflict, missing `ITransactionProvider`, contradictory `[Transactional]` overrides (R7.4: on a single-handler `Command` / `Query<TResult>`, message and handler attributes conflict only when both set an explicit, different value. An unspecified `IsolationLevel` / `StoreKey` / `Retry` takes the other side's explicit value. `Propagation` is always explicit, because the constructor default `Required` counts as set), isolation-level mismatch when joining an active transaction, misordered inbox outside transaction) fail explicitly with typed exceptions via `Either.Left`.

### D9 — EF Core `IExecutionStrategy` compatibility, explicit opt-in retries, and uncertain commit outcomes

- **Non-retrying transactions (default):** When a participating EF `DbContext` uses a retrying `IExecutionStrategy` (e.g., Aspire SQL Server default), `IEfTransactionCoordinator` executes the single transaction attempt inside `IExecutionStrategy.ExecuteAsync(...)` with non-throwing `Either` capture so `ExecutionStrategy.Suspended` is enabled (no `DisableRetry = true` required) while guaranteeing **strictly one execution attempt**.
- **Full transaction retries (explicit opt-in only):** Opt-in via policy/attribute (`TransactionRetryMode.Enabled`). Only the root transaction owner executes the retry loop, creating a **fresh DI scope, `DbConnection`, `DbTransaction`, `DbContext`s, and child `IMessageContext`** per attempt, retrying only confirmed-rolled-back transient infrastructure failures (never business errors, cancellation, guarantee/configuration errors, or uncertain commit outcomes).
- **Commit outcome classification:** Explicitly distinguish `Committed` (confirmed), `RolledBack` (confirmed), and `CommitOutcomeUncertain` (`TransactionCommitOutcomeUncertainException` when an error/cancellation occurs after `CommitAsync` has been submitted; never blindly replayed).
- **`PollyPolicyMessageProcessingMiddleware` guard:** Handler-level Polly policies must not retry once an active transaction is `RollbackOnly`.

### D10 — Error & cancellation conventions, inbox/outbox alignment, and NuGet versions

- Preserve NEvo's existing **`Either<Exception, T>`** convention throughout (including returning `Left(OperationCanceledException)` on cancellation); rollback cleanup always executes with `CancellationToken.None`.
- Align `IMessageInbox` and `IMessageOutbox` to async-first, `CancellationToken`-accepting, `Either<Exception, T>`-returning contracts; implement full `MessageContextHeaders` JSON serialization/deserialization in `EntityFrameworkMessageOutbox` and fix `.OrderBy` chaining; provide `TryAdd*`-based `AddEntityFrameworkInbox<TDbContext>()` and `AddEntityFrameworkOutbox<TDbContext>()`.
- **NuGet alignment (`Directory.Packages.props`):**
  - Upgrade `Aspire.Microsoft.EntityFrameworkCore.SqlServer` from `8.0.1` to `9.0.0`.
  - Add `Microsoft.EntityFrameworkCore.Sqlite` `9.0.0` strictly for automated relational tests.
  - Remove `Microsoft.EntityFrameworkCore.SqlServer` from `NEvo.Messaging.EntityFramework`.
  - Keep production EF schemas (`OutboxMessage.Order` value generation, `"nEvo"` schema) intact; confine SQLite test nuances strictly to test fixtures.

### D11 — Clarifications from implementation feedback (R7, owner-approved 2026-12-11)

| Item | Decision | Recorded in |
|---|---|---|
| R7.1 isolated handler failures | Do not doom a joined shared transaction. Public `IsolatedHandlerException` wrapper. A root event still rolls back on `Left`. | D6 |
| R7.2 retry resolution | `ResolvedTransactionPolicy.RetryMode` defaults to `Default`, and an explicit `Disabled` overrides `DefaultRetryMode`. | D4 |
| R7.3 `TransactionExecutionContext` | `internal`. Consumers use `GetTransactionContext()` / `ITransactionContext`. | this table |
| R7.4 attribute conflicts | Only two explicit, different values conflict. | D8 |
| R7.5 sequential handler baseline | `Supports` relative to the event's resolved boundary. | D4 |

## Accepted trade-offs & deferred decisions

| Item | Accepted trade-off / deferral |
|---|---|
| **Public nested savepoints** | Deferred. Strict `AbortOnly` avoids change-tracker and in-memory domain state corruption; can be added later without breaking the SPI. |
| **Multi-database / cross-store atomicity (2PC / MSDTC)** | Explicitly out of scope. Consumers crossing database or store boundaries use `RequiresNew`, Outbox async messaging, or future orchestration/compensation. |
| **Generic repository / ORM-independent UoW** | Explicitly rejected. Consumers work directly with EF Core `DbContext`s. |
| **Multi-`DbContext` Aspire pooling** | Single-`DbContext` services work directly with Aspire's `AddSqlServerDbContext<T>` (pooled or unpooled). Multi-`DbContext` shared-connection services use `AddEntityFrameworkSharedConnection` + `AddTransactionalDbContext<T>` (scoped `DbContext` bound to a shared `DbConnection`) because EF Core prohibits sharing one external `DbConnection` across pooled `DbContext` instances of different types. |
| **Outbox concurrency locking, partitioning & background publisher** | Deferred to a dedicated follow-up specification. |
| **Container-based SQL Server CI/CD tests** | Deferred to a dedicated follow-up specification. SQLite tests prove relational transaction/checkpoint/rollback/multi-`DbContext` mechanics without containers; SQL Server-specific locking, RCSI, identity generation, and retry behavior remain explicitly documented as unverified by automated tests in this change. |
| **Experimental modules (`NEvo.Ddd.EventSourcing`, `NEvo.Orchestrating.EntityFramework`)** | No persistence implementation in this spec; forward compatibility is preserved via clean package boundaries and minimal contracts. |
| **Production migration deployment strategy** | Deferred; `MigrationBackgroundService<TDbContext>` remains minimal (forwarding `stoppingToken` cleanly). |

## Consequences

- **Breaking changes (approved in principle in `overview.md`):**
  - `TransactionScopeMessageProcessingMiddleware` and `ThreadingOptions.ForceSingleThread()` are removed/replaced by stage-ordered `TransactionMessageProcessingMiddleware`, `TransactionHandlerMiddleware`, `TransactionRetryMessageProcessingMiddleware`, and explicit `EventExecutionMode`.
  - `IDbContext` moves from `NEvo.Messaging.EntityFramework` to `NEvo.EntityFramework` (and exposes `Database` and `ChangeTracker`).
  - `IMessageInbox` and `IMessageOutbox` signatures become async-first with `CancellationToken` and `Either<Exception, T>`.
  - `InboxEntityTypeConfiguration` and `OutboxEntityTypeConfiguration` drop SQL Server-specific `.IsClustered(...)` calls; `OutboxMessage.Headers` removes its `1024`-character cap; `ModelBuilderExtensions.cs`'s misnamed static class `ServiceCollectionExtensions` is renamed to `ModelBuilderExtensions`.
  - `IMessageContextAccessor` fixes its `AsyncLocal` scoping bug (`BeginScope`) so child scopes never clear parent contexts.
  - `examples/ExampleApp/` and authoritative `docs/` must be updated alongside implementation.
