# Architecture

This document defines the concrete .NET 9 architecture for **Model C: Policy-Driven Local Transaction Boundary with Shared-Connection EF Core Coordination**, governed by `decisions.md`.

---

## Chosen structure

The architecture separates five independent concerns across four existing packages (no new package is created):

1. **Transaction boundary ownership (`NEvo.Messaging` + `NEvo.EntityFramework` via adapter in `NEvo.Messaging.EntityFramework`):**
   - `NEvo.Messaging` orchestrates policy evaluation, scope boundaries, and the minimal local-transaction lifecycle SPI (`ITransactionProvider`, `ITransactionBoundary`, `ITransactionContext`). `ITransactionProvider.ExecuteInTransactionAsync` lexically owns commit, rollback, and disposal, while `ITransactionBoundary` exposes only inspection, `MarkRollbackOnly`, and `CheckpointAsync` so nested participants cannot prematurely commit, roll back, or dispose an outer transaction.
   - `NEvo.EntityFramework` owns reusable EF Core local transaction coordination (`IEfTransactionCoordinator`, `IEfTransaction`, `IEfConnectionScope`), `DbContext` enlistment, persistence checkpoints, and EF `IExecutionStrategy` compatibility — with **zero messaging dependency**, so future modules (e.g., `NEvo.Orchestrating.EntityFramework`) or direct consumers can reuse it directly.
   - `NEvo.Messaging.EntityFramework` bridges the two via a thin adapter (`EfMessagingTransactionProvider`) and provides provider-agnostic `EntityFrameworkMessageInbox` and `EntityFrameworkMessageOutbox`.
2. **Transaction propagation (`NEvo.Messaging` + `NEvo.Messaging.Cqrs`):**
   - Exactly four modes: `Required`, `Supports`, `RequiresNew`, `Suppress`.
   - Configurable category defaults (`Command` -> `Required`, `Query<TResult>` -> `Supports`, Sequential `Event` -> `Required`, Parallel `Event` handlers -> `Suppress`, overridable to `RequiresNew`), message/handler rules, and `[Transactional]` overrides with deterministic precedence and contradiction detection.
3. **Persistence & `SaveChangesAsync` ownership (`NEvo.EntityFramework`):**
   - `SaveChangesAsync` (flush tracked changes to DB inside open transaction), `CommitAsync` (commit local transaction), and `RollbackAsync` (roll back local transaction) remain strictly distinct.
   - Consumers continue to use EF Core `DbContext` directly (no generic repository or ORM-independent UoW) and may call `SaveChangesAsync()` explicitly whenever needed.
   - Automatic persistence checkpoints run only inside active managed transactions at pre-nested-dispatch (for same-transaction participants) and pre-commit.
4. **Message execution strategy & parallelism (`NEvo.Messaging`):**
   - Sequential vs. Parallel event fan-out is configured explicitly (`EventExecutionMode`), never silently overridden by transaction or inbox middleware (`ThreadingOptions.ForceSingleThread()` is removed).
   - Parallel handlers always execute in completely isolated DI scopes with isolated child `IMessageContext` instances.
5. **Retry & resilience policies (`NEvo.Messaging` + `NEvo.EntityFramework`):**
   - Non-retrying transactions work seamlessly even when EF Core has a retrying `IExecutionStrategy` (e.g., Aspire SQL Server default) by executing the single attempt under `IExecutionStrategy.ExecuteAsync(...)` with non-throwing `Either` capture.
   - Full-transaction retry is strictly opt-in, owned only by the root transaction boundary, executes each attempt in a fresh DI scope, and refuses to retry business errors, cancellation, guarantee/configuration errors, or uncertain commit outcomes.

```mermaid
flowchart TB
    subgraph Core["NEvo.Core (no NEvo deps)"]
        MW["MiddlewareHandler + ordered MiddlewareConfig"]
        Either["Either&lt;Exception, T&gt;, Check"]
    end

    subgraph Msg["NEvo.Messaging (zero EF deps)"]
        Pol["Policy Resolver & [Transactional]"]
        Stage["Stage-Ordered Pipeline & Scope Isolation"]
        SPI["Minimal Local Tx SPI\n(ITransactionProvider / ITransactionBoundary)"]
        IOAbs["Async IMessageInbox & IMessageOutbox"]
    end

    subgraph Cqrs["NEvo.Messaging.Cqrs (zero EF deps)"]
        CqrsPol["Command (Required) & Query (Supports)\nPolicy Contributors"]
    end

    subgraph EF["NEvo.EntityFramework (zero Messaging deps)"]
        IDb["IDbContext"]
        Coord["IEfTransactionCoordinator & IEfTransaction"]
        Conn["IEfConnectionScope (Shared DbConnection)"]
        Chk["Checkpoints & IExecutionStrategy Suspension"]
        Mig["MigrationBackgroundService (minimal)"]
    end

    subgraph MsgEF["NEvo.Messaging.EntityFramework (Relational)"]
        Adapter["EfMessagingTransactionProvider (Adapter)"]
        EFIO["EntityFrameworkMessageInbox & Outbox"]
        Cfg["Provider-Agnostic EF Configurations"]
    end

    Msg --> Core
    Cqrs --> Msg
    EF --> Core
    MsgEF --> Msg
    MsgEF --> EF
    Adapter -.implements.-> SPI
    Adapter --> Coord
    EFIO -.implements.-> IOAbs
    EFIO --> Coord
```

---

## Package boundaries & dependencies

### Project reference DAG (strictly downward-only)

| Package | Project references | Key external NuGet changes |
|---|---|---|
| `NEvo.Core` | *(none)* | None |
| `NEvo.EntityFramework` | `NEvo.Core` | Keeps `Microsoft.EntityFrameworkCore`, `Microsoft.EntityFrameworkCore.Relational`, `Microsoft.Extensions.Hosting.Abstractions`, `Polly` |
| `NEvo.Messaging` | `NEvo.Core` | **Zero EF Core references** (preserves opt-in modularity) |
| `NEvo.Messaging.Cqrs` | `NEvo.Messaging` | **Zero EF Core references** |
| `NEvo.Messaging.EntityFramework` | `NEvo.Messaging`, **`NEvo.EntityFramework`** *(new approved downward edge)* | **Removes** `Microsoft.EntityFrameworkCore.SqlServer`; relies on `Microsoft.EntityFrameworkCore.Relational` |
| `tests/*.Tests` (new EF relational tests) | Target `src/*` projects | Adds `Microsoft.EntityFrameworkCore.Sqlite` (`9.0.0`) **strictly in test projects** |

### Central package version alignment (`Directory.Packages.props`)

- `Aspire.Microsoft.EntityFrameworkCore.SqlServer`: `8.0.1` -> **`9.0.0`** (aligned with EF Core `9.0.0` and Aspire Hosting `9.0.0`).
- `Microsoft.EntityFrameworkCore.Sqlite`: added at **`9.0.0`** (test projects only).
- `Microsoft.EntityFrameworkCore.SqlServer`: remains in `Directory.Packages.props` for consumers/examples (`examples/ExampleApp/`), never referenced by `NEvo.EntityFramework` or `NEvo.Messaging.EntityFramework`.

### Coupling invariants

- **Structural:** `NEvo.Messaging` and `NEvo.Messaging.Cqrs` compile and operate with zero EF Core references. `NEvo.EntityFramework` compiles and operates with zero messaging references.
- **Data/contract:** Modules continue to own their own `DbContext` subclasses, entity configurations, and migrations. Inbox/outbox tables remain opt-in via `IInboxDbContext`, `IOutboxDbContext`, `ApplyInboxConfiguration()`, and `ApplyOutboxConfiguration()`.
- **No speculative abstractions:** No generic `IRepository<T>`, no generic ORM-agnostic query layer, no 2PC/distributed coordinator, and no storage abstractions for unimplemented backends.

---

## Runtime flow & invariants

### 1. Deterministic pipeline stages & startup/runtime validation

`NEvo.Core.MiddlewareConfig<TInput, TResult>` adds an optional `int Order = 0` property. `MiddlewareHandler<TInput, TResult>` stably sorts middleware configs by `Order` ascending (preserving registration order for equal values) before composing the chain.

#### Message-level stages (`MessageProcessingStage`)

| Stage | Order | Built-in middleware | Responsibility |
|---|---|---|---|
| `Context` | `100` | `CorrelationIdMessageProcessingMiddleware` (100), `CausationIdMessageProcessingMiddleware` (110) | Populate correlation/causation headers |
| `Observability` | `200` | `LoggingMessageProcessingMiddleware` (200), `TelemetryMessageProcessingMiddleware` (210) | Structured logging & Activity span |
| `Authorization` | `300` | `UserContextMiddleware` (300) | Populate user context feature |
| `TransactionRetry` | `400` | `TransactionRetryMessageProcessingMiddleware` (400) | Outermost opt-in full-transaction retry loop (spawns fresh DI scope per attempt) |
| `Transaction` | `500` | `TransactionMessageProcessingMiddleware` (500) | Policy resolution, conflict checks, `RequiresNew`/`Suppress` scope isolation, pre-nested-dispatch checkpoint, local tx lifecycle |
| `Inbox` | `600` | `InboxMessageProcessingMiddleware` (600) | Message-level idempotency (strictly inside transaction boundary; skipped for `Query<TResult>` and parallel events per `InboxOptions`) |
| `Custom` | `700` | Consumer-registered middleware (default order) | Custom cross-cutting logic |

#### Handler-level stages (`MessageProcessingHandlerStage`)

| Stage | Order | Built-in middleware | Responsibility |
|---|---|---|---|
| `Observability` | `100` | `TelemetryMessageProcessingMiddleware` (100) | Per-handler Activity span |
| `Authorization` | `200` | `ValidatePermissionMiddleware` (200) | Per-handler permission check |
| `Transaction` | `300` | `TransactionHandlerMiddleware` (300) | Per-handler `[Transactional]` overrides (`RequiresNew`/`Suppress` on sequential events; independent per-handler tx on parallel events) |
| `Inbox` | `400` | `InboxMessageProcessingMiddleware` (400) | Handler-level idempotency (strictly inside handler's transaction) |
| `Resilience` | `500` | `PollyPolicyMessageProcessingMiddleware` (500) | Handler-level Polly policy (pass-through / never retries when `GetTransactionContext().IsActive == true`; innermost `MessageHandlerAdapter` also marks `RollbackOnly` immediately on handler `Left`/throw) |
| `Custom` | `600` | Consumer-registered handler middleware (default order) | Custom per-handler logic |

#### Fail-fast pipeline & configuration guards

1. **Registration-order independence:** Because `Transaction` (500) always orders before `Inbox` (600), calling `AddInbox()` before `AddTransactionalMessaging()` still executes Inbox inside the transaction.
2. **Manual misordering guard:** `InboxOptions.RequireTransaction` (default `true`) enforces **pipeline ordering**: if a consumer explicitly assigns a custom order placing `InboxMessageProcessingMiddleware` outside `TransactionMessageProcessingMiddleware` while transactional messaging is registered, pipeline validation fails fast with `TransactionConfigurationException`. It does **not** block messages or handlers whose policy explicitly resolves to `Suppress` (or standalone `Supports` without an active transaction), which execute non-transactionally with best-effort inbox deduplication.
3. **Missing transaction provider guard:** If resolved policy requires a transaction (`Required` or `RequiresNew`) and no `ITransactionProvider` is registered in DI, execution fails fast with `Left(TransactionConfigurationException)`.
4. **Unwired `[Transactional]` guard:** Even if `AddTransactionalMessaging()` was omitted, `MessageProcessor` checks a cached per-type metadata lookup; if a message or handler declares `[Transactional(Required)]` or `[Transactional(RequiresNew)]` without transactional messaging registered, it fails fast with `Left(TransactionConfigurationException)` rather than silently ignoring the attribute.

---

### 2. Policy resolution, precedence & contradiction detection

#### Resolution chains (lowest to highest precedence)

1. **Message-boundary resolution** (evaluated by `TransactionMessageProcessingMiddleware`, stage 500):
   1. **Category / global defaults** (`TransactionalMessagingOptions` + `IMessageTransactionPolicyContributor` instances registered via `TryAddEnumerable` by `NEvo.Messaging.Cqrs`'s `AddCommands()` and `AddQueries()`, reading optional `CqrsTransactionPolicyOptions` attached to `TransactionalMessagingOptions` via `GetOrAddExtension<CqrsTransactionPolicyOptions>()` / `ConfigureCqrs(...)`):
      - `Command` -> `Required`
      - `Query<TResult>` (via marker interface `IQuery : IMessage`) -> `Supports`
      - Sequential `Event` -> `Required`
      - Parallel `Event` (message-level boundary) -> `Suppress` (does **not** join an active outer transaction, does **not** open a shared transaction, and triggers **no** pre-nested-dispatch checkpoint on an active outer transaction; per-handler boundaries are resolved independently at handler stage 300)
      - Other `IMessage` -> `DefaultMessagePropagation` (`Supports`)
   2. **Message DI rule** (`options.ForMessage<TMessage>(...)`).
   3. **Message-level `[Transactional]` attribute** on the message type.
   4. *(Single-handler `Command` / `Query<TResult>` only)*: also evaluates the single handler's DI rule (`options.ForHandler<THandler>(...)`) and handler-level `[Transactional]` attribute (contradicting message-level and handler-level `[Transactional]` attributes fail fast).

2. **Handler-boundary resolution** (evaluated by `TransactionHandlerMiddleware`, handler stage 300, for multi-handler `Event` handlers):
   1. **Inherited / execution-mode baseline:**
      - Sequential `Event` handler -> **`Supports` relative to the event's resolved boundary** (R7.5). The handler joins the transaction the event left active (an outer transaction it joined, or one it opened with `Required` / `RequiresNew`). It runs non-transactionally when the event resolved to `Suppress`, or to `Supports` without an active transaction. `DefaultSequentialEventPropagation` applies **only** at the message boundary (stage 500), never as the handler baseline. `TransactionPolicyResolver.ResolveHandlerPolicy` therefore uses `Supports` as the sequential baseline. Because stage 300 runs inside the event's boundary, `Supports` + `activeTransaction` reproduces the event-level result without passing the event policy down.
      - Parallel `Event` handler -> `DefaultParallelEventHandlerPropagation` (`Suppress`, configurable to `RequiresNew`).
   2. **Handler DI rule** (`options.ForHandler<THandler>(...)`).
   3. **Handler-level `[Transactional]` attribute** on the handler class (or `HandleAsync` method).

#### Retry mode resolution (R7.2)

`TransactionRetryMode.Default` means "not specified" at every level: `IMessageTransactionPolicyContributor` policies (`ResolvedTransactionPolicy.RetryMode` defaults to `Default`), `ForMessage` / `ForHandler` rules, and `[Transactional(Retry = ...)]`. The highest-precedence **explicit** value (`Enabled` or `Disabled`) wins, so a contributor's explicit `Disabled` overrides `DefaultRetryMode = Enabled`. Only when every level is `Default` does `TransactionalMessagingOptions.DefaultRetryMode` apply. The policy that `TransactionPolicyResolver` returns always carries `Enabled` or `Disabled`, never `Default`.

#### Fail-fast contradiction rules

| Condition | Result |
|---|---|
| Single-handler message (`Command` / `Query<TResult>`) has **both** message-level and handler-level `[Transactional]` attributes with two **explicit, different** values for `Propagation`, `IsolationLevel`, `StoreKey`, or `Retry` (R7.4). An unspecified value does not conflict: `IsolationLevel.Unspecified`, `StoreKey = null` or `Retry = Default` on one side takes the other side's explicit value. `Propagation` always counts as explicit, because the constructor default is `Required`. | Fail fast: `Left(TransactionConfigurationException)` naming the conflicting properties |
| Single-handler message: message `[Transactional(IsolationLevel = Serializable)]` + handler `[Transactional(StoreKey = "A")]`, both `Required` | **Valid:** merged to `Required`, `Serializable`, `StoreKey = "A"` |
| An `IEventHandler<TEvent>` (sequential or parallel) declares `Retry = TransactionRetryMode.Enabled` | Fail fast: `Left(TransactionConfigurationException)` (full-transaction retry is owned at message-level stage 400 only) |
| Parallel `Event` declares event-level `Required` or `Supports`, OR a parallel handler declares `Required` or `Supports` | Fail fast: `Left(TransactionGuaranteeException)` (only `Suppress` and `RequiresNew` are valid for parallel event handlers) |
| Nested operation joining an active transaction (`Required` / `Supports`) specifies an explicit `IsolationLevel` different from the active transaction's `IsolationLevel` | Fail fast: `Left(TransactionGuaranteeException)` (`null` / `IsolationLevel.Unspecified` inherits active transaction's isolation level) |
| Nested operation joining an active transaction (`Required` / `Supports`) specifies a `StoreKey` different from the active transaction's `StoreKey` | Fail fast: `Left(TransactionGuaranteeException)` |
| Sequential `Event` has event-level `Required` while one specific handler declares `[Transactional(RequiresNew)]` or `[Transactional(Suppress)]` | **Valid:** that handler runs in its own isolated scope/boundary while sibling handlers participate in the shared sequential transaction. Its failure does not doom the shared transaction (§8, "Isolated handler failures"). |
| Sequential `Event` resolved to `Suppress` (event-level attribute or rule), handlers without explicit policy | **Valid:** handlers run non-transactionally (R7.5 baseline `Supports`, no active transaction) |

---

### 3. Scoped `IMessageContext` isolation & `MessageContextAccessor` fix

#### Existing concurrency defect fixed

In the current `src/NEvo.Messaging/Context/MessageContextAccessor.cs`, setting `MessageContext` mutates `holder.Context = null` on the existing `MessageContextHolder`. Under `Task.WhenAll` (parallel event handlers), child tasks share the parent's `MessageContextHolder` reference via `ExecutionContext`, so assigning a child context in one parallel task wipes out the parent's and all siblings' `IMessageContext`.

#### Fixed design

`IMessageContextAccessor` adds a scoped binding method:

```csharp
IDisposable BeginScope(IMessageContext context);
```

- `BeginScope` pushes a **new** `MessageContextHolder { Context = context }` onto the current `AsyncLocal` without mutating any parent holder, and restores the previous holder reference on `Dispose()`.
- `IMessageContext.CreateChildContext(IServiceProvider scopedServiceProvider)` (or `IMessageContextFactory`) creates an isolated child context:
  - Allocates a **new** `MessageContextHeaders` dictionary copied from parent headers (preserving `CorrelationId`, `CausationId`, and custom headers while preventing concurrent `Dictionary` mutation).
  - Binds `ServiceProvider` to the new `AsyncServiceScope.ServiceProvider`.
  - Copies non-transactional ambient features (such as authenticated user identity feature) while **excluding** the `TransactionExecutionContext` feature (so child scopes never inherit an active parent transaction). `TransactionExecutionContext` is **`internal`** (R7.3). Consumers read the active transaction only through `MessageContextExtensions.GetTransactionContext()` / `ITransactionContext`.

#### When isolated DI scopes are created (and when they are NOT)

| Scenario | New DI scope (`CreateAsyncScope()`)? | Reason |
|---|---|---|
| Sequential nested dispatch joining same transaction (`Required` / `Supports`) | **No** | Reuses current DI scope, enlisted `DbContext`s, and shared `DbConnection`/`DbTransaction` (no unnecessary scope churn). |
| Nested `RequiresNew` (message-level or handler-level) | **Yes** | Guarantees independent `DbConnection`, `DbTransaction`, `DbContext`s, inbox/outbox, and scoped services. |
| Nested `Suppress` when an outer transaction is active | **Yes** | Guarantees suppressed execution cannot accidentally resolve an enlisted `DbContext` or share the outer `DbConnection`. |
| Nested `Suppress` when NO outer transaction is active | **No** | No outer transaction exists to leak. |
| Every handler in `ParallelEventProcessingStrategy` | **Yes (one per handler)** | Isolates the **entire** handler execution pipeline (handler middleware, handler-level inbox, `DbContext`s, scoped services, mutable `IMessageContext`). |
| Each attempt of an opt-in full-transaction retry | **Yes (one per attempt)** | Guarantees 100% fresh `DbContext`s, `DbConnection`, `DbTransaction`, handler instances, and scoped state. |

Whenever **any** isolated `AsyncServiceScope` is created — for **`RequiresNew`**, **`Suppress`** (with an active outer transaction), **full-transaction retry attempts**, or **parallel event handlers** — the boundary creates `childContext = context.CreateChildContext(childScope.ServiceProvider)` and binds it via `using var _ = contextAccessor.BeginScope(childContext);` so ambient `IMessageContextAccessor.MessageContext` resolves to `childContext` throughout the isolated scope and cleanly restores the parent context on scope exit without mutating parent or sibling holders. Because `NEvo.Core.IMiddleware<TInput, TResult>.ExecuteAsync(input, Func<Task<TResult>> next, ct)` does not pass a replacement `input` to `next()` (preserving `NEvo.Core` backward compatibility without a breaking signature change), child-scope re-execution uses two internal pipeline-continuation executors resolved from `childScope.ServiceProvider`:

- **Message-level (`IMessagePipelineExecutor`):** Used by `TransactionMessageProcessingMiddleware` (stage 500) and `TransactionRetryMessageProcessingMiddleware` (stage 400). Resolved from `childScope.ServiceProvider`, it invokes the remaining message-level stages strictly after the current stage (skipping outer stages already executed, such as Context/Observability/Authorization/Retry) with `childContext`, so every downstream middleware (especially `InboxMessageProcessingMiddleware`), processing strategy, handler middleware, and handler resolves strictly from `childScope.ServiceProvider`.
- **Handler-level (`IMessageHandlerPipelineExecutor`):** Used by `TransactionHandlerMiddleware` (handler stage 300) when a **sequential** event handler declares `[Transactional(RequiresNew)]` or `[Transactional(Suppress)]` (while an outer transaction is active). Resolved from `childScope.ServiceProvider`, it invokes the remaining handler-level stages strictly after `MessageProcessingHandlerStage.Transaction` (stage > 300: handler-level `Inbox` (400), `Resilience` (500), `Custom` (600)) and `MessageHandlerAdapter.HandleAsync(message, childContext, ct)` with `childContext`. For `RequiresNew`, `TransactionHandlerMiddleware` executes `handlerPipelineExecutor` inside `childScope.ServiceProvider.GetRequiredService<ITransactionProvider>().ExecuteInTransactionAsync(...)`. Thus handler-level inbox, `DbContext`s, and the handler instance itself never leak from the parent scope.
- **Already-isolated parallel handler scopes (no double scoping):** `ParallelEventProcessingStrategy` creates one `AsyncServiceScope` + cloned `childContext` (marked with an internal `IsIsolatedHandlerScope = true` flag) per handler *before* entering the handler middleware chain. When `TransactionHandlerMiddleware` (stage 300) runs inside an already-isolated parallel handler scope, it does **not** create a second DI scope: for `Suppress` it calls `next()` directly; for `RequiresNew` it resolves `ITransactionProvider` from the already-isolated `context.ServiceProvider`, opens the independent transaction, attaches the boundary to `context`'s transaction feature, and calls `next()` inside it.

---

### 4. EF Core local transaction coordination (`NEvo.EntityFramework`)

#### Two seamless registration modes, one unified coordinator

`IEfTransactionCoordinator` (scoped) supports both simple services and multi-`DbContext` modular monoliths without leaking infrastructure into handlers or `DbContext` subclasses:

1. **Single-`DbContext` mode (simple service — Aspire & standard EF Core compatible):**
   - Consumer registers `AppDbContext` normally (`builder.AddSqlServerDbContext<AppDbContext>("AppSql")` or `services.AddDbContext<AppDbContext>(...)`) and registers `AddEntityFrameworkTransactions<AppDbContext>()` (or `AddEntityFrameworkMessageTransactions<AppDbContext>()`).
   - Works with **pooled** (`AddDbContextPool` / Aspire default) and **non-pooled** `DbContext`s.
   - On `ExecuteInTransactionAsync`, the coordinator resolves `AppDbContext`, checks whether its `IExecutionStrategy.RetriesOnFailure` is `true` (see §7 below), begins the transaction via `await appDb.Database.BeginTransactionAsync(isolationLevel, ct)`, tracks `appDb` as the active participant, and owns checkpoint/commit/rollback/dispose.
   - If a second `DbContext` registered without a shared connection attempts to enlist while `AppDbContext`'s transaction is active, `EnlistDbContext` detects `!ReferenceEquals(otherDb.Database.GetDbConnection(), activeTx.Connection)` and **fails fast with `EfTransactionGuaranteeException`**.

2. **Shared-connection multi-`DbContext` mode (modular monolith — single DB, independent module `DbContext`s):**
   - Consumer registers a scoped connection factory once per logical database store (`storeKey = null` for default store):
     ```csharp
     services.AddEntityFrameworkSharedConnection(sp => new SqlConnection(connectionString));
     ```
   - Each module registers its own independent `DbContext` (with its own entities, configurations, and migrations) via:
     ```csharp
     services.AddTransactionalDbContext<OrdersDbContext>((sp, connection, options) =>
         options.UseSqlServer(connection, sql => sql.EnableRetryOnFailure()));
     ```
   - Under the hood, `AddTransactionalDbContext<TDbContext>`:
     1. Registers `TDbContext` metadata (`StoreKey`, `UsesSharedConnection = true`) for the store.
     2. Configures standard EF Core `AddDbContext<TDbContext>((sp, options) => configure(sp, sp.GetRequiredService<IEfConnectionScope>().GetConnection(storeKey), options))`.
     3. Wraps `TDbContext`'s scoped DI factory so on resolution:
        ```csharp
        var dbContext = ActivatorUtilities.CreateInstance<TDbContext>(sp);
        sp.GetRequiredService<IEfTransactionCoordinator>().EnlistDbContext(dbContext, storeKey);
        return dbContext;
        ```
   - **How lazily resolved AND pre-resolved `DbContext`s are discovered and enlisted:**
     - **Pre-resolved `DbContext`s** (e.g., an endpoint injected `OrdersDbContext` before dispatching a command in the same DI scope): `EnlistDbContext` records the instance in the scoped coordinator's per-store resolved list. When `ExecuteInTransactionAsync` starts `DbTransaction`, it immediately attaches `db.Database.UseTransaction(dbTx)` to every already-resolved `DbContext` for that `StoreKey` and adds them to the active transaction's participant list.
     - **Lazily resolved `DbContext`s** (e.g., `InventoryDbContext` resolved later inside a downstream event/command handler): when DI constructs `InventoryDbContext`, `EnlistDbContext` sees an active transaction:
       - If `storeKey != activeTx.StoreKey` or `!ReferenceEquals(db.Database.GetDbConnection(), activeTx.Connection)` -> **fails fast immediately** with `EfTransactionGuaranteeException` (caught into `Either.Left` by `MessageHandlerAdapter`, marking the active transaction `RollbackOnly`).
       - Otherwise -> synchronously calls `db.Database.UseTransaction(activeTx.DbTransaction)` (zero DB I/O in EF Core Relational because the transaction already exists on the open shared `DbConnection` — zero sync-over-async!) and adds `db` to the active transaction's participant list!
   - **Non-transactional execution (`Supports` standalone query / `Suppress`):**
     - When `CurrentTransaction == null`, `EnlistDbContext` attaches **no** transaction. `IEfConnectionScope` still provides the lazy `DbConnection` to `DbContext`s in that scope, EF Core opens/closes it per query as usual, and `IEfConnectionScope.DisposeAsync()` disposes the `DbConnection` when the DI scope ends.

---

### 5. Persistence checkpoints & `SaveChangesAsync` lifecycle (resolving all 8 clarifications in review §8)

1. **How `DbContext`s become transaction participants:**
   - Single-`DbContext` mode: the registered `TDbContext` is enlisted when `ExecuteInTransactionAsync` begins.
   - Multi-`DbContext` mode: each `TDbContext` registered with `AddTransactionalDbContext<TDbContext>` auto-enlists on DI resolution (pre-resolved or lazily resolved) via `IEfTransactionCoordinator.EnlistDbContext`.
   - Inbox/Outbox `DbContext`s (`IInboxDbContext`, `IOutboxDbContext`): verified via `EnsureEnlisted` whenever an active transaction exists; mismatched connections fail fast with `TransactionGuaranteeException`.
   - **Unregistered `DbContext` limit:** A `DbContext` registered only via plain `AddDbContext<T>()` (neither registered via `AddEntityFrameworkTransactions<T>` / `AddEntityFrameworkMessageTransactions<T>` / `EfTransactionBuilder.AddDbContext<T>(storeKey)` nor `AddTransactionalDbContext<T>`) is **not** enlisted in managed transactions and is **not** automatically checkpointed. Consumers targeting a separate store inside a managed transaction (including `RequiresNew`) must register that `DbContext` with a `StoreKey` and specify `[Transactional(..., StoreKey = "...")]`, or execute non-transactionally (`Suppress`) with explicit `SaveChangesAsync()`.
2. **Which `DbContext`s are flushed at each checkpoint:**
   - **Only** `DbContext` instances currently enlisted in the **active transaction** whose `ChangeTracker.HasChanges()` is `true`. Unresolved module `DbContext`s are never instantiated just to run a checkpoint; unrelated or suppressed `DbContext`s are never touched.
3. **How lazily resolved `DbContext`s are discovered and enlisted:**
   - Via the DI factory hook registered by `AddTransactionalDbContext<TDbContext>` calling `EnlistDbContext(dbContext, storeKey)` synchronously using `Database.UseTransaction(activeTx.DbTransaction)`.
4. **How `DbContext` lifetimes relate to the transaction lifetime:**
   - `DbContext`s are scoped to their DI `IServiceScope`.
   - A transaction (`IEfTransaction`) lives within a single DI scope and is lexically bounded by `ExecuteInTransactionAsync`.
   - On transaction completion (commit, rollback, or uncertain commit), the coordinator detaches the `DbTransaction` (`UseTransaction(null)`) from all enlisted `DbContext`s and disposes the `DbTransaction`/`IDbContextTransaction`. On rollback or uncertain commit, the coordinator also calls `ChangeTracker.Clear()` on enlisted `DbContext`s so rolled-back entities cannot accidentally persist in a subsequent operation within the same DI scope.
   - In shared-connection mode, `IEfConnectionScope` owns and disposes the `DbConnection` when the DI scope ends (or discards and replaces a broken connection immediately after a rollback failure or uncertain commit). In single-`DbContext` mode, the `DbContext` owns its internal connection.
5. **How repeated checkpoints avoid redundant work:**
   - Before invoking `SaveChangesAsync(ct)` on an enlisted `DbContext`, the checkpoint checks `dbContext.ChangeTracker.HasChanges()`. If `false` (for example, the handler already called `SaveChangesAsync()` explicitly, or a prior checkpoint already flushed it), **zero database round-trips** are executed.
6. **How explicit `SaveChangesAsync` interacts with automatic checkpoints:**
   - Calling `await dbContext.SaveChangesAsync(ct)` inside a handler flushes tracked changes inside the active `DbTransaction` without committing and resets `ChangeTracker` entity states to `Unchanged`.
   - Subsequent automatic checkpoints observe `HasChanges() == false` and perform a no-op.
   - If the handler modifies further entities after its explicit `SaveChangesAsync()`, the next automatic checkpoint flushes only those new changes.
7. **How persistence failures mark the transaction as rollback-only:**
   - If `CheckpointAsync` fails (e.g., `DbUpdateException`, constraint violation, timeout, cancellation), it immediately calls `MarkRollbackOnly(ex)` on the active transaction and returns `Left(ex)`.
   - If a consumer's explicit `SaveChangesAsync()` fails and the handler returns `Left(ex)` (or throws, caught as `Left(ex)` by `MessageHandlerAdapter`), the transaction middleware marks the active transaction `RollbackOnly` and rolls back.
   - Inbox and outbox DB failures also call `MarkRollbackOnly(ex)` on the active transaction before returning `Left(ex)`.
8. **Pre-dispatch checkpoint skipped for `RequiresNew` and `Suppress`:**
   - Pre-nested-dispatch checkpoint runs **only** when the downstream synchronous dispatch joins the **same active transaction** (`Required` or `Supports` with an active transaction).
   - When the downstream operation resolves to `RequiresNew` or `Suppress`, it runs on an independent connection outside the outer transaction and cannot observe uncommitted outer writes anyway (and flushing early would only extend outer lock duration). Therefore, **no pre-dispatch checkpoint runs** before `RequiresNew` or `Suppress`.

#### Explicit read-your-own-writes guarantee limits

- **Guaranteed:** Changes flushed to the database (via explicit `SaveChangesAsync()` or an automatic pre-nested-dispatch checkpoint) are visible to subsequent database reads participating in the **same local transaction** that query the database (e.g., `AsNoTracking()` queries, SQL projections, or another module's `DbContext` reading the same database).
- **Explicitly NOT guaranteed:**
  - Automatic synchronization of `ChangeTracker` instances across multiple `DbContext`s.
  - Automatic refreshing of entities already tracked in a `DbContext` before another `DbContext` updated those rows (`FindAsync` or tracking queries return EF Core's identity-map tracked instance unless reloaded or queried with `AsNoTracking()`).
  - Automatic consistency of detached domain objects.
  - Visibility of unflushed changes to raw SQL / direct queries executed mid-handler before a checkpoint or explicit `SaveChangesAsync()`.

---

### 6. Primary modular-monolith reference chain trace

Scenario: `CreateOrderCommand -> OrderCreatedEvent -> ReserveInventoryCommand -> InventoryReservedEvent -> GetAvailableInventoryQuery` (`OrdersDbContext` + `InventoryDbContext` sharing `"MainDb"`).

```mermaid
sequenceDiagram
    participant Caller
    participant TxMW as TransactionMiddleware
    participant Coord as IEfTransactionCoordinator
    participant Orders as OrdersDbContext
    participant Inv as InventoryDbContext

    Caller->>TxMW: Dispatch CreateOrderCommand (Required)
    TxMW->>Coord: ExecuteInTransactionAsync (Tx Owner)
    Coord->>Coord: Open SharedDbConnection + BeginTransactionAsync (Tx1)
    Note over Orders: Lazily resolved -> UseTransaction(Tx1)
    Orders->>Orders: Orders.Add(order)

    Note over TxMW: Nested OrderCreatedEvent (Sequential, Required -> joins Tx1)
    TxMW->>Coord: Pre-dispatch CheckpointAsync()
    Coord->>Orders: HasChanges=true -> SaveChangesAsync() (inside Tx1)
    Note over TxMW: Nested ReserveInventoryCommand (Required -> joins Tx1)
    TxMW->>Coord: Pre-dispatch CheckpointAsync() (all clean -> 0 SQL)
    Note over Inv: Lazily resolved -> UseTransaction(Tx1) on SAME DbConnection
    Inv->>Inv: Query flushed Order + Reserve Inventory

    Note over TxMW: Nested InventoryReservedEvent (Sequential, Required -> joins Tx1)
    TxMW->>Coord: Pre-dispatch CheckpointAsync()
    Coord->>Inv: HasChanges=true -> SaveChangesAsync() (inside Tx1)

    Note over TxMW: Nested GetAvailableInventoryQuery (Supports -> joins Tx1)
    TxMW->>Coord: Pre-dispatch CheckpointAsync() (all clean -> 0 SQL)
    Inv->>Inv: AsNoTracking() query observes flushed inventory in Tx1

    Note over TxMW: Root CreateOrderCommand returns Right
    TxMW->>Coord: Pre-commit CheckpointAsync() (flushes any dirty enlisted contexts + outbox)
    Coord->>Coord: Single CommitAsync() on Tx1 -> ConfirmedCommitted
```

If `ReserveInventoryCommand` (or any nested participant) returns `Left(ex)`:
1. `Tx1` is immediately marked `RollbackOnly(ex)`.
2. `SequentialEventProcessingStrategy` short-circuits any remaining sibling handlers of `OrderCreatedEvent`.
3. Even if `CreateOrderHandler` handles the `Left` and returns `Right`, `ITransactionProvider.ExecuteInTransactionAsync` (delegating to `IEfTransactionCoordinator.ExecuteInTransactionAsync`, which lexically owns commit/rollback/cleanup/disposal) sees `Tx1.IsRollbackOnly == true`, refuses to commit, executes `RollbackAsync(CancellationToken.None)`, clears enlisted `ChangeTracker`s, detaches `UseTransaction(null)`, disposes the transaction, and returns `Left(TransactionAbortedException)`.
4. Neither `Orders`, `Inventory`, `Inbox`, nor `Outbox` writes are committed.

---

### 7. EF Core `IExecutionStrategy` compatibility, retries & commit outcome classification

#### A. Non-retrying transactions (default) with retrying EF providers (e.g., Aspire SQL Server)

EF Core's `SqlServerRetryingExecutionStrategy` throws `InvalidOperationException` whenever `BeginTransactionAsync()` or `SaveChangesAsync()` runs inside a user-managed transaction outside `IExecutionStrategy.ExecuteAsync(...)`.

`IEfTransactionCoordinator` resolves this cleanly **without** requiring `settings.DisableRetry = true` and **without** silently retrying handlers:

1. At startup/first use per store, the coordinator checks whether the store uses a retrying `IExecutionStrategy` (`RetriesOnFailure == true`).
   - In single-`DbContext` mode: checked on `TDbContext.Database.CreateExecutionStrategy()`.
   - In multi-`DbContext` mode: checked on the store's first registered `DbContext` type (note: `ExecutionStrategy.Suspended` is a static `AsyncLocal<bool>` in EF Core 9, so entering `ExecuteAsync` on one `DbContext` in the store suspends execution-strategy checks for **all** `DbContext`s enlisted in the async flow!).
2. When `RetriesOnFailure == true`, `IEfTransactionCoordinator.ExecuteInTransactionAsync` wraps the single transaction attempt inside `executionStrategy.ExecuteAsync(...)` while returning a non-throwing `Either<Exception, TResult>` (all runtime exceptions inside the attempt are caught, rolled back, and returned as `Left`).
3. Because **no exception escapes** the `ExecuteAsync` delegate, EF Core sets `ExecutionStrategy.Suspended = true` for the full lexical scope of `ExecuteInTransactionAsync` (preventing `InvalidOperationException`), while executing **strictly once** (zero implicit replays!).
4. Outside managed transactions (e.g., standalone `Query<TResult>` with `Supports`), EF Core's retrying execution strategy runs normally for transient read recovery.

#### B. Explicit opt-in full transaction retry

Enabled only when `TransactionRetryMode.Enabled` is explicitly configured (via `[Transactional(Retry = TransactionRetryMode.Enabled)]` or `TransactionalMessagingOptions`):

1. **Ownership:** Executed by `TransactionRetryMessageProcessingMiddleware` (stage 400, outside `Transaction` stage 500) **only** for a root transaction owner (no active outer transaction, OR a message-level `RequiresNew` boundary). Nested `Required`/`Supports` operations never run a local retry loop inside an outer transaction. Handler-level `Retry = TransactionRetryMode.Enabled` on multi-handler `IEventHandler<TEvent>` types is rejected with `Left(TransactionConfigurationException)` (for single-handler `Command` / `Query<TResult>`, the message-level stage 400 evaluates the single handler's policy).
2. **Fresh state per attempt:** Each retry attempt creates a **brand-new `IServiceScopeFactory.CreateAsyncScope()`**, a fresh cloned child `IMessageContext` bound via `IMessageContextAccessor.BeginScope(childContext)`, fresh `DbConnection`, fresh `DbTransaction`, fresh `DbContext` instances, and fresh handler/scoped dependencies. The failed attempt's scope is disposed before backoff delay and the next attempt.
3. **Bridging `Either.Left` to retries:** Because NEvo returns `Either<Exception, T>` instead of throwing, `TransactionRetryMessageProcessingMiddleware` inspects the returned `Left(exception)` together with the attempt's `TransactionCompletionState` (recorded on the attempt context).
4. **Transient vs. business failure classification (`ITransactionTransientFailureClassifier`):**
   - **Retryable ONLY when** `completionState == TransactionCompletionState.RolledBack` (confirmed not committed!) **AND** the exception is classified as transient:
     - `DbException` with `IsTransient == true` (standard .NET 9 property on `SqlException`, `NpgsqlException`, etc.), OR
     - `TimeoutException`, OR
     - Provider-specific transient classification via `ITransactionProvider.IsTransientFailure(ex, state)` (e.g., delegating to EF Core's provider transient classifier / custom user predicate in `TransactionRetryOptions.ShouldRetry`).
     - `DbUpdateConcurrencyException` is **NOT** retried by default (opt-in flag `RetryOnConcurrencyConflict = false` in `TransactionRetryOptions` because optimistic concurrency often requires business-level conflict handling).
   - **NEVER retried:**
     - Business/domain errors (`Left(ValidationException)`, custom domain exceptions, `InvalidOperationException`, etc.).
     - `OperationCanceledException`.
     - `TransactionGuaranteeException`, `TransactionConfigurationException`, `DuplicateMessageProcessingException`.
     - `TransactionCommitOutcomeUncertainException` (`CommitOutcomeUncertain`).
5. **Interaction with `PollyPolicyMessageProcessingMiddleware` & innermost `RollbackOnly` marking:**
   - `MessageHandlerAdapter.InvokeHandlerAsync` is the innermost handler boundary: whenever a handler returns `Left(ex)` or throws an exception (caught as `Left(ex)`) while `context.GetTransactionContext().IsActive == true`, `MessageHandlerAdapter` **immediately** calls `context.GetTransactionContext().MarkRollbackOnly(ex)` *before* returning `Left(ex)` up through handler middlewares (so `RollbackOnly` is irreversibly set before `Custom` (600) or `Resilience` (500) ever inspect the result).
   - `PollyPolicyMessageProcessingMiddleware` (handler stage 500, inside the transaction) is **strictly pass-through (zero retries)** whenever `context.GetTransactionContext().IsActive == true` (and additionally guards against `IsRollbackOnly` in its retry predicate as defense-in-depth). This guarantees a handler inside a joined or active local transaction is **never** re-invoked in the same DI scope against a dirty `ChangeTracker` or already-flushed partial writes.
   - Guidance: use `PollyPolicyMessageProcessingMiddleware` for non-transactional handlers (e.g., `Suppress` external HTTP calls, standalone `Supports` queries, or non-transactional messaging); use `TransactionRetryMode.Enabled` for full transactional retries with fresh DI scopes.

#### C. Three distinct transaction completion outcomes

| State (`TransactionCompletionState`) | Meaning | Returned `Either` | Retryable? |
|---|---|---|---|
| `Committed` | `CommitAsync` returned normally; changes are durable. | `Right(value)` | N/A |
| `RolledBack` | Failure occurred **before** `CommitAsync` was sent; rollback executed (or transaction never opened). Changes are guaranteed not committed. | `Left(originalException)` (or `Left(TransactionAbortedException)` if outer swallowed nested failure; `Left(AggregateException)` if rollback cleanup also failed) | Only if transient infrastructure failure & retry explicitly enabled |
| `CommitOutcomeUncertain` | Exception or cancellation occurred **during** `CommitAsync` after `COMMIT` was submitted to the DB. Commit may have succeeded or rolled back on the server. | `Left(TransactionCommitOutcomeUncertainException)` (wraps original exception + `TransactionId`) | **NEVER** |

---

### 8. Sequential vs. parallel event execution & inbox guarantees

#### Event execution strategies

- `ThreadingOptions` and `ForceSingleThread()` are **removed**.
- `EventProcessingOptions` controls `DefaultExecutionMode` (default: `EventExecutionMode.Sequential`, matching `docs/development/processing-model.md`) with per-event overrides (`[EventExecution(EventExecutionMode.Parallel)]` or `options.ForEvent<TEvent>(EventExecutionMode.Parallel)`).
- **`SequentialEventProcessingStrategy`:**
  - Executes handlers in order within the current scope when participating in a shared transaction.
  - If a handler declares `[Transactional(RequiresNew)]` or `[Transactional(Suppress)]`, `TransactionHandlerMiddleware` (handler stage 300) creates an isolated child `AsyncServiceScope`, clones and binds `childContext` via `IMessageContextAccessor.BeginScope(childContext)`, and executes remaining handler stages (> 300, including handler-level inbox and `MessageHandlerAdapter`) via `IMessageHandlerPipelineExecutor` resolved from `childScope.ServiceProvider`.
  - **Short-circuit on `RollbackOnly`:** When an active shared transaction becomes `RollbackOnly` after a handler failure, remaining sequential handlers are **not invoked** (avoiding wasted DB work or non-transactional side effects against a doomed transaction). When no shared transaction is active, all handlers run and failures aggregate into `Left(AggregateException)` (configurable via `EventProcessingOptions.StopOnFirstFailureWhenNonTransactional`).
  - **Isolated handler failures (R7.1, D6):**
    1. **Wrapping:** when a sequential handler resolves to `RequiresNew` or `Suppress` at stage 300, `TransactionHandlerMiddleware` wraps its `Left(ex)` as `Left(new IsolatedHandlerException(handlerType, propagation, ex))`. This applies whether or not an outer transaction is active. `OperationCanceledException` is **not** wrapped: cancellation applies to the whole operation and follows the cancellation semantics.
       - The isolated handler's own `RequiresNew` transaction has already been rolled back by its boundary.
       - `MessageHandlerAdapter` inside the child scope marks only the child's transaction (the child context never holds the parent's `TransactionExecutionContext`).
    2. **Aggregation:** `EventProcessingStrategyBase` keeps aggregating every failure into `Left(AggregateException)`. The publisher sees isolated failures as `IsolatedHandlerException` entries, and the original exception is in `InnerException`.
    3. **Joining an outer transaction:** when the event's message boundary joins an active outer transaction (`TransactionBoundaryRunner.JoinAsync`, stage 500), it does **not** call `MarkRollbackOnly` if the result is a `Left` whose failures are **all** `IsolatedHandlerException`. Any other failure in the aggregate marks `RollbackOnly` as before (D6). Today `JoinAsync` (`src/NEvo.Messaging/Transactions/TransactionBoundaryRunner.cs:69-74`) marks every `Left`.
       - The stage-500 join stays the authoritative marker for shared-path failures. Shared handlers without an explicit policy pass stage 300 via `next()` without a join, so the stage-500 join must keep marking their non-isolated failures, for example a failure in the handler-level inbox at stage 400.
       - Shared-path failures are also marked earlier where they occur: in `MessageHandlerAdapter`, checkpoints, inbox and outbox.
    4. **No short-circuit:** an isolated failure does not doom the shared transaction, so later sibling handlers still run.
    5. **Root event:** when the event itself owns the transaction (no outer transaction, event resolved to `Required` or message-level `RequiresNew`), the owner rule is unchanged. The `Left` result rolls back the event's shared transaction, including the siblings' writes, and redelivery re-runs it. A `RequiresNew` handler that committed and recorded handler-level inbox is skipped.
    6. **Publisher decision:** the publisher receives `Left(AggregateException)`. If it returns `Right`, the joined outer transaction commits. If it returns `Left`, normal D6 rules apply.
- **`ParallelEventProcessingStrategy`:**
  - At the message boundary (stage 500), a parallel event does **not** join an active outer transaction, does **not** open a shared transaction, and triggers **no** pre-nested-dispatch checkpoint on any active outer transaction. Explicit event-level or handler-level `Required`/`Supports` fails fast with `Left(TransactionGuaranteeException)`.
  - For each handler, creates an isolated `AsyncServiceScope`, clones a child `IMessageContext` (marked as already isolated so `TransactionHandlerMiddleware` does not create a second scope) bound via `IMessageContextAccessor.BeginScope(childContext)`, resolves the entire handler-level middleware chain from `handlerScope.ServiceProvider`, and runs all handlers concurrently via `Task.WhenAll`.
  - Each handler executes either non-transactionally (`Suppress`, default) or with its own independent transaction (`RequiresNew` via `DefaultParallelEventHandlerPropagation` or `[Transactional(TransactionPropagation.RequiresNew)]`).
  - Partial success is intentional and explicit: if Handler A commits its independent transaction and Handler B fails, Handler A remains committed and the event returns `Left(AggregateException)`.

#### Inbox guarantees (4 distinct concepts) & execution-mode matrix

NEvo's inbox uses a **check -> execute -> register** pattern backed by unique/primary key constraints (`InboxProcessedMessages(MessageId)`, `InboxProcessedHandlers(MessageId, HandlerKey)`):

1. **Duplicate message detection:** `IsAlreadyProcessedAsync` detects already-committed deliveries and returns `Right(Unit.Default)` without invoking the handler.
2. **Duplicate handler execution:** Under concurrent redelivery, two workers may both pass `IsAlreadyProcessedAsync` before either commits. Check-execute-register does **not** prevent concurrent handler invocation (distributed locking is out of scope).
3. **Duplicate committed transactional changes:** When inbox registration and business writes share a local transaction, `EntityFrameworkMessageInbox.RegisterProcessedAsync` verifies `IInboxDbContext` is enlisted via `EnsureEnlisted`, stages the `InboxProcessedMessage` / `InboxProcessedHandler` row, and **flushes immediately via `await dbContext.SaveChangesAsync(ct)` inside the active transaction** (rather than deferring to the pre-commit checkpoint). If a concurrent delivery already committed the same key, the PK constraint raises `DbUpdateException` during that flush; `EntityFrameworkMessageInbox` checks `ex.Entries` to confirm the failing entry is the inbox entity, marks the active transaction `RollbackOnly`, and wraps it into `Left(DuplicateMessageProcessingException)` so the coordinator **rolls back all duplicate business writes** and callers/transports can distinguish a benign concurrent duplicate race from an unexpected DB failure.
4. **Duplicate non-transactional side effects:** External HTTP calls, non-enlisted stores, or non-outbox broker publishes made during the losing concurrent execution cannot be rolled back; consumers must use the transactional Outbox or downstream idempotency keys.

| Mode | Message-level inbox | Handler-level inbox | Redelivery after partial failure |
|---|---|---|---|
| **Single transactional `Command`** | Checks & registers `(MessageId)` in command's transaction (atomic with business state & outbox). | Disabled by default (`InboxOptions.EnableHandlerLevel = false`, avoiding duplicate inbox writes); opt-in if desired. | Rolled-back command has no inbox row -> cleanly re-executes. |
| **Sequential `Event` (shared tx)** | Checks `(MessageId)` before handlers, registers `(MessageId)` after all succeed in same tx. | Opt-in (`EnableHandlerLevel = true`; useful when a sequential handler uses `RequiresNew` so its independent commit is recorded in its own tx). | Failed shared tx rolls back -> re-executes (skipping any `RequiresNew` handler that recorded handler-level inbox). |
| **Parallel `Event` (independent scopes/txs)** | **Not used to guard partial failure** (by default `InboxOptions.ParallelEventMode = ParallelEventInboxMode.HandlerLevelOnly`, skipping message-level inbox for parallel events so a partial failure never blocks redelivery). | **Primary guarantee (enabled automatically by `ParallelEventInboxMode.HandlerLevelOnly` even when `EnableHandlerLevel == false`):** runs inside each handler's isolated scope & independent transaction (`RequiresNew`), registering `(MessageId, HandlerKey)` atomically with that handler's writes. | **Committed handlers are skipped** (handler inbox row exists); only failed/uncommitted handlers re-execute! |
| **Non-transactional (`Suppress` / no tx)** | Checks, executes, flushes immediately (allowed even when `InboxOptions.RequireTransaction == true`, which only guards pipeline ordering). **Not atomic** with handler writes (documented limit). | Same per handler (best-effort deduplication, not atomic). | Best-effort; crash between handler write and inbox write can re-execute. |

*Note:* `InboxMessageProcessingMiddleware` excludes `IQuery` / result-returning messages (`IMessage<TResult>`) so queries never hit inbox tables or cast `Unit.Default` to `TResult`.

---

### 9. Outbox persistence & header round-trip

- `EntityFrameworkMessageOutbox.SaveMessageAsync(MessageEnvelopeDto, CancellationToken)`:
  - Serializes `message.Headers` to JSON via `System.Text.Json.JsonSerializer.Serialize<IDictionary<string, string>>(message.Headers)` (safe because `MessageContextHeaders` marks computed properties `[JsonIgnore]`).
  - If an active `IEfTransaction` exists in the scope:
    - Verifies `IOutboxDbContext` is enlisted in the active transaction via `EnsureEnlisted` (fails fast with `Left(TransactionGuaranteeException)` and marks transaction `RollbackOnly` if mismatched!).
    - Stages `OutboxMessage` on `IOutboxDbContext` (flushed automatically at the next pre-nested-dispatch or pre-commit checkpoint, batching multiple outbox writes in one transaction into a single DB round-trip).
  - If no active `IEfTransaction` exists:
    - Adds `OutboxMessage` and flushes immediately via `await dbContext.SaveChangesAsync(ct)`.
  - Any error marks an active transaction `RollbackOnly` and returns `Left(ex)`.
- `EntityFrameworkMessageOutbox.GetMessagesToPublishAsync(int count, int? partition, CancellationToken)`:
  - Fixes broken `.OrderBy(...).OrderBy(...)` to filter `Status == Created` (+ optional `Partition`), then `.OrderBy(m => m.Order).ThenBy(m => m.MessageId).Take(count).ToListAsync(ct)`.
  - Deserializes `Headers` JSON back into `MessageContextHeaders` in memory (empty/blank legacy headers -> empty `MessageContextHeaders`; malformed JSON -> `Left(ex)`).
  - Returns `Task<Either<Exception, IReadOnlyList<MessageEnvelopeDto>>>`.
- **Schema (`OutboxEntityTypeConfiguration` & `InboxEntityTypeConfiguration`):**
  - Removes SQL Server-specific `.IsClustered(...)` calls so base configurations depend strictly on `Microsoft.EntityFrameworkCore.Relational`.
  - Removes `HasMaxLength(1024)` cap on `OutboxMessage.Headers` (unbounded text, matching `Payload`).
  - Retains `builder.Property(x => x.Order).ValueGeneratedOnAdd()` and `"nEvo"` schema in production (SQLite test-only `ValueGenerator<long>` stays strictly inside test fixtures).
  - Fixes `ModelBuilderExtensions.cs` class name from `ServiceCollectionExtensions` to `ModelBuilderExtensions`.
  - External broker publishing remains decoupled from the local database transaction (`OutboxMessagePublishStrategy` only saves to the outbox table inside the local transaction; outbox polling/locking/partitioning remains deferred).

---

## Failure & transaction semantics

### Ownership & lifecycle matrix

| Resource | Owner | Disposal / cleanup |
|---|---|---|
| Local transaction (`ITransactionBoundary` / `IEfTransaction` / `DbTransaction` / `IDbContextTransaction`) | Root `ITransactionProvider.ExecuteInTransactionAsync` / `IEfTransactionCoordinator.ExecuteInTransactionAsync` | Lexically owned (neither `ITransactionBoundary` nor `IEfTransaction` exposes `CommitAsync`, `RollbackAsync`, or `DisposeAsync`). Committed once on root `Right && !IsRollbackOnly`; rolled back with `CancellationToken.None` on any failure/cancellation; always detached (`UseTransaction(null)`) and disposed before `ExecuteInTransactionAsync` returns. |
| Shared `DbConnection` (multi-`DbContext` mode) | Scoped `IEfConnectionScope` | Created lazily on first `DbContext` resolution; disposed when the DI `IServiceScope` disposes; immediately closed and discarded on rollback failure or `CommitOutcomeUncertain` so a broken connection is never reused. |
| Internal `DbConnection` (single-`DbContext` mode) | `TDbContext` (EF Core) | Managed by EF Core / pool; never disposed separately by NEvo. |
| `DbContext` instances | DI `IServiceScope` | Disposed by DI scope (or returned to pool in single-`DbContext` pooled mode). Enlisted contexts have `UseTransaction(null)` detached on tx end and `ChangeTracker.Clear()` called on rollback or uncertain commit. |
| Isolation level | Configured via `[Transactional(IsolationLevel = ...)]`, message/handler policy rule, or `TransactionalMessagingOptions.DefaultIsolationLevel` (default `null` / `IsolationLevel.Unspecified` = provider default) | Applied when opening the root transaction; joining nested operations with a different explicit isolation level fail fast. |

### Cancellation & failure cleanup semantics

1. **`Either<Exception, T>` preserved throughout:** Cancellation surfaces as `Left(OperationCanceledException)` (except during `CommitAsync`, see #4 below).
2. **Cancellation before or during `OpenAsync` / `BeginTransactionAsync`:** Cleans up partial resources using `CancellationToken.None`, never invokes handler/inbox, returns `Left(oce)`.
3. **Cancellation during handler, nested dispatch, checkpoint, inbox, or outbox (or pre-commit check `ct.IsCancellationRequested`):** Marks transaction `RollbackOnly(oce)`, skips `CommitAsync`, executes `await RollbackAsync(CancellationToken.None)`, clears enlisted change trackers, detaches transaction, disposes transaction, returns `Left(oce)` (`ConfirmedRolledBack`).
4. **Cancellation or transport/DB exception during `CommitAsync`:** Commit has already been submitted; state becomes `CommitOutcomeUncertain`. Disposes transaction, clears enlisted change trackers, discards shared connection, returns `Left(new TransactionCommitOutcomeUncertainException(txId, ex))` (preserving original `OperationCanceledException` or `DbException` as `InnerException`). Never retried.
5. **Failure during rollback or disposal:** Original failure is **always preserved**. Returns `Left(new AggregateException("Transaction rollback/cleanup failed after an earlier failure.", originalException, cleanupException))` and logs both with `TransactionId`. Broken connection is discarded so it can never be reused.
6. **Swallowed nested failure (strict `AbortOnly`):** If a nested `Required`/`Supports` operation returns `Left(innerEx)`, the shared transaction is irreversibly marked `RollbackOnly(innerEx)`. If the outer handler catches/ignores `Left` and returns `Right`, root transaction completion refuses to commit, rolls back with `CancellationToken.None`, and returns `Left(new TransactionAbortedException(txId, innerEx))`.
7. **Isolated sequential handler failure (R7.1):** wrapped in `IsolatedHandlerException`. An isolated-only event failure does not mark a joined shared transaction `RollbackOnly` (the publisher decides); a mixed failure does; a root event still rolls back on `Left`. See §8, "Isolated handler failures".
8. **Post-failure non-reuse:** Because `UseTransaction(null)` detaches the transaction and `CurrentTransaction` is cleared in `finally`, a failed/committed/uncertain transaction can **never** be reused by subsequent operations in the same DI scope.

### Forward compatibility (`R6`) without speculative abstractions

- **Future `NEvo.Orchestrating.EntityFramework`:** Can depend directly on `NEvo.EntityFramework` (`IDbContext`, `IEfTransactionCoordinator`) without pulling in `NEvo.Messaging`, and its `IOrchestratorDbContext` can enlist in the same shared-connection local transaction when running inside a modular monolith.
- **Future `NEvo.Ddd.EventSourcing`:**
  - A SQL-backed event store can enlist in `IEfTransactionCoordinator`'s shared `DbConnection`/`DbTransaction`.
  - A non-SQL event store can implement `NEvo.Messaging`'s minimal `ITransactionProvider` for event-sourced commands — note that this specification registers a single `ITransactionProvider` in DI (sufficient for single- and multi-`DbContext` EF stores via `StoreKey` inside `IEfTransactionCoordinator`); multi-provider `StoreKey`-based routing (e.g., an `ITransactionProviderRegistry` dispatching by `StoreKey` between EF and a non-SQL event store) is deferred until a second `ITransactionProvider` implementation exists, and attempting to mix a non-SQL event store with an EF relational store inside one atomic transaction cleanly hits the explicit single-store `TransactionGuaranteeException` fail-fast limit.

---

## Documentation & verification impact

### Automated verification plan (without containers; SQLite test quirks isolated in test fixtures)

New relational test projects (`tests/NEvo.EntityFramework.Tests` and `tests/NEvo.Messaging.EntityFramework.Tests`) plus updates to `tests/NEvo.Messaging.Tests` and `tests/NEvo.Messaging.Cqrs.Tests` will cover all 16 core scenarios from `reviews/persistence-review-feedback.md` §20:

1. Successful single-`DbContext` transaction commit (handler writes persisted).
2. Rollback after handler failure (`Left` or thrown exception -> zero persisted writes).
3. Strict `AbortOnly` rollback after a swallowed nested `Required` and `Supports` failure (`Left(TransactionAbortedException)`).
4. Multiple independent `DbContext`s (`OrdersDbContext` + `InventoryDbContext`) sharing one local transaction via `AddEntityFrameworkSharedConnection` + `AddTransactionalDbContext` (both atomic commit and atomic rollback).
5. Read-your-own-writes through automatic pre-nested-dispatch persistence checkpoints (`CreateOrderCommand -> OrderCreatedEvent -> ReserveInventoryCommand -> InventoryReservedEvent -> GetAvailableInventoryQuery`) plus characterization test proving stale tracked-entity non-synchronization matches documented limits.
6. Explicit `SaveChangesAsync()` inside a managed transaction (flushes inside open tx without committing; rolls back on later failure; subsequent checkpoint skips clean context).
7. Atomic business-state + inbox + outbox persistence (commit together, roll back together, full outbox `MessageContextHeaders` JSON round-trip & `.OrderBy` ordering, concurrent duplicate inbox registration rollback + `DuplicateMessageProcessingException`).
8. Standalone `Query<TResult>` executes without creating a managed transaction (`Supports`), while nested `Query<TResult>` joins active transaction.
9. `RequiresNew` independent transaction (isolated scope/connection; inner commit survives outer rollback; inner failure does not doom outer tx). Plus the R7.1 cases for sequential event handlers inside a command's transaction:
   - **Isolated-only:** a `RequiresNew` handler and, separately, a `Suppress` handler fail. The event returns `Left(AggregateException)` containing `IsolatedHandlerException`, the shared tx is **not** `RollbackOnly`, sibling handlers still run, and the command commits when its handler returns `Right`.
   - **Mixed:** an isolated handler and a shared handler fail. The tx is `RollbackOnly` and rolls back.
   - **Shared checkpoint / handler-level inbox failure:** the tx is `RollbackOnly`.
   - **Cancellation in an isolated handler:** not wrapped, and the tx rolls back.
   - **Root event:** an isolated-only failure rolls back the event's own shared transaction.
10. `Suppress` execution outside outer transaction (isolated scope; cannot reuse enlisted `DbContext`/connection; writes persist independently of outer rollback).
11. Parallel event handler complete pipeline scope isolation (separate `DbContext` instances, separate cloned `MessageContextHeaders`, intact parent `MessageContextAccessor` after parallel fan-out, rejection of parallel + shared transaction with `TransactionGuaranteeException`).
12. Partial success across independently executed parallel handlers + handler-level inbox preventing re-execution of already-committed handlers on redelivery; sequential event short-circuiting on `RollbackOnly`.
13. Rejection of incompatible transaction participants (mismatched `StoreKey`/connection, missing `ITransactionProvider`, contradictory `[Transactional]` attributes, isolation-level mismatch, misordered inbox outside transaction). Also policy-resolution rules:
    - **R7.4:** `Unspecified` vs explicit isolation, `null` vs `"A"` store key, and `Default` vs `Enabled` retry merge without conflict; two different explicit values conflict.
    - **R7.2:** a contributor's explicit `Disabled` overrides `DefaultRetryMode = Enabled`, and the resolved policy never carries `Default`.
    - **R7.5:** handlers of a sequential event resolved to `Suppress` run non-transactionally; handlers of a `Required` event join it.
    - **R7.3:** a public-API check that `TransactionExecutionContext` is not public.
14. Failure and cancellation cleanup (cancelled before begin, cancelled mid-handler -> rollback with `CancellationToken.None`, rollback failure preserving original error in `AggregateException`, post-rollback `ChangeTracker` cleared and tx detached).
15. Explicit opt-in full-transaction retry with fresh DI scope/state per attempt (transient failure retries & succeeds; business failure does NOT retry; handler returning `Left` inside an active/joined transaction with `PollyPolicyMessageProcessingMiddleware` registered is invoked strictly once, immediately marked `RollbackOnly`, and rolled back with zero Polly retries; EF Core retrying `IExecutionStrategy` compatibility check with non-retrying transaction executing strictly once).
16. Uncertain commit outcome (`CommitAsync` throws `DbException` or `OperationCanceledException` -> `Left(TransactionCommitOutcomeUncertainException)`, never retried, connection discarded).
17. Opt-in modularity verification (`NEvo.Messaging` + `NEvo.Messaging.Cqrs` tests pass with zero EF references) and `examples/ExampleApp` compilation against reworked APIs.

**Explicitly unverified by SQLite tests (documented in `docs/development/testing-strategy.md` and `docs/development/transaction-model.md`):**
- SQL Server-specific concurrency/locking semantics, Read Committed Snapshot Isolation (RCSI), deadlock victim selection, non-PK `IDENTITY` column generation for `OutboxMessage.Order`, SQL schema (`"nEvo"`) enforcement, and real `SqlServerRetryingExecutionStrategy` network-fault injection against live SQL Server (deferred to the container-based CI/CD follow-up specification).

### Authoritative documentation updates required during delivery

- `docs/development/transaction-model.md` — replace legacy `TransactionScope` model with Model C (ownership, checkpoints, read-your-own-writes limits, guarantee limits, EF execution strategy compatibility, commit outcome classification, SQLite verification limits).
- `docs/development/failure-semantics.md` — document strict `AbortOnly`, isolated sequential handler failures (`IsolatedHandlerException`, isolated-only vs mixed failure, root-event rollback), sequential short-circuiting, parallel per-handler partial success, stage-ordered middleware contract, inbox duplicate-race behavior, retry boundaries, and uncertain commit outcomes.
- `docs/development/inbox-outbox.md` & `docs/usage/inbox-outbox.md` — updated async/`Either`/`CancellationToken` contracts, `AddInbox`/`AddOutbox`/`AddEntityFrameworkOutbox`, header JSON round-trip, 4 inbox concepts & parallel redelivery semantics.
- `docs/development/persistence-development.md` — updated `NEvo.EntityFramework` shared foundation (`IDbContext`, `IEfTransactionCoordinator`, `AddTransactionalDbContext`) and provider-agnostic EF conventions.
- `docs/development/package-boundaries.md` — add `NEvo.Messaging.EntityFramework -> NEvo.EntityFramework` downward edge and `Microsoft.EntityFrameworkCore.Sqlite` test-only package note.
- `docs/development/messaging-pipeline.md` & `docs/development/processing-model.md` — document deterministic pipeline stages, removal of `ForceSingleThread()`, explicit `EventExecutionMode`, isolated parallel scopes, and fix stale claim that `IQueryHandler` adapter does not exist.
- `docs/reference/packages/NEvo.Core.md`, `NEvo.EntityFramework.md`, `NEvo.Messaging.md`, `NEvo.Messaging.Cqrs.md`, `NEvo.Messaging.EntityFramework.md`.
- `docs/project/known-issues.md` — update outbox DI helper & header serialization entry (keeping deferred locking/partitioning accurate).
