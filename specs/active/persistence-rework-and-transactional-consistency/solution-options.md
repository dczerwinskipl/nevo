# Solution options

## Existing solutions & framework constraints

Before introducing any new abstraction, we inspected existing NEvo code, .NET 9 BCL primitives, and current NuGet dependencies (`Directory.Packages.props`).

### Existing NEvo mechanisms (observed codebase facts)

- **Ambient transaction middleware:** `TransactionScopeMessageProcessingMiddleware` (`src/NEvo.Messaging/Handling/Middleware/TransactionScopeMessageProcessingMiddleware.cs`) unconditionally opens a `System.Transactions.TransactionScope(TransactionScopeAsyncFlowOption.Enabled)` and calls `context.GetThreadingOptions().ForceSingleThread()` for every message (including `Query<TResult>`). It calls `Complete()` on `Right`, but does **not** catch commit/dispose exceptions into `Either<Exception, T>`.
- **Middleware ordering:** `MiddlewareHandler<TInput, TResult>` (`src/NEvo.Core/MiddlewareHandler.cs:5`) composes middleware purely in DI registration order (`middlewareConfigs.Reverse()`). `AddMessages()` (`src/NEvo.Messaging/ServiceCollectionExtensions.cs:24-28`) registers Correlation, Causation, and Telemetry; consumers manually register `TransactionScopeMessageProcessingMiddleware` and `InboxMessageProcessingMiddleware` in `Program.cs` (`examples/ExampleApp/NEvo.ExampleApp.ServiceA.Api/Program.cs:51-53`). No ordering contract or validation exists (`docs/development/failure-semantics.md`).
- **Inbox & Outbox EF implementations:**
  - `EntityFrameworkMessageInbox` (`src/NEvo.Messaging.EntityFramework/EntityFrameworkMessageInbox.cs`) uses synchronous `.Any(...)` in `IsAlreadyProcessed` and calls `dbContext.SaveChangesAsync()` immediately inline on every `RegisterProcessedAsync` call without `CancellationToken` or `Either<Exception, T>`.
  - `EntityFrameworkMessageOutbox` (`src/NEvo.Messaging.EntityFramework/EntityFrameworkMessageOutbox.cs`) calls `SaveChangesAsync()` inline, hardcodes `string.Empty` for `Headers` on save, returns empty `MessageContextHeaders` on read, and chains `.OrderBy(...).OrderBy(...)` (overwriting the first sort key).
  - `InboxEntityTypeConfiguration` and `OutboxEntityTypeConfiguration` (`src/NEvo.Messaging.EntityFramework/Configurations/`) call SQL Server-specific `.IsClustered(...)`, which is the sole reason `NEvo.Messaging.EntityFramework.csproj` references `Microsoft.EntityFrameworkCore.SqlServer` instead of `Microsoft.EntityFrameworkCore.Relational`. `OutboxMessage.Order` uses `ValueGeneratedOnAdd()` on a non-key `long` column, and `Headers` is capped at `HasMaxLength(1024)`.
  - `IDbContext`, `IInboxDbContext`, and `IOutboxDbContext` live in `src/NEvo.Messaging.EntityFramework/` instead of `src/NEvo.EntityFramework/`. `AddEntityFrameworkInbox<TDbContext>()` uses `AddScoped` (not `TryAddScoped`), and no `AddEntityFrameworkOutbox<TDbContext>()` exists.
- **Event fan-out & DI scope sharing:** `ParallelEventProcessingStrategy` (`src/NEvo.Messaging/Events/ParallelEventProcessingStrategy.cs:29-33`) runs `Task.WhenAll` over handlers sharing the **same** `IMessageContext` and `context.ServiceProvider`. Because `MessageHandlerAdapter` (`src/NEvo.Messaging/Handling/MessageHandlerAdapter.cs:23`) constructs handlers from `context.ServiceProvider`, parallel handlers currently receive the **same scoped `DbContext` instance** (which is not thread-safe in EF Core) unless `ForceSingleThread()` forces `SequentialEventProcessingStrategy`. Both strategies run all handlers without short-circuiting and aggregate failures into `Left(AggregateException)` (`EventProcessingStrategyBase.cs:28-38`).
- **Context propagation across nested chains:** `CommandDispatcher`, `EventPublisher`, and `QueryDispatcher` all reuse `IMessageContextAccessor.MessageContext` (`AsyncLocal` in `MessageContextAccessor.cs`) via `??=`, so nested chains (`command -> event -> command -> query`) execute inside the same logical context and DI scope unless a boundary explicitly creates a child scope/context.
- **EF Core retry workaround in examples:** Both `examples/ExampleApp/NEvo.ExampleApp.ServiceA.Api/Program.cs:28` and `ServiceB.Api/Program.cs:18` disable EF Core retries via `settings => settings.DisableRetry = true` because Aspire's default `SqlServerRetryingExecutionStrategy` throws `InvalidOperationException` when a user-initiated `TransactionScope` or `BeginTransactionAsync()` is active outside `IExecutionStrategy.ExecuteAsync(...)`.
- **Forward-compatibility context (`R6`):**
  - `NEvo.Ddd.EventSourcing`'s `EventSourcedCommandExecutor` (`src/NEvo.Ddd.EventSourcing/Executing/EventSourcedCommandExecutor.cs:26-44`) appends events via `IEventStreamStore` *before* synchronously publishing events so downstream handlers observe newly appended state.
  - `NEvo.Orchestrating.EntityFramework` currently references `Microsoft.EntityFrameworkCore.SqlServer` and has no repository implementation (`docs/project/known-issues.md`).
  - `NEvo.EntityFramework` (`src/NEvo.EntityFramework/`) depends only on `NEvo.Core` and references `Microsoft.EntityFrameworkCore.Relational`, `Microsoft.Extensions.Hosting.Abstractions`, and `Polly`.
- **Documentation drift observed:** `docs/development/processing-model.md` states that no `IQueryHandler<T, R>` adapter exists, whereas `src/NEvo.Messaging.Cqrs/Queries/` already implements `QueryDispatcher`, `QueryProcessingStrategy`, and `QueryHandlerAdapterFactory`.

### Existing .NET 9 BCL & NuGet capabilities (`Directory.Packages.props`)

| Capability | Existing solution | Relevance / limitation for NEvo |
|---|---|---|
| Ambient transactions | `System.Transactions.TransactionScope` (BCL) | Zero EF coupling, supports `Required`/`RequiresNew`/`Suppress`; **but** triggers MSDTC promotion on multiple simultaneous connections (fails on Linux/macOS and non-DTC Windows), conflicts with EF Core `IExecutionStrategy`, lacks savepoints, and is unsupported by `Microsoft.Data.Sqlite`. |
| Explicit relational EF transactions | `DatabaseFacade.BeginTransactionAsync`, `UseTransactionAsync(DbTransaction)`, `IDbContextTransaction` + Savepoints (`Microsoft.EntityFrameworkCore.Relational` 9.0.0) | Provider-agnostic across SQL Server, PostgreSQL, MySQL, SQLite; works cleanly with `Database.CreateExecutionStrategy()`; supports multi-`DbContext` atomicity on **one** database when sharing a single `DbConnection`. |
| Scoped DI isolation | `IServiceScopeFactory.CreateAsyncScope()` (`Microsoft.Extensions.DependencyInjection` 9.0.0) | Standard BCL/DI mechanism to give parallel event handlers (or `RequiresNew` / `Suppress` scopes) isolated `DbContext` instances and child `IMessageContext`. |
| Header JSON serialization | `System.Text.Json.JsonSerializer` (BCL) | Already used by `DefaultMessageSerializer`; `MessageContextHeaders` (`Dictionary<string, string>`) already marks computed properties `[JsonIgnore]` — zero new dependencies needed for `R3`. |
| Resilience | `Polly` 8.4.0 + `PollyPolicyMessageProcessingMiddleware` | Already referenced by both `NEvo.Messaging` and `NEvo.EntityFramework`. |
| Version alignment | `Directory.Packages.props` | `Microsoft.EntityFrameworkCore*` and `Aspire.Hosting.*` are `9.0.0`, while `Aspire.Microsoft.EntityFrameworkCore.SqlServer` lags at `8.0.1`. `Microsoft.EntityFrameworkCore.Sqlite` is not yet referenced (test-only addition requires owner approval). |

### Non-negotiable framework constraints

1. **Opt-in modularity & downward-only DAG (`docs/development/package-boundaries.md`):** `NEvo.Core`, `NEvo.Messaging`, and `NEvo.Messaging.Cqrs` must have zero EF Core dependency.
2. **No speculative abstractions or distributed transaction coordination:** No generic `IRepository<T>`, no ORM-wrapping generic Unit of Work query layer, and no 2PC/MSDTC coordinator.
3. **Production independence from test providers:** SQLite limitations (no `TransactionScope` enlistment, database-level write lock, no non-PK auto-increment, schema mapping quirks) must never constrain production architecture.
4. **Explicit guarantee limits & fail-fast:** Unsupported atomicity requests and middleware misordering must fail explicitly (`Left`) rather than silently degrading.

---

## Candidate models

All three candidate models share the **orthogonal baseline improvements** required by `R1`–`R3` and `overview.md`:
- Align `Aspire.Microsoft.EntityFrameworkCore.SqlServer` to `9.0.0` in `Directory.Packages.props`; replace `Microsoft.EntityFrameworkCore.SqlServer` with `Microsoft.EntityFrameworkCore.Relational` in `NEvo.Messaging.EntityFramework` (removing SQL Server-specific `.IsClustered(...)` from base configurations).
- Make `IMessageInbox` and `IMessageOutbox` async-first with `CancellationToken` and `Either<Exception, T>`, add `TryAdd*`-based `AddEntityFrameworkInbox<TDbContext>()` and `AddEntityFrameworkOutbox<TDbContext>()`, fix `OutboxMessage` header JSON round-trip and query ordering.
- Replace `ThreadingOptions.ForceSingleThread()` with explicit separation of **execution parallelism** (event strategy + isolated DI scope via `IServiceScopeFactory.CreateAsyncScope()` per parallel handler) from **transaction boundaries**.
- Protect against accidental middleware ordering bugs via stage/order metadata and fail-fast startup/pipeline validation (e.g., rejecting Inbox configured outside an active transaction when transactional inbox is required).

The three models **genuinely diverge** on the core architectural mechanism for **transaction ownership, persistence coordination, `SaveChangesAsync` checkpoints, guarantee limits, and package boundaries**:

---

### Model A: Policy-Driven Ambient `TransactionScope` Pipeline (BCL Ambient Enlistment)

**Core mechanism:** Keep `System.Transactions.TransactionScope` (`TransactionScopeAsyncFlowOption.Enabled`) in `NEvo.Messaging`, upgraded from unconditional wrapping to a policy- and attribute-driven middleware (`Required` / `RequiresNew` / `Suppress`) with fail-fast guards against distributed promotion and parallel shared-transaction misuse. No transaction SPI is introduced in `NEvo.Messaging`.

- **Transaction ownership & enlistment:** `NEvo.Messaging` owns the ambient `TransactionScope`. EF Core `DbContext` instances (handler, inbox, outbox) auto-enlist in `Transaction.Current` when opening connections and call `SaveChangesAsync()` eagerly inline (same ownership model as today).
- **Package topology:** `NEvo.Messaging` remains 100% EF-free. `NEvo.Messaging.EntityFramework` optionally references `NEvo.EntityFramework` solely to share `IDbContext` and relational conventions (no transaction coordinator needed in `NEvo.EntityFramework`).
- **Guarantee limits & fail-fast:**
  - Single-connection SQL Server/Npgsql writes enlist automatically.
  - To prevent silent MSDTC promotion, middleware can check `Transaction.Current?.TransactionInformation.DistributedIdentifier != Guid.Empty` (or catch `PlatformNotSupportedException` / `TransactionManagerCommunicationException`), failing **after** promotion is attempted rather than proactively before side effects.
  - **Cannot detect** a non-enlisting resource (e.g., an EF provider with `Enlist=false`, SQLite, or a non-SQL `IEventStreamStore`) silently executing outside `Transaction.Current` — **silent non-atomic degradation** is structurally difficult to prevent.
- **Read-your-own-writes & `SaveChangesAsync`:** Entirely manual per handler. Inbox/outbox call `SaveChangesAsync()` inline (extra round-trips). If a handler forgets `SaveChangesAsync()` before dispatching an internal `Query` or `Event` using another `DbContext`/`AsNoTracking()`, the downstream reader sees stale data; if a handler forgets `SaveChangesAsync()` entirely, its tracked changes are silently lost on commit.
- **EF Core `IExecutionStrategy` compatibility:** **Broken by design.** `NEvo.Messaging` cannot invoke `DbContext.Database.CreateExecutionStrategy().ExecuteAsync(...)`, forcing consumers to keep `settings.DisableRetry = true` (as seen in `ExampleApp`).
- **Failure semantics:**
  - *Commit/dispose failure:* Must wrap `TransactionScope.Dispose()` in `try/catch` to convert `TransactionAbortedException` / provider commit errors into `Left`.
  - *Nested `Required` failure:* Inner scope omitting `Complete()` always dooms the ambient transaction (`TransactionAbortedException` on outer commit); no savepoint option exists.
  - *Cancellation:* Must avoid calling `Complete()` so `Dispose()` rolls back; however, `TransactionScope.Dispose()` is synchronous (blocking I/O on rollback/commit!).
  - *Parallel events:* Parallel handlers run in isolated DI scopes with `TransactionScopeOption.Suppress` (or per-handler `RequiresNew`); requesting shared ambient transaction in parallel fails fast.

**Non-binding usage sketch (Model A):**
```csharp
// Registration — consumer must still disable EF Core retries!
builder.AddSqlServerDbContext<AppDbContext>("AppSql", s => s.DisableRetry = true);
builder.Services.AddMessages()
    .AddTransactionalMessaging(o => o.DefaultCommandPolicy = TransactionPolicy.Required);
builder.Services.AddEntityFrameworkInbox<AppDbContext>();
builder.Services.AddEntityFrameworkOutbox<AppDbContext>();

// Handler — must manually SaveChangesAsync before publishing/querying; no flush checkpoint
public async Task<Either<Exception, Unit>> HandleAsync(CreateOrder cmd, IMessageContext ctx, CancellationToken ct)
{
    db.Orders.Add(new Order(cmd.Id));
    await db.SaveChangesAsync(ct); // required for downstream read-your-own-writes
    return await eventPublisher.PublishAsync(new OrderCreated(cmd.Id), ct);
}
```

---

### Model B: Single-`DbContext` EF Core Unit of Work (Deferred Single-Commit Middleware)

**Core mechanism:** Replace `TransactionScope` with an explicit EF Core `IDbContextTransaction` managed by a `UnitOfWork` / transaction middleware in `NEvo.EntityFramework` (invoked via a minimal middleware registration against a **single designated `TDbContext`**). The framework owns `SaveChangesAsync()` and commits once at the root boundary exit.

- **Transaction ownership & enlistment:** One scoped `TDbContext` (implementing `IInboxDbContext` and `IOutboxDbContext` when inbox/outbox are used) owns the `DbConnection` and `IDbContextTransaction`. `BeginTransactionAsync()` runs inside `TDbContext.Database.CreateExecutionStrategy().ExecuteAsync(...)`.
- **Package topology:** `NEvo.EntityFramework` owns `IDbContext` + the EF Core transaction/UoW middleware (or `NEvo.Messaging.EntityFramework` adapts `NEvo.EntityFramework`'s transaction primitive into `IMessageProcessingMiddleware`, referencing `NEvo.EntityFramework`). `NEvo.Messaging` holds only policy/attribute metadata and ordering stages (zero EF dependency).
- **Guarantee limits & fail-fast:**
  - Atomicity is strictly bounded to the single registered `TDbContext`.
  - **Architectural friction with NEvo's modular monolith model:** `docs/development/transaction-model.md:37` explicitly documents *"Each module owns its own EF configuration and migrations. There is no shared `DbContext`."* Under Model B, a nested modular-monolith chain touching `OrdersDbContext` and `BillingDbContext` **cannot** share a transaction unless the consumer collapses both modules into one monolithic `DbContext` or falls back to non-atomic `RequiresNew` boundaries.
- **Read-your-own-writes & `SaveChangesAsync`:**
  - Deferred single-commit UoW: handlers, inbox, and outbox only mutate `TDbContext`'s `ChangeTracker`; the UoW middleware executes a single `SaveChangesAsync()` + `CommitAsync()` on root `Right`.
  - **Read-your-own-writes risk:** Mid-handler queries using `AsNoTracking()`, projections/LINQ-to-SQL against the DB, or downstream event/query handlers reading from SQL do **not** see uncommitted `ChangeTracker` entries unless handlers manually flush or the framework adds pre-dispatch flush checkpoints (which blurs the "single deferred commit" premise).
- **Failure semantics:**
  - *Commit/save failure:* Caught in middleware, rolls back via `RollbackAsync(CancellationToken.None)`, returns `Left(ex)`.
  - *Nested `Required` failure:* Joins the active `IDbContextTransaction` (with optional EF Core savepoints `CreateSavepointAsync` / `RollbackToSavepointAsync`, or `AbortOnly` doom flag).
  - *Parallel events:* Isolated DI scopes give each parallel handler its own `TDbContext` and optional independent transaction; shared transaction in parallel fails fast.
  - *Forward compatibility (`R6`):* Tightly binds transactional messaging to EF Core `TDbContext`; a future non-SQL `IEventStreamStore` (`NEvo.Ddd.EventSourcing`) has no clean way to plug into the same transaction policy middleware without duplicating the policy/propagation pipeline.

**Non-binding usage sketch (Model B):**
```csharp
// Registration — all transactional modules + inbox/outbox must live on ONE AppDbContext
builder.AddSqlServerDbContext<AppDbContext>("AppSql"); // retries work!
builder.Services.AddMessages()
    .AddEntityFrameworkUnitOfWork<AppDbContext>(o => o.DefaultCommandPolicy = TransactionPolicy.Required);
builder.Services.AddEntityFrameworkInbox<AppDbContext>();
builder.Services.AddEntityFrameworkOutbox<AppDbContext>();

// Handler — no SaveChangesAsync needed for simple writes, but mid-handler SQL queries miss tracked changes unless flushed
public async Task<Either<Exception, Unit>> HandleAsync(CreateOrder cmd, IMessageContext ctx, CancellationToken ct)
{
    db.Orders.Add(new Order(cmd.Id));
    // Must manually SaveChangesAsync here if OrderCreated triggers a Query using AsNoTracking()!
    return await eventPublisher.PublishAsync(new OrderCreated(cmd.Id), ct);
}
```

---

### Model C: Policy-Driven Local Transaction Boundary SPI + Shared-Connection EF Core Coordinator with Persistence Checkpoints

**Core mechanism:** Cleanly split **transaction policy & boundary orchestration** (`NEvo.Messaging`, zero EF dependency) from **local transactional resource coordination** (`NEvo.EntityFramework`, built directly on EF Core 9's `DbConnection` + `Database.UseTransactionAsync` + `IDbContextTransaction` + `IExecutionStrategy`), coordinated via a **narrow local-transaction lifecycle SPI** (begin, flush checkpoint, mark rollback-only, commit, rollback — **not** a generic repository/persistence abstraction and **not** a 2PC/distributed coordinator).

- **Transaction ownership & enlistment:**
  - `NEvo.Messaging` owns policy evaluation (default policies per message type: Commands `Required`, Queries `JoinIfActive` or `Suppress` per policy, Events policy-driven + decoupled from parallelism), `[Transactional]` overrides (`Required`, `RequiresNew`, `Suppress`, `None`), middleware stage ordering/validation, and isolated DI scope creation (`IServiceScopeFactory.CreateAsyncScope()`) for parallel handlers and `RequiresNew`/`Suppress` boundaries.
  - `NEvo.EntityFramework` implements the local transaction SPI for EF Core:
    - **Single-`DbContext` service (common case):** Uses the `DbContext`'s own `DbConnection` and `Database.BeginTransactionAsync()` — zero extra connection setup.
    - **Multi-`DbContext` modular monolith on one database:** Participating module `DbContext`s (`OrdersDbContext`, `BillingDbContext`, `IInboxDbContext`, `IOutboxDbContext`) resolve a shared scoped `DbConnection` and enlist via EF Core's standard `Database.UseTransactionAsync(DbTransaction)` — achieving **true single-database atomicity across modular `DbContext`s with zero MSDTC**!
- **Explicit guarantee limits & fail-fast enforcement:**
  - **Guaranteed atomic:** One single transactional store per boundary (one relational database across 1..N EF `DbContext`s sharing a `DbConnection`/`DbTransaction`, including handler state, inbox, and in-band outbox).
  - **Explicitly unsupported — fails fast with typed `Left(TransactionGuaranteeException)`:**
    1. Enlisting a second `DbContext` bound to a *different* database or a non-shared `DbConnection` inside an active atomic boundary (proactively detected when registering/enlisting the participant — never silently runs non-atomically and never triggers MSDTC!).
    2. Mixing an EF relational store with a non-enlisting store (e.g., a future non-SQL `IEventStreamStore`) inside one atomic boundary (detected by single-resource-store ownership on the active boundary; directs consumer to use `RequiresNew` or outbox async handoff).
    3. Requesting shared-transaction participation (`Required` joining parent) inside parallel event fan-out.
    4. Registering `InboxMessageProcessingMiddleware` outside the transaction middleware stage when transactional inbox is enabled.
    5. Configuring transactional processing policy requiring transactions when no transaction provider is registered in DI (instead of silently running without transactions!).
- **Read-your-own-writes, `SaveChangesAsync` ownership & persistence checkpoints:**
  - Handlers work directly with their own `DbContext` (idiomatic EF Core — no generic repository).
  - Handlers **may** call `SaveChangesAsync()` mid-handler whenever they want DB-generated keys or immediate SQL execution (flushes inside the open `DbTransaction` without committing).
  - **Idempotent framework persistence checkpoints:** Participating `DbContext`s execute a lightweight checkpoint (`if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct)`) at two deterministic points:
    1. **Pre-nested-dispatch checkpoint:** Right before an internal synchronous dispatch (`command -> event -> command -> query`) executes inside an active transaction, ensuring downstream handlers and `AsNoTracking()`/read-model queries against the same DB **always observe read-your-own-writes**.
    2. **Pre-commit checkpoint:** After the root handler and inbox/outbox registrations succeed and before `CommitAsync()`, ensuring no staged changes (domain, inbox, or outbox) are dropped and avoiding redundant round-trips when the handler hasn't already flushed.
  - Standalone non-transactional calls (`Suppress` / `None` or direct outbox/inbox usage outside a transaction) flush immediately as expected.
- **Package topology:** `NEvo.Messaging.EntityFramework` adds a downward `ProjectReference` to `NEvo.EntityFramework` (which depends only on `NEvo.Core`). `NEvo.Messaging` and `NEvo.Messaging.Cqrs` have zero EF Core references.
- **Failure semantics:**
  - *Failure propagation:* All begin/checkpoint/commit/rollback and inbox/outbox DB errors are caught into `Left(Exception)`.
  - *Commit failure:* Rolls back via `RollbackAsync(CancellationToken.None)` and returns `Left(commitException)` (if rollback also fails, returns `Left(AggregateException)`).
  - *Cancellation:* Never commits; rolls back using `CancellationToken.None` so locks/connections release cleanly.
  - *Inbox / Outbox persistence failures:* Marks active transaction `AbortOnly` and returns `Left(ex)`, preventing a handler from swallowing an outbox/inbox persistence failure and accidentally committing partial state.
  - *Nested transaction failures:*
    - `Required`: Marks parent transaction `AbortOnly` on failure (or rolls back to an EF Core savepoint if opt-in savepoints are approved) so partial commits cannot sneak through.
    - `RequiresNew`: Runs in an isolated DI scope + new connection/transaction; inner failure rolls back only inner and returns `Left` to outer; inner commit is durable even if outer later fails (explicitly documented guarantee limit).
    - `Suppress`: Runs in an isolated DI scope outside the parent transaction; failures propagate as `Left`, writes auto-commit independently.
  - *Parallel events:* Each handler runs in its own `IServiceScopeFactory.CreateAsyncScope()` + child `IMessageContext`. Shared parent transaction fails fast; each handler may run non-transactionally or with its own independent transaction (`RequiresNew` / per-handler policy). `ParallelEventProcessingStrategy` aggregates failures as `Left(AggregateException)`; siblings that committed independent transactions are not rolled back (explicit guarantee limit).
- **Forward compatibility (`R6`):**
  - Future SQL-backed `NEvo.Orchestrating.EntityFramework` and SQL-backed `IEventStreamStore` simply enlist as EF Core participants in `NEvo.EntityFramework`'s shared connection.
  - Future non-SQL `IEventStreamStore` (`NEvo.Ddd.EventSourcing`) can provide its own local transaction provider for event-sourced commands without touching `NEvo.Messaging`, and mixing SQL + non-SQL in one atomic boundary fails fast cleanly.

**Non-binding usage sketch (Model C):**
```csharp
// Registration (single-DbContext or multi-DbContext modular monolith)
builder.AddSqlServerDbContext<OrdersDbContext>("AppSql"); // EF retries supported!
builder.Services.AddMessages()
    .AddTransactionalMessaging(o =>
    {
        o.DefaultCommandPolicy = TransactionPolicy.Required;
        o.DefaultQueryPolicy = TransactionPolicy.JoinIfActive; // read-your-own-writes inside tx; no tx when standalone
        o.DefaultEventPolicy = TransactionPolicy.JoinIfActive;
    });
builder.Services.AddEntityFrameworkTransactions<OrdersDbContext>(); // or shared-connection multi-DbContext overload
builder.Services.AddEntityFrameworkInbox<OrdersDbContext>();
builder.Services.AddEntityFrameworkOutbox<OrdersDbContext>();

// Declarative override on handler or message
[Transactional(TransactionPropagation.RequiresNew)]
public class AuditEventHandler(AuditDbContext db) : IEventHandler<OrderCreated>
{
    public async Task<Either<Exception, Unit>> HandleAsync(OrderCreated ev, IMessageContext ctx, CancellationToken ct)
    {
        db.AuditEntries.Add(new AuditEntry(ev.OrderId));
        return Unit.Default; // flushed cleanly at pre-commit checkpoint (or handler may call SaveChangesAsync explicitly)
    }
}
```

---

## Acceptance criteria coverage

| AC (from `overview.md`) | Model A (`TransactionScope`) | Model B (Single-`DbContext` UoW) | Model C (Local Tx SPI + Shared-Conn EF + Checkpoints) |
|---|---|---|---|
| **AC1** Dependency & provider alignment (`Relational`, Aspire 9.x) | **Full** | **Full** | **Full** |
| **AC2** Unified abstractions, `TryAdd*` DI, async + `CT` + `Either` | **Full** | **Full** | **Full** |
| **AC3** Outbox full round-trip with `IMessageContext` headers | **Full** | **Full** | **Full** |
| **AC4** Policy-driven boundaries, parallelism separation, nested chains, fail-fast limits | **Partial / Weak:** Cannot reliably fail fast before non-enlisting stores or DTC promotion; breaks with EF Core retry strategies. | **Partial:** Forces single `DbContext` across modular-monolith chains; read-your-own-writes fragile for mid-handler SQL/read-model queries unless manually flushed. | **Full:** Explicit single-store fail-fast checks, isolated DI scopes for parallel handlers, pre-dispatch & pre-commit checkpoints, multi-`DbContext` modular monolith support. |
| **AC5** Atomicity & deterministic failure semantics (tested via relational EF Core) | **Blocked for SQLite tests:** `Microsoft.Data.Sqlite` does not enlist in `TransactionScope`; cannot test real rollback atomicity without SQL Server/containers. | **Full** (for single-`DbContext` flows). | **Full** (single-`DbContext`, multi-`DbContext` shared connection, inbox/outbox rollback, nested & parallel isolation). |
| **AC6** Opt-in modularity (`NEvo.Messaging`/`.Cqrs` zero EF dependency) | **Full** | **Full** | **Full** |
| **AC7** `dotnet build`/`test` without containers & without distorting prod; docs updated | **Fails:** Cannot verify real `TransactionScope` EF rollback without containers. | **Full** (for single-`DbContext` scope). | **Full** (production uses provider-agnostic EF Relational APIs; SQLite test-only quirks stay isolated in test fixtures). |

---

## Differentiating trade-offs (cost, quality, coupling, DX)

Only dimensions that materially separate the models are compared:

| Dimension | Model A (`TransactionScope`) | Model B (Single-`DbContext` UoW) | Model C (Local Tx SPI + EF Coordinator + Checkpoints) |
|---|---|---|---|
| **Transaction & retry reliability** | **Poor:** Forces `DisableRetry = true` on SQL Server (`ExampleApp` evidence); synchronous `Dispose()` I/O; MSDTC promotion traps on multi-connection / Linux. | **High** for single-`DbContext`; native async `CommitAsync`/`RollbackAsync`; works with `IExecutionStrategy` (with explicit idempotency/retry care). | **High** for single- and multi-`DbContext` (same DB); native async commit/rollback; zero MSDTC; works with `IExecutionStrategy` (with explicit opt-in/reset care). |
| **Modular-monolith multi-`DbContext` support** | **Fragile:** Two open connections promote to MSDTC (fails on Linux/non-DTC Windows). | **None:** Requires collapsing modules into one `DbContext` or giving up cross-module atomicity. | **Strong:** Supports multiple module `DbContext`s sharing one DB via explicit scoped `DbConnection` + `UseTransactionAsync`, and fails fast if connections differ. |
| **Explicit guarantee limits & fail-fast** | **Weak:** Non-enlisting stores silently run outside `Transaction.Current`; DTC failure surfaces late. | **Moderate:** Clear single-`DbContext` limit, but silent if a second unregistered `DbContext` is injected into a handler. | **Strong:** Proactively enforces single-store boundary, rejects unregistered/mismatched participants, rejects parallel shared-tx, rejects missing provider or misordered middleware. |
| **Read-your-own-writes & `SaveChangesAsync` DX** | **Manual:** Handler must remember `SaveChangesAsync()` before every internal dispatch/query; inbox/outbox issue separate immediate `SaveChangesAsync()` round-trips. | **Implicit-deferred:** Single batched commit, but mid-handler `AsNoTracking()`/SQL queries miss uncommitted `ChangeTracker` writes unless handler flushes manually. | **Best balance:** Idiomatic direct `DbContext` usage (handler may flush early if needed) + automatic idempotent pre-dispatch and pre-commit checkpoints guarantee read-your-own-writes and batching. |
| **Nested failure semantics** | `Required` failure always dooms outer tx (no savepoints); `RequiresNew` risks DTC/deadlocks. | Supports `AbortOnly` doom flag and optional EF Core savepoints (`CreateSavepointAsync`). | Supports `AbortOnly` doom flag, optional EF Core savepoints, and isolated DI scopes for `RequiresNew`/`Suppress`. |
| **Structural coupling & abstraction cost** | **Lowest:** Zero new SPI in `NEvo.Messaging`; no new package edge strictly required. | **Low-Medium:** Ties transactional middleware directly to EF `TDbContext`; awkward for non-EF stores (`R6`). | **Medium:** Introduces a small local-transaction SPI (~3–4 types) in `NEvo.Messaging` + `NEvo.Messaging.EntityFramework -> NEvo.EntityFramework` edge. |
| **Implementation & migration cost** | **Low** (smallest code delta, but high hidden test/runtime friction). | **Medium** (clean for single `DbContext`, harder migration for multi-module apps). | **Medium-High** (more moving parts: SPI, EF coordinator, checkpoint hook on internal dispatch, multi-`DbContext` registration helper). |
| **Testability without containers (without distorting prod)** | **Poor:** SQLite cannot enlist in `TransactionScope`, forcing mocks for core transaction atomicity. | **High:** Tests real `IDbContextTransaction` rollback on SQLite in-memory. | **High:** Tests real `DbTransaction`, multi-`DbContext` `UseTransactionAsync`, checkpoints, inbox/outbox rollback, and fail-fast limits on SQLite in-memory (keeping SQLite quirks strictly in test fixtures). |
| **Forward compatibility (`R6`: EventSourcing / Orchestrating)** | **Weak:** Non-SQL event stores cannot cleanly enlist without 2PC (`IEnlistmentNotification`). | **Weak:** Policy pipeline is coupled to EF `TDbContext`. | **Strong:** SQL stores enlist in shared EF connection; non-SQL stores plug into the same local-transaction SPI or cleanly hit the explicit single-store limit. |

---

## Evidence & open risks

### Coupling checklist (all models — focused on recommended Model C)

- **Structural coupling:**
  - `NEvo.Core` retains zero NEvo project references.
  - `NEvo.Messaging` and `NEvo.Messaging.Cqrs` retain zero EF Core references (opt-in modularity preserved).
  - *Agent-introduced concern 1 (new edge):* Adding `NEvo.Messaging.EntityFramework -> NEvo.EntityFramework` is strictly downward-only (`NEvo.Core <- NEvo.EntityFramework <- NEvo.Messaging.EntityFramework`), **but** `NEvo.EntityFramework.csproj` currently references `Microsoft.Extensions.Hosting.Abstractions` and `Polly` (for `MigrationBackgroundService`). `NEvo.Messaging` already references `Polly`; `Microsoft.Extensions.Hosting.Abstractions` is an abstractions-only package, yet still a new transitive dependency for `NEvo.Messaging.EntityFramework` consumers unless migrations are split later. Flagged for owner awareness.
  - *Agent-introduced concern 2 (abstraction creep risk):* Model C introduces a narrow transaction SPI in `NEvo.Messaging`. Risk: if allowed to grow CRUD/repository or multi-resource 2PC methods, it would violate the owner guardrail against generic persistence abstractions and distributed transaction coordination. Mitigation: restrict the SPI strictly to local transaction lifecycle + flush checkpoint + single-resource guard.
  - *Agent-introduced concern 3 (multi-`DbContext` DX footgun):* In EF Core 9, `Database.UseTransactionAsync(DbTransaction)` throws `InvalidOperationException` unless participating `DbContext`s share the exact same `DbConnection` instance. Mitigation: provide a clean single-`DbContext` default registration (zero connection boilerplate) plus an explicit shared-connection registration helper for multi-`DbContext` modular monoliths, and fail fast with an actionable error if a mismatched connection attempts to enlist.
- **Temporal coupling:**
  - `RequiresNew` inside an active outer transaction opens a second DB connection while the outer transaction holds locks — writing to the same rows can deadlock (inherent relational DB behavior, must be documented clearly).
  - External messaging (e.g., cross-service HTTP or broker publish) remains decoupled via `OutboxMessagePublishStrategy` rather than synchronous distributed transactions.
- **Data & contract coupling:**
  - Inbox/outbox tables remain opt-in via `IInboxDbContext`/`IOutboxDbContext` and `ApplyInboxConfiguration`/`ApplyOutboxConfiguration`.
  - No package reaches into another module's domain entities or private schema.

### Execution strategy retry risk (Models B & C)

- **Observed fact:** `ExampleApp` disabled EF retries (`settings.DisableRetry = true`) because `SqlServerRetryingExecutionStrategy` conflicts with user-initiated transactions.
- **Risk (hypothesis/known EF Core behavior):** Wrapping an entire message handler pipeline inside `IExecutionStrategy.ExecuteAsync(...)` retries the full delegate on transient DB errors — which would **re-execute non-idempotent side effects** (e.g., outbound HTTP calls via `NEvo.Web`, non-transactional writes) and requires clearing EF `ChangeTracker` between attempts. Therefore, EF execution-strategy wrapping must either be **explicitly opt-in** (recommended default: transaction middleware handles non-retrying local transactions cleanly without crashing when retries are disabled, and provides explicit opt-in execution-strategy wrapping with `ChangeTracker.Clear()` for pure DB handlers) or explicitly paired with idempotency documentation.

### SQLite test-fidelity boundaries (must not distort production)

- `OutboxMessage.Order` currently uses `ValueGeneratedOnAdd()` on a non-key `long` column (`OutboxEntityTypeConfiguration.cs:14`). SQL Server supports non-PK `IDENTITY`; SQLite does not auto-generate non-PK columns. **Guardrail:** Do not drop or weaken the production schema for SQLite; handle SQLite test model nuances in test-only `DbContext` configuration (or evaluate whether `Order` should use a relational sequence / primary key during `api-and-design` purely on production merits).
- SQLite uses single-writer DB-level locking and ignores SQL schemas (`"nEvo"`). True SQL Server locking, RCSI, and Aspire integration testing remain in the deferred container-based CI/CD follow-up specification.

### Durable documentation impact

Delivering the selected design will require updating:
- `docs/development/transaction-model.md` (replace the 5 legacy `TransactionScope` answers with the new policy, checkpoint, guarantee limits, and ownership model)
- `docs/development/failure-semantics.md` (document new failure propagation, commit/rollback, cancellation, inbox/outbox failure, nested failure, and parallel per-handler isolation semantics, plus enforced middleware ordering)
- `docs/development/inbox-outbox.md` & `docs/usage/inbox-outbox.md` (updated async/`Either`/`CancellationToken` contracts, `AddEntityFrameworkOutbox`, header persistence, ordering guarantees)
- `docs/development/persistence-development.md` (updated `NEvo.EntityFramework` shared foundation and transaction participation steps)
- `docs/development/package-boundaries.md` (add approved `NEvo.Messaging.EntityFramework -> NEvo.EntityFramework` edge and any approved test package note)
- `docs/development/messaging-pipeline.md` & `docs/development/processing-model.md` (stage-ordered middleware, removal of `ForceSingleThread()`, isolated parallel scopes, plus correcting the stale claim that `IQueryHandler` adapter is unimplemented)
- `docs/reference/packages/NEvo.EntityFramework.md`, `NEvo.Messaging.EntityFramework.md`, `NEvo.Messaging.md`, `NEvo.Messaging.Cqrs.md`
- `docs/project/known-issues.md` (update outbox DI helper / header serialization entries; keep deferred outbox locking/partitioning and experimental module entries accurate)

---

## Re-check after implementation feedback (requirements R7, 2026-12-11)

Implementation of the approved Model C (`decisions.md` D1) produced agent notes. The owner answered them as requirements R7.1–R7.5 (`overview.md`). This section checks whether any of them changes the model comparison. **Result: none of them is model-differentiating, and none shows a flaw in Model C.** Each one refines policy resolution or failure propagation inside the existing SPI. So there is no return to Model A or B, and no new model is proposed.

| Requirement | Observed code (current branch) | Within Model C | Would Model A / B behave differently? |
|---|---|---|---|
| **R7.1** A failing isolated sequential handler does not doom the shared tx | `EventProcessingStrategyBase.ProcessMessageAsync` (`src/NEvo.Messaging/Events/EventProcessingStrategyBase.cs:30-37`) merges **all** handler failures into one `AggregateException`. `TransactionBoundaryRunner.JoinAsync` (`src/NEvo.Messaging/Transactions/TransactionBoundaryRunner.cs:69-74`) then marks the joined tx `RollbackOnly` on **any** `Left`. Together they doom the publisher even when only an isolated handler failed. | Local fix in the event-strategy / join path. Two cases must produce different outcomes for the publisher:<br>• **Isolated-only failure:** every failure comes from isolated (`RequiresNew` / `Suppress`) handler boundaries. The event returns `Left` (the publisher sees the error), but the shared tx is **not** marked `RollbackOnly`, so the publisher can still commit.<br>• **Mixed or shared failure:** at least one failure belongs to the shared tx, either a handler that joined it or a shared checkpoint / inbox / outbox failure. The shared tx **is** marked `RollbackOnly` (D6 unchanged).<br>The mechanism is decided in `api-and-design` (see the non-blocking question below). | No. Model A (`TransactionScope` + `RequiresNew`) would need the same aggregation fix. Model B allows independent transactions only for **parallel** handlers (each in its own scope with its own `TDbContext`). It has no isolated `RequiresNew` / `Suppress` boundaries for **sequential** handlers inside a shared transaction, so R7.1 does not arise there. The reason to prefer Model C (atomic work across module-owned `DbContext`s that share one connection and local transaction) is unchanged. |
| **R7.2** `ResolvedTransactionPolicy.RetryMode` defaults to `Default` | `TransactionPolicyResolver.ResolveBaseline` treats `Disabled` as "not set" because the record defaults to `Disabled` (`src/NEvo.Messaging/Transactions/TransactionPolicyResolver.cs`, note `aa0c833c`). | Change of the record default in the api-draft plus resolver precedence. Retry stays explicit opt-in at stage 400 (D9 unchanged). | No. This is an API value detail. |
| **R7.3** `TransactionExecutionContext` becomes internal | `src/NEvo.Messaging/Transactions/TransactionExecutionContext.cs:10` is `public`, and its `Attach`/`Detach` members are `internal`. | Smaller public surface. `GetTransactionContext()` / `ITransactionContext` stay the read-only consumer API. | No. |
| **R7.4** Unspecified attribute values do not conflict | `FindConflict` (`TransactionPolicyResolver.cs:257`) treats any raw difference as a conflict. | Change to the conflict rule: only two explicit, different values conflict, and an unspecified value takes the explicit one. The fail-fast philosophy (D8) is unchanged. | No. |
| **R7.5** Sequential handlers inherit the event-level propagation | `ResolveHandlerPolicy` uses `DefaultSequentialEventPropagation` as the baseline (`TransactionPolicyResolver.cs:115-125`). | Brings the code in line with the existing architecture §2 "Inherited / execution-mode baseline". The event-level resolved policy is passed to handler-stage resolution. | No. |

Also not model-differentiating (implementation/planning notes):
- The docs Task needs to depend on `configurable-inbox-outbox-schema` (note `9209992a`).
- Note `ddcdd3e6` (one singleton `TransactionalMessagingOptions` instance + an end-to-end CQRS test) is already addressed in code: `TransactionalMessagingServiceCollectionExtensions.cs:13-24` and `TransactionalPipelineTests.ConfigureCqrs_OverridesCategoryDefault_ThroughTheRealMiddleware` (`tests/NEvo.Messaging.Cqrs.Tests/Transactions/TransactionalPipelineTests.cs:75`).

**Coupling check of the refinements:** no new package references and no new NuGet dependencies. The public surface shrinks (R7.3). No persistence concern leaks into `NEvo.Messaging` (all changes are in policy resolution and event strategies). Opt-in modularity is unchanged.

**Documents to reconcile in `api-and-design`:** architecture §2 (baseline wording, fail-fast contradiction table, test scenario 9), decisions D6 (add the isolated-handler aggregation rule) and D4/D9 (retry default), and api-draft (`ResolvedTransactionPolicy` default, Example 10 comment, remove `TransactionExecutionContext` from the public types).

## Direction questions for owner

> **Status (2026-12-11):** The blocking questions below were answered at `architecture-gate` and recorded in `decisions.md`: Model C (D1), the `NEvo.Messaging.EntityFramework -> NEvo.EntityFramework` edge (D2), strict `AbortOnly` with public savepoints deferred (D6), and the NuGet alignment and SQLite for tests only (D10). The non-blocking questions were resolved in D9/D10. They are kept for traceability.

### Non-blocking — new from the R7 re-check (resolve in `api-and-design`)

1. **How the event result tells isolated failures from shared failures (R7.1):**
   - (a) Recommended: wrap failures of isolated handler boundaries in a typed exception (for example an internal `IsolatedHandlerFailureException`, or a flag on the aggregate). The event-level join then skips `MarkRollbackOnly` when every failure is isolated.
   - (b) The message-level join for events never marks `RollbackOnly` for aggregated handler failures, relying on stage-300 joins having already marked shared failures. This is simpler, but it depends on every shared-path failure passing through a stage-300 join. That is a hypothesis: today `JoinAsync` marks every `Left` (`TransactionBoundaryRunner.cs:72`) and no separate stage-300 marking for shared handler failures has been verified.

   **Required outcome for either option:**
   - an isolated-only failure returns `Left` and leaves the publisher free to commit;
   - a mixed failure (at least one shared-handler failure, or a shared checkpoint / inbox / outbox failure) marks the shared transaction `RollbackOnly`.

   Tests must cover both cases. Either option keeps the event `Left` and D6.

### Blocking (required at `architecture-gate`)

1. **Architectural model choice:** Do you approve **Model C** (narrow local-transaction SPI in `NEvo.Messaging` + shared-connection EF Core coordinator in `NEvo.EntityFramework` + idempotent pre-dispatch/pre-commit checkpoints), or do you prefer **Model B** (simpler single-`DbContext` Unit of Work, accepting that atomic modular-monolith flows must share one `DbContext`)?
2. **Package boundary edge (`NEvo.Messaging.EntityFramework -> NEvo.EntityFramework`):** Do you approve adding a downward `ProjectReference` from `NEvo.Messaging.EntityFramework` to `NEvo.EntityFramework` so shared EF abstractions (`IDbContext`, relational transaction coordinator) live in `NEvo.EntityFramework` (accepting `Microsoft.Extensions.Hosting.Abstractions` as a lightweight transitive reference from `MigrationBackgroundService`, or preferring migrations stay separate)?
3. **Nested `Required` failure behavior:** When an inner `Required` message fails inside an outer transaction, should NEvo **always doom (`AbortOnly`) the outer transaction** (strictest, simplest, provider-uniform), or also support **opt-in EF Core savepoints** (`CreateSavepointAsync`/`RollbackToSavepointAsync`) so an outer handler can recover from an inner failure?
4. **NuGet dependencies (`Directory.Packages.props`):** Do you approve (a) aligning `Aspire.Microsoft.EntityFrameworkCore.SqlServer` from `8.0.1` to `9.0.0`, and (b) adding `Microsoft.EntityFrameworkCore.Sqlite` (`9.0.0`) strictly for automated test projects?

### Non-blocking (can be resolved in `api-and-design`)

1. **Cancellation propagation:** Should a cancelled `CancellationToken` during message processing return `Left(OperationCanceledException)` (matching `MessageHandlerAdapter.cs:35` today) or rethrow `OperationCanceledException` (standard .NET convention), while always executing `RollbackAsync(CancellationToken.None)`?
2. **EF Core `IExecutionStrategy` retry default:** Should transactional boundaries wrap execution in EF Core's retrying execution strategy only when explicitly opted in (safe default for handlers with external side effects) or by default whenever the `DbContext` has a retrying strategy configured?
3. **`MigrationBackgroundService<TDbContext>` configurability:** Should we keep `MigrationBackgroundService` minimal in this rework (aligned with the migration-strategy non-goal) or add a lightweight `MigrationWorkerOptions` (retry count/backoff/failure behavior)?

---

## Recommendation

**Recommend Model C (Policy-Driven Local Transaction Boundary SPI + Shared-Connection EF Core Coordinator with Persistence Checkpoints).**

### Decision basis

1. **Directly satisfies every requirement (`R1`–`R6`) and owner guardrail:** Model C is the only model that simultaneously preserves opt-in modularity (`AC6`), supports NEvo's documented multi-`DbContext` modular-monolith architecture without MSDTC, provides deterministic read-your-own-writes via idempotent persistence checkpoints, enforces explicit single-store fail-fast guarantee limits, separates execution parallelism from transaction boundaries via isolated DI scopes, eliminates the `DisableRetry = true` hack, and remains cleanly extensible for future SQL or non-SQL `NEvo.Ddd.EventSourcing` / `NEvo.Orchestrating.EntityFramework` follow-ups — all without introducing a generic repository abstraction or distributed 2PC coordination.
2. **Testable without containers and without distorting production:** Model C uses standard EF Core Relational transaction APIs (`DbConnection`, `IDbContextTransaction`, `Database.UseTransactionAsync`) that execute real transactional rollbacks and multi-`DbContext` atomicity under `dotnet test` with SQLite in-memory while keeping SQLite quirks strictly confined to test fixtures.

3. **Still holds after the R7 implementation feedback:** All five refinements (R7.1–R7.5) are local changes to policy resolution or failure propagation inside Model C's SPI, and none favours Model A or B (see "Re-check after implementation feedback"). So the recommendation and D1 stand.

### Rejection rationale for alternatives

- **Why not Model A (`TransactionScope`):** Fails on multiple core requirements and constraints — forces consumers to disable EF Core connection retries (`ExampleApp` evidence), risks MSDTC promotion failures on multi-`DbContext` modular monoliths and non-Windows hosts, cannot proactively fail fast when non-enlisting stores execute outside `Transaction.Current`, lacks persistence checkpoints for read-your-own-writes, blocks synchronously on `Dispose()`, and cannot be meaningfully integration-tested with SQLite without containers.
- **Why not Model B (Single-`DbContext` UoW):** Clean for single-`DbContext` CRUD apps, but breaks NEvo's own modular-monolith design where each module owns its own `DbContext` (`docs/development/transaction-model.md:37`), weakens mid-handler read-your-own-writes for `AsNoTracking()`/read-model queries unless checkpoints are added anyway, and couples transactional policy orchestration to EF Core `TDbContext` (reducing forward compatibility with non-SQL `NEvo.Ddd.EventSourcing` stores).
