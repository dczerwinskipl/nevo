---
id: guides.repeatable-operations
type: product
title: Repeatable operations
status: current
summary: >
  End-to-end guide to opt-in repeatable user commands in NEvo: complete compiling setup,
  scope bindings, entity versions, transaction and refusal sequence, HTTP recovery codes,
  retention, cleanup, and a before/after consumer comparison.
read_when:
  - implementing a user command that can be safely repeated after a lost response
  - configuring AddOperations and AddEntityFrameworkOperations
  - understanding operation.malformed, operation.expired, operation.reused, and operation.try-again
  - combining repeatable operations with permissions, audit, and optimistic entity versions
related:
  - guides.commands
  - guides.authorization
  - guides.audit
  - development.messaging-pipeline
  - development.inbox-outbox
---

# Repeatable operations

## Goal

Let a caller safely repeat a write command when the HTTP response is lost, across multiple host
instances and restarts, with **at-most-once execution** per caller and operation identity — without
writing custom idempotency tables, pre-dispatch runners, or duplicate authorization/audit code.

## Prerequisites

- [`NEvo.Messaging`](../reference/packages/NEvo.Messaging.md) and [`NEvo.Messaging.Cqrs`](../reference/packages/NEvo.Messaging.Cqrs.md) for commands (`Command` / `Command<TResult>`), events, and `AddOperations()`.
- [`NEvo.Messaging.EntityFramework`](../reference/packages/NEvo.Messaging.EntityFramework.md) and [`NEvo.EntityFramework`](../reference/packages/NEvo.EntityFramework.md) for `IOperationDbContext`, `AddEntityFrameworkOperations<TDbContext>()`, transactions, and shadow entity versions (`HasVersion`, `RequireVersion`, `VersionOf`).
- [`NEvo.Messaging.Authorization`](../reference/packages/NEvo.Messaging.Authorization.md) and [`NEvo.Web.Authorization`](../reference/packages/NEvo.Web.Authorization.md) for `IOperationCaller` (registered by `AddMessageAuthorization()` using `Principal.ToKey()`), HTTP identity (`AddHttpIdentity()`), and message-level scope enforcement.
- [`NEvo.Messaging.Web`](../reference/packages/NEvo.Messaging.Web.md) for `MapCommandEndpoint<TCommand, TResult>` / `MapCommandEndpoint<TCommand>` and HTTP status mapping.
- Optional: [`NEvo.Audit.EntityFramework`](../reference/packages/NEvo.Audit.EntityFramework.md) and [`NEvo.Messaging.Audit`](../reference/packages/NEvo.Messaging.Audit.md) for audited commands (`[Audited]` or `AuditAllCommands`).

## Complete setup

A compiled, tested version of this vertical slice, divided into two modules with the
[layout of a module](../development/coding-conventions.md#layout-of-a-module), lives in
[`examples/Concepts/NEvo.Examples.Concepts`](../../examples/Concepts/NEvo.Examples.Concepts/README.md#repeatable-operations)
(`Refunds/`, `Accounts/` and `Hosts/RefundsHost.cs`) and is exercised over HTTP in
[`tests/NEvo.Examples.Concepts.Tests/RefundTests.cs`](../../tests/NEvo.Examples.Concepts.Tests/RefundTests.cs). It adds
scoped reads of the shop, a plain `RenameShop` command that needs none of this machinery, and a second `DbContext` for the
accounts that shares the connection.

The snippets below are the same slice in one application with one `DbContext`. They compile and run together. Besides the
packages above they use [`NEvo.Messaging.Ddd`](../reference/packages/NEvo.Messaging.Ddd.md) and
[`NEvo.Ddd.EntityFramework`](../reference/packages/NEvo.Ddd.EntityFramework.md) for the aggregate and its events
([domain-driven design](domain-driven-design.md)).

### 1. Define the aggregate, permission, and scope binding

The order has a rule that depends on its state and a consequence elsewhere, so it is an aggregate: it decides, and it raises
the domain event itself. Its refusals are values (`Refusal`); the domain knows no messaging and no authorization.

```csharp
using LanguageExt;
using NEvo.Ddd;
using static LanguageExt.Prelude;

public sealed record RefundApproved(Guid OrderId, decimal Amount) : IDomainEvent;

public sealed class Order : AggregateRoot<Guid>
{
    private Order() // for persistence
    {
    }

    private Order(Guid id, Guid shopId, decimal paidAmount) : base(id)
    {
        ShopId = shopId;
        PaidAmount = paidAmount;
    }

    public Guid ShopId { get; private set; }
    public decimal PaidAmount { get; private set; }
    public bool IsRefundApproved { get; private set; }

    public static Order Paid(Guid id, Guid shopId, decimal paidAmount) => new(id, shopId, paidAmount);

    public Either<Refusal, Unit> ApproveRefund(decimal amount)
    {
        if (IsRefundApproved)
            return new Refusal("refund.already-approved", "The refund was already approved.");
        if (amount <= 0)
            return new Refusal("refund.invalid-amount", "Refund amount must be positive.");
        if (amount > PaidAmount)
            return new Refusal("refund.more-than-paid", "Refund amount exceeds what was paid.");

        IsRefundApproved = true;
        Raise(new RefundApproved(Id, amount));
        return unit;
    }
}

public sealed class LedgerEntry
{
    public Guid Id { get; init; }
    public Guid OrderId { get; init; }
    public decimal Amount { get; init; }
}
```

```csharp
using NEvo.Authorization;

public static class ShopScope
{
    public static readonly ScopeDimension<Guid> Shop = new("shop");
}

public sealed class ApproveRefunds : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("refunds.approve", "Approve refunds").ScopedBy(ShopScope.Shop);
}

public sealed class RefundBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder bindings)
    {
        bindings.For<ApproveRefund>().Dimension(ShopScope.Shop, cmd => cmd.ShopId);
        bindings.For<Order>().Dimension(ShopScope.Shop, order => order.ShopId);
    }
}
```

### 2. Add the operations (and optional audit) table to the host `DbContext`

The operations table belongs to the host and **must share the same database connection and transaction**
as the business `DbContext`(s) whose changes it guards. Either implement `IOperationDbContext` on your
single `DbContext`, or on a dedicated host context sharing the same connection/store key.

```csharp
using Microsoft.EntityFrameworkCore;
using NEvo.Audit.EntityFramework;
using NEvo.EntityFramework;
using NEvo.Messaging.EntityFramework;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : DbContext(options), IOperationDbContext
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<OperationRow> Operations => Set<OperationRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>(order =>
        {
            order.HasKey(x => x.Id);
            order.Property(x => x.Id).ValueGeneratedNever();
            order.Property(x => x.ShopId);
            order.Property(x => x.PaidAmount);
            order.HasVersion(); // shadow concurrency version (NEvo.EntityFramework)
        });
        modelBuilder.Entity<LedgerEntry>(entry => entry.HasKey(x => x.Id));

        // Default schema is "nEvo"; pass a schema name to place Operations in a dedicated schema.
        modelBuilder.ApplyOperationConfiguration("operations");
        modelBuilder.ApplyNevoAudit("audit"); // required when AddEntityFrameworkLog<AppDbContext>() is enabled
    }
}
```

Generate a migration after adding `ApplyOperationConfiguration`. `OperationRow` properties are
internal to NEvo; application code never reads or writes `Operations` directly.

### 3. Declare the command, the integration event, and the handlers

Every repeatable command implements `IRepeatableMessage` (`Guid OperationId`), carries any scope
identifier needed by its permission binding, and (for updates/deletes) carries the `Guid Version`
the caller last saw. `IRepeatableMessage` is **only for single-handler messages** (commands, never
`Event` or multi-handler messages); startup validation rejects events or multi-handler repeatable types.

The handler puts the steps in order and holds no rule. It turns a `Refusal` into the exception, saves, and dispatches the
domain events of the order. A mapping makes the integration event of them, so every caller of `ApproveRefund` gets it.

```csharp
using LanguageExt;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Events;
using NEvo.Messaging.Operations;
using static LanguageExt.Prelude;

public sealed record ApprovedRefund(Guid Version);

[RequirePermission<ApproveRefunds>]
public sealed record ApproveRefund(
    Guid ShopId,
    Guid OrderId,
    decimal Amount,
    Guid Version,
    Guid OperationId) : Command<ApprovedRefund>, IRepeatableMessage;

public sealed record RefundWasApproved(Guid OrderId, decimal Amount) : Event;

public sealed class OrderNotFoundException(Guid orderId)
    : ResourceNotFoundException($"Order '{orderId}' was not found.");

[Audited("refunds.approve")]
public sealed class ApproveRefundHandler(AppDbContext db, IAuthorizer authorizer, IDomainEventDispatcher domainEvents, IAuditLog audit)
    : ICommandHandler<ApproveRefund, ApprovedRefund>
{
    public Task<Either<Exception, ApprovedRefund>> HandleAsync(
        ApproveRefund command, IMessageContext context, CancellationToken cancellationToken) =>
        // The scope id on the command is a caller claim: scope the read and filter by both scope id and entity id.
        authorizer.For<ApproveRefunds>().Query(db.Orders)
            .Where(x => x.ShopId == command.ShopId && x.Id == command.OrderId)
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new OrderNotFoundException(command.OrderId))
            .BindAsync(order => db.RequireVersion(order, command.Version))
            .BindAsync(order => order.ApproveRefund(command.Amount)
                .MapLeft(RefusalExtensions.ToException)
                .Map(_ => order))
            .BindAsync(order => SaveAsync(order, cancellationToken));

    private async Task<Either<Exception, ApprovedRefund>> SaveAsync(Order order, CancellationToken cancellationToken)
    {
        audit.Record(new AuditEvent("refund.approved", Target: $"order:{order.Id}"));
        await db.SaveChangesAsync(cancellationToken);

        return await domainEvents.DispatchAsync(order, cancellationToken)
            .MapAsync(_ => new ApprovedRefund(db.VersionOf(order)));
    }
}

public sealed class RefundWasApprovedHandler(AppDbContext db) : IEventHandler<RefundWasApproved>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        RefundWasApproved message, IMessageContext context, CancellationToken cancellationToken)
    {
        db.LedgerEntries.Add(new LedgerEntry { Id = Guid.NewGuid(), OrderId = message.OrderId, Amount = message.Amount });
        await db.SaveChangesAsync(cancellationToken);
        return unit;
    }
}
```

For a repeatable command without a result (such as a deletion), inherit `Command` and implement
`IRepeatableMessage`, return `Task<Either<Exception, Unit>>`, and map it with
`app.MapCommandEndpoint<DeleteShop>("/api/shops/delete").RequireAuthorization()` (answers `200` with `{}`).

### 4. Register services and map the endpoint in the host

```csharp
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Messaging.Handling;
using NEvo.Transactions;

var builder = WebApplication.CreateBuilder(args);

// 1. Database and shared transactions (enabling retry for transient lost races)
builder.Services.AddEntityFrameworkSharedConnection(_ => new SqlConnection(connectionString), "app");
builder.Services.AddTransactionalDbContext<AppDbContext>((_, connection, o) => o.UseSqlServer(connection), "app");
builder.Services.AddTransactionalExecution(o => o.DefaultStoreKey = "app");
builder.Services.AddTransactionalMessaging(o =>
{
    o.DefaultRetryMode = TransactionRetryMode.Enabled;
    o.Retry.RetryOnConcurrencyConflict = true;
});

// 2. Messaging, CQRS, events, repeatable operations (opt-in), and handler registration
builder.Services.AddMessages();
builder.Services.AddCommands();
builder.Services.AddEvents();
builder.Services.AddOperations(o => o.Retention = TimeSpan.FromDays(7)); // default is 7 days
builder.Services.AddEntityFrameworkOperations<AppDbContext>();
builder.Services.AddDomainEvents();
builder.Services.AddDomainEventCheck<AppDbContext>(); // nothing is committed with an event that was not dispatched
builder.Services.AddIntegrationEventMapping<Order, RefundApproved, RefundWasApproved>(e => new(e.OrderId, e.Amount));
builder.Services.Configure<MessageHandlerExtractorConfiguration>(o =>
{
    o.Handlers.Add(typeof(ApproveRefundHandler));
    o.Handlers.Add(typeof(RefundWasApprovedHandler));
});

// 3. Authentication & authorization: AddHttpIdentity() supplies the HTTP caller,
//    AddMessageAuthorization() enforces [RequirePermission<T>] and registers IOperationCaller (Principal.ToKey()).
builder.Services.AddAuthentication(/* your host's JWT / cookie / test scheme */);
builder.Services.AddAuthorization();
builder.Services.AddNevoAuthorization(auth => auth
    .AddPermission<ApproveRefunds>()
    .AddScopeBindings<RefundBindings>()
    .AddEntityFrameworkQueries()
    .UseLocalRoles(roles =>
    {
        roles.Role("shop-manager").Grants<ApproveRefunds>();
        roles.Assign(new Principal(PrincipalKind.User, "alice"), "shop-manager",
            a => a.Scope(ShopScope.Shop, shopId));
    })
    .AddHttpIdentity()
    .AddMessageAuthorization());

// 4. Optional: Audit (shares the "app" store)
builder.Services.AddNevoAudit(audit => audit
    .AddEntityFrameworkLog<AppDbContext>()
    .AddMessageAudit());

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();

// Endpoint: one line, no custom runner or error mapping needed.
app.MapCommandEndpoint<ApproveRefund, ApprovedRefund>("/api/refunds/approve").RequireAuthorization();
app.Run();
```

If any registered handler handles an `IRepeatableMessage` and `AddOperations()` was omitted,
host startup fails (`ValidateOnStart`).

### 5. Verify with a replay test

```csharp
[Fact]
public async Task ApproveRefund_SentTwice_ExecutesOnceAndReturnsIdenticalBytes()
{
    // Arrange: seed an order, read its shadow version, and build a UUIDv7 operation id
    var operationId = Guid.CreateVersion7(clock.GetUtcNow());
    var body = new { shopId, orderId, amount = 50m, version = seenVersion, operationId };

    // Act
    var first = await client.PostAsJsonAsync("/api/refunds/approve", body);
    var second = await client.PostAsJsonAsync("/api/refunds/approve", body);

    // Assert
    first.StatusCode.Should().Be(HttpStatusCode.OK);
    second.StatusCode.Should().Be(HttpStatusCode.OK);
    (await second.Content.ReadAsStringAsync()).Should().Be(await first.Content.ReadAsStringAsync());
}
```

## How an operation runs

Repeatable operations run at **stage 350** of both pipelines (`MessageProcessingStage.Operation = 350`
and `MessageProcessingHandlerStage.Operation = 350`):

```mermaid
sequenceDiagram
  participant Client
  participant Pipeline as NEvo Pipeline
  participant DB as Host Database
  participant Handler
  Client->>Pipeline: Command with scope id, Version, OperationId (UUIDv7)
  Pipeline->>Pipeline: Stage 350 (msg): valid UUIDv7 and not > 1 day in future? Else 400 operation.malformed
  rect rgba(128,128,128,0.15)
    Note over Pipeline,Handler: Shared transaction (stages 400 retry, 500 transaction)
    Pipeline->>Pipeline: Stage 150 (handler): open audit entry (if audited)
    Pipeline->>Pipeline: Stage 200 (handler): enforce permission on command, else 403
    Pipeline->>Pipeline: Stage 350 (handler): verify binding & caller, check age (else 409 operation.expired)
    Pipeline->>DB: Insert (Caller, OperationId, Fingerprint, ExpiresAt). Concurrent identical request waits on PK lock
    Note over Pipeline,DB: Already stored: replay result/refusal (no handler, no audit), or 409 operation.reused
    Pipeline->>Handler: Execute handler (load in scope, RequireVersion, business rules, SaveChanges)
    Pipeline->>DB: Store serialized result + commit audit & business changes together
  end
  alt Final refusal (MessageRefusedException or OutdatedVersionException)
    Pipeline->>DB: After rollback, in a separate 5s transaction: record refusal (or adopt competing same-fingerprint outcome)
  end
  Pipeline->>Client: HTTP answer
```

### Key rules

- **Single-handler messages only.** `IRepeatableMessage` is for single-handler commands. Registering
  an `Event` or a message with more than one handler as `IRepeatableMessage` fails startup validation.
- **Permission before lookup.** Authorization (handler stage 200) always runs before operation age or
  store lookup (handler stage 350). An unauthorized caller gets `403` and learns nothing about whether
  the entity or operation exists, even when replaying after losing permission.
- **Scoped permission binding is mandatory.** Because a replay answers from the operation store without
  invoking the handler, every scoped `[RequirePermission<T>]` on a repeatable command must have a
  `For<TCommand>()` scope binding. A missing binding fails with an error naming the command and the
  permission.
- **Fingerprint.** Computed as SHA-256 of the message type name and all public readable properties and
  fields (including runtime types of nested polymorphic values and tuples), excluding `IMessage.Id` and
  `IMessage.CreatedAt`. Sending the same `OperationId` with any other field (including another scope id,
  version, payload, or command type) is refused with `409 operation.reused` while keeping the original
  outcome intact.
- **Caller isolation.** Keys are `(Principal.ToKey(), OperationId)`, stored in the EF store as a
  case-sensitive SHA-256 hash so callers of any length or casing (`user:Abc` vs `user:abc`) never collide.
- **Shared transaction required — must own its transaction.** `EntityFrameworkOperationStore` fails with
  `TransactionGuaranteeException` when no transaction is active or when the active transaction belongs to
  another store/connection. Dispatching a top-level `IRepeatableMessage` inside an external transaction
  (such as `ITransactionalExecutor.ExecuteAsync`) also fails with `TransactionGuaranteeException`, because
  the command must own its transaction so outcomes commit atomically and refusals can be recorded after
  rollback.
- **Nested messages.** Only an `IRepeatableMessage` sent by a handler inside **another message's** active
  transaction passes through as an ordinary message; the outer message is the operation boundary.
- **No persistent pending state.** Only committed successes and post-rollback final refusals remain in
  `Operations`. A rolled-back transient error, `404` (`ResourceNotFoundException`), or crashed host leaves
  no row; the caller may retry with the same `OperationId`.
- **Final refusals and competing outcomes.** After a rollback caused by `MessageRefusedException` or
  `OutdatedVersionException`, message stage 350 records the refusal in a separate transaction with a
  5-second timeout. If a concurrent copy committed first:
  - Same fingerprint: the caller receives that committed outcome.
  - Different fingerprint: the caller receives its own refusal.
  - Refusal write fails or times out: the refusal is still returned and the next try is judged anew.
- **Audit silence on replay.** Replaying a stored success or refusal writes no audit record and tags
  `Activity.Current` with `nevo.operation.replayed = true`. Refused `operation.expired` and
  `operation.reused` requests leave one `Failed` audit record; `operation.malformed` leaves none; a
  replay by a caller who lost permission leaves one `Denied` record.

## HTTP answers and recovery

| Condition | HTTP status | `nevoCode` | Stored? | Caller action |
|---|---|---|---|---|
| Completed (first run or replay) | `200` | — | Yes (with change) | Use returned JSON (identical bytes on replay) |
| Invalid or > 1 day future `OperationId` | `400` | `operation.malformed` | No | Generate a valid UUIDv7 and send a new request |
| Missing permission (including after revocation) | `403` | — | No | Do not retry without access |
| Entity missing or outside claimed scope | `404` | — | No | Refresh state |
| Stale client version (`OutdatedVersionException`) | `409` | `concurrency-conflict` | Yes (post-rollback) | Reload current version; start a new operation |
| Business refusal (`MessageRefusedException`) | `409` | `<handler code>` | Yes (post-rollback) | Start a new operation with a new `OperationId` |
| Same `OperationId` with different payload/type | `409` | `operation.reused` | No (keeps original) | Generate a new `OperationId` |
| `OperationId` older than `Retention` | `409` | `operation.expired` | No | Reload state; start a new operation |
| Exhausted concurrency retries or DB timeout | `503` | `operation.try-again` | No | Retry with the **same** `OperationId` and payload |
| Lost commit response / unexpected server error | `500` | — | Committed if DB committed | Retry with the **same** `OperationId` and payload |

Only `IRepeatableMessage` receives `503 operation.try-again` for exhausted concurrency retries or
database timeouts. Ordinary commands keep `409 concurrency-conflict` and `500`.

## Retention, cleanup, and disclosure

- **UUIDv7 age.** `OperationId` must be a UUID version 7 (RFC 9562). Requests with a timestamp older
  than `OperationOptions.Retention` (default 7 days) are refused with `409 operation.expired` even
  after their row has been deleted. Timestamps more than 1 day in the future are refused with
  `400 operation.malformed`.
- **Bounded hourly cleanup.** `AddEntityFrameworkOperations<TDbContext>()` registers a hosted service
  that runs once per hour, deleting rows whose `ExpiresAt` (`max(idTimestamp, now) + Retention`) is
  more than **1 hour** in the past, in batches of **500**, each batch in its own transaction on the
  store under which `TDbContext` is registered. Multiple host instances can run cleanup concurrently.
  If cleanup is delayed or stopped, expiry remains enforced by the UUIDv7 timestamp.
- **Security: results must remain safe to disclose throughout retention.** The serialized JSON result
  is stored for the full retention window and returned unchanged on any authorized replay during that
  period. Never return secrets, tokens, one-time credentials, or sensitive snapshots that a caller
  must not see again later in a repeatable command's `TResult`; prefer minimal confirmations such as
  the new entity version (`new ApprovedRefund(db.VersionOf(order))`).

## Before and after (consumer comparison)

| Concern | Before (custom pre-pipeline runner) | After (`AddOperations`) |
|---|---|---|
| Endpoint | Custom `MapPost` reading user, opening scope, calling runner, mapping errors | `app.MapCommandEndpoint<TCommand, TResult>(route).RequireAuthorization()` |
| Command result | Scoped ambient object (`CurrentOperation.Made(version)`) | Direct return value `Command<TResult>` |
| Entity version | Domain `int Version` maintained in every aggregate method + manual `catch (DbUpdateConcurrencyException)` | Shadow `HasVersion()`, `db.RequireVersion(entity, cmd.Version)`, `db.VersionOf(entity)` |
| Permission & audit | Checked in runner before pipeline, causing double checks or missing/duplicate audit rows | Checked once in pipeline stages 150 and 200; replays are silent in audit |
| Idempotency table & cleanup | Per-module `UserOperations` table, custom runner, custom cleanup service | Host-level `IOperationDbContext` + `ApplyOperationConfiguration` + built-in hourly cleanup |
| Pending state | Persistent `Open` row requiring crash recovery | No persistent pending state; single transactional claim rolls back on crash |

## Compatibility

- **Opt-in.** Without `AddOperations()`, existing commands, queries, events, inbox, and outbox
  behave identically.
- **Pipeline stages.** Stage `350` is now named by `MessageProcessingStage.Operation` and
  `MessageProcessingHandlerStage.Operation`. Custom middleware registered at `350` runs adjacent to
  them; choose a distinct order if relative placement matters.
- **Audit.** Audit suppresses records only for replayed repeatable operations; non-repeatable
  commands are unaffected.

## Related

- [Commands](commands.md), [Authorization](authorization.md), [Audit](audit.md)
- [Inbox and outbox](../development/inbox-outbox.md#inbox-vs-repeatable-operations)
- [Messaging pipeline](../development/messaging-pipeline.md), [Failure semantics](../development/failure-semantics.md)
