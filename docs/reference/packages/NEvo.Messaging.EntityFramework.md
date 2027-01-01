---
id: packages.nevo-messaging-entityframework
type: reference
title: NEvo.Messaging.EntityFramework
status: current
dependencies:
  - NEvo.Messaging
  - NEvo.EntityFramework
summary: >
  EF transaction adapter, inbox, outbox and outbox delivery stores, registration and schema migration.
read_when:
  - inspecting NEvo.Messaging.EntityFramework inbox/outbox EF implementation
---

# NEvo.Messaging.EntityFramework

## Purpose

`NEvo.Messaging.EntityFramework` provides `IMessageInbox`/`IMessageOutbox`
implementations backed by EF Core, for the opt-in idempotency/transactional-publishing
patterns described in `docs/development/inbox-outbox.md`.

## When to use

Use the adapter for local EF transactions, inbox storage or outbox storage.
See the [setup guide](../../usage/inbox-outbox.md).

## When not to use

Skip this package for messaging without EF persistence.

## Responsibilities

- `EntityFrameworkMessageInbox` — implements `IMessageInbox` against
  `IInboxDbContext` (`InboxProcessedMessages`, `InboxProcessedHandlers` tables).
- `EntityFrameworkMessageOutbox` — implements `IMessageOutbox` against
  `IOutboxDbContext` (`OutboxMessages` table), including the partition-filtered query
  path described in `docs/development/inbox-outbox.md` under “Saving and reading envelopes”.
- The storage of the [outbox delivery](#outbox-delivery-storage), against the same `IOutboxDbContext`, and its
  [registration](#outbox-delivery).
- `EntityFrameworkOperationStore` — implements `IOperationStore` against `IOperationDbContext` (`Operations` table)
  with bounded hourly cleanup (`AddEntityFrameworkOperations<TDbContext>()`), for [repeatable operations](../../usage/repeatable-operations.md).
- EF model configuration helpers (`ApplyInboxConfiguration`, `ApplyOutboxConfiguration`, `ApplyOperationConfiguration`)
  for a consumer's `DbContext.OnModelCreating`.

## Dependencies

Depends on `NEvo.Messaging` and `NEvo.EntityFramework`. The application supplies the relational provider.

## Public surface

Grounded directly in `src/NEvo.Messaging.EntityFramework/*.cs`.

```csharp
public interface IInboxDbContext : IDbContext
{
    DbSet<InboxProcessedMessage> InboxProcessedMessages { get; }
    DbSet<InboxProcessedHandler> InboxProcessedHandlers { get; }
}

public interface IOutboxDbContext : IDbContext
{
    DbSet<OutboxMessage> OutboxMessages { get; }
}

public interface IOperationDbContext : IDbContext
{
    DbSet<OperationRow> Operations { get; }
}

public sealed class OperationRow { /* internal fields read by the operation store alone */ }

// NEvo.Messaging.EntityFramework
public static ModelBuilder ApplyOperationConfiguration(this ModelBuilder modelBuilder, string? schema = null);

// Microsoft.Extensions.DependencyInjection
public static IServiceCollection AddEntityFrameworkOperations<TDbContext>(this IServiceCollection services)
    where TDbContext : DbContext, IOperationDbContext;
```

`AddEntityFrameworkOperations<TDbContext>()` registers `IOperationDbContext`, `IOperationStore`, and an hourly
hosted cleanup service (batches of 500, each in its own transaction, removing rows whose `ExpiresAt` is more than
one hour in the past). `ClaimAsync` and `SetResultAsync` require an active transaction shared with `IOperationDbContext`
and fail with `TransactionGuaranteeException` if missing or on another store. See
[Repeatable operations](../../usage/repeatable-operations.md).

```csharp
public static class ModelBuilderExtensions // in Configurations namespace
{
    public static ModelBuilder ApplyInboxConfiguration(this ModelBuilder modelBuilder, string schema = "nEvo");
    public static ModelBuilder ApplyOutboxConfiguration(this ModelBuilder modelBuilder, string schema = "nEvo");
}

public static class MigrationBuilderExtensions // in the package namespace
{
    public static MigrationBuilder UpgradeNevoOutbox(this MigrationBuilder migrationBuilder, string schema = "nEvo", bool clusteredByOrder = false);
}
```

`OutboxMessage` has the primary key `MessageId` and `Receiver`, and these columns beside the envelope and `Partition`:

| Property | Meaning |
|---|---|
| `Receiver` | Who the row is for. Empty for an application that delivers by itself, which is every row `IMessageOutbox` saves |
| `Order` | Stored in the column `Sequence`. Set by the application when the object is created; rising within a process |
| `Status` | `Created`, `Published`, `Failed` (set aside) or `Discarded` |
| `Attempts`, `Deferrals` | Delivery failures that count, and that do not |
| `NextAttemptAt`, `LastError` | When to try again, and why the last try failed |
| `LeaseId`, `LeasedUntil` | Who has taken the row and until when, in UTC |

The worker of the [outbox delivery](#outbox-delivery) sends the rows that have a receiver. With `AddOutbox()` alone the
package sends nothing: the application's publisher changes `Status`, or calls the [delivery storage](#outbox-delivery-storage).

`UpgradeNevoOutbox` upgrades the table of the former mapping; see
[Upgrading the outbox table](#upgrading-the-outbox-table).

`GetMessagesToPublishAsync` reads `Created` rows without a receiver, ordered by `Order` then `MessageId`.
The EF store round-trips JSON headers and stages writes until an enlisted flush.
`EntityFrameworkMessageOutbox` strips reserved headers (`nevo-auth-*`; see
`NEvo.Messaging`) on save and again on restore, so rows persisted earlier cannot leak them.

## Configuration

```csharp
services.AddTransactionalMessaging();
services.AddEntityFrameworkMessageTransactions<MyDbContext>();
services.AddInbox(o => o.EnableHandlerLevel = true);
services.AddEntityFrameworkInbox<MyDbContext>();
services.AddEntityFrameworkOutbox<MyDbContext>();
services.AddOutbox();
```

The generic transaction helper forwards to `AddEntityFrameworkTransactions<TDbContext>()`
(`NEvo.EntityFramework`), which registers the coordinator, `EfTransactionProvider` and
`ITransactionalExecutor`, and then adds the messaging participation (inbox and outbox enlistment).
Use the non-generic overload for [shared connections](../../usage/choosing-packages.md).
Both EF store helpers use `TryAddScoped` for the stores and context interface.
`AddEntityFrameworkOutbox` registers `IMessageOutbox` and `IOutboxDeliveryStore`.

Call the model extensions in `OnModelCreating`.

Both methods take an optional `schema` parameter (default `"nEvo"`; null, empty or whitespace
throws `ArgumentException`) that sets the schema of the inbox and outbox tables, e.g.
`modelBuilder.ApplyInboxConfiguration("messaging")`. Changing it on an existing database requires
a migration that moves the tables to the new schema.

```csharp
public class MyDbContext(DbContextOptions options) : DbContext(options), IInboxDbContext, IOutboxDbContext
{
    public DbSet<InboxProcessedMessage> InboxProcessedMessages => Set<InboxProcessedMessage>();
    public DbSet<InboxProcessedHandler> InboxProcessedHandlers => Set<InboxProcessedHandler>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyInboxConfiguration().ApplyOutboxConfiguration();
    }
}
```

## Outbox delivery

```csharp
services.AddEntityFrameworkOutboxDelivery<MyDbContext>(o => o
    .Route(typeof(ReservationCancelled), "availability", "billing"));
```

It replaces `AddOutbox()` and `AddEntityFrameworkOutbox<TDbContext>()`: it registers the stores and a publish strategy that
stores one row per receiver and then runs the handlers of this host, as described in
[publishing to several receivers](NEvo.Messaging.md#publishing-to-several-receivers-nevomessagingoutbox). The transaction, event
and context registrations stay as above.

A hosted service sends the stored rows, one loop per registered
[`IOutboxTransport`](NEvo.Messaging.md#delivery-of-the-outbox-nevomessagingoutbox), by the rules described there. The package
brings no transport: register one per receiver, with any lifetime. `GetMessagesToPublishAsync` does not return rows with a receiver.

```csharp
services.AddScoped<IOutboxTransport, AvailabilityTransport>();   // Receiver => "availability"
```

The application also needs `AddMessages()` (each message is sent with its own message context) and logging. The worker logs
a set-aside event as an error and, once at start, the waiting rows whose receiver has no transport as a warning. A missing
table or a database that is down is logged; the worker pauses and goes on, and the host keeps running.

- An own `IExternalMessagePublishStrategy` or `IOutboxDeliveryStore` that is registered first is kept. The order of this call,
  `AddOutbox()` and `AddEntityFrameworkOutbox<TDbContext>()` does not matter.
- The host does not start when `LeaseDuration`, `BatchSize` or `MaxAttempts` is not positive, when the primary key of
  `OutboxMessage` in the model is not `MessageId` and `Receiver`, when an event is routed to a receiver without a transport, or
  when a receiver has more than one (`OptionsValidationException`).

## Outbox delivery storage

The EF implementation of [`IOutboxDeliveryStore`](NEvo.Messaging.md#outbox-delivery-storage-nevomessagingoutbox) supports SQL
Server and SQLite. Its rules are described there. The [outbox delivery](#outbox-delivery) saves through it. Its worker takes and settles
the rows; an application that delivers by itself can call the same methods.

- Every call joins the active EF transaction, as the outbox does. Without one, each change is committed at once. A worker calls
  `LeaseAsync` and the settling methods outside a transaction, so that other workers see the lease.
- A row is taken with a conditional update, so several workers can run. `LeaseAsync` can return fewer rows than asked for while
  others take rows.
- The time comes from the `TimeProvider` of the container, or `TimeProvider.System`. Use synchronized clocks on all instances:
  a clock that is ahead by more than the lease takes rows that another instance still sends.
- A lease that ended can be taken again. Until then its holder can still settle the row.
- On SQL Server, set `READ_COMMITTED_SNAPSHOT ON`. EF Core turns it on for a database that it creates; otherwise it is off.
  With it off, publishers, workers and an operator at the same time can deadlock, and a call of the store returns `Left` with
  error 1205. Such a `Left` is temporary and the call can be repeated.
- `LeaseAsync` takes the rows one by one. Outside a transaction, a failure after the first taken row is logged as a warning
  and the call returns the rows taken so far, so that no lease is left that nobody knows. A failure before that, and every
  failure inside a transaction, is a `Left`.

## Breaking changes and migration

| Previous API or mapping | Upgrade action |
|---|---|
| `TransactionScopeMessageProcessingMiddleware` | Use `AddTransactionalMessaging()` and `AddEntityFrameworkMessageTransactions<TDbContext>()`. Remove the Aspire SQL Server `DisableRetry = true` workaround. |
| `ThreadingOptions` and `ForceSingleThread()` | Sequential events are the default. Opt into parallel execution with `[EventExecution(EventExecutionMode.Parallel)]`. |
| Manual inbox middleware and outbox store registration | Use `AddInbox()`, `AddEntityFrameworkInbox<TDbContext>()` and `AddEntityFrameworkOutbox<TDbContext>()`. Add `AddOutbox()` for external publishing through the store. |
| `NEvo.Messaging.EntityFramework.IDbContext` | Import `NEvo.EntityFramework.IDbContext`. Custom implementations must expose `Database` and `ChangeTracker`. |
| Synchronous inbox checks and bare `Unit` writes | Await `IsAlreadyProcessedAsync` and `RegisterProcessedAsync`. Pass the cancellation token and handle `Either` failures. |
| Streaming outbox reads and bare `Unit` writes | Await `GetMessagesToPublishAsync` for an `Either` containing a list and `SaveMessageAsync` for an `Either` containing `Unit`. Forward cancellation to both. |
| Static calls to `Configurations.ServiceCollectionExtensions` | Use `Configurations.ModelBuilderExtensions`. Extension method syntax is unchanged. |
| Public `TransactionExecutionContext` | Removed; the engine scope tree is the only holder. Use `context.GetTransactionContext()` or the scoped `ITransactionContext`. |
| `EfMessagingTransactionProvider` | Now `NEvo.EntityFramework.Transactions.EfTransactionProvider`, registered by `AddEntityFrameworkTransactions<TDbContext>()`. Registration through `AddEntityFrameworkMessageTransactions<TDbContext>()` is unchanged. |
| Custom `ResolvedTransactionPolicy` | Renamed `NEvo.Transactions.TransactionPolicy`. Leave `RetryMode` at `Default` to inherit configuration. Explicit `Disabled` overrides it. |
| 1024-character `OutboxMessage.Headers` and SQL Server clustering in base mappings | **Add an EF migration** for unbounded headers and review the physical indexes before applying it. |
| Outbox table with one row per message, ordered by a database number | **Add an EF migration** with `UpgradeNevoOutbox()`; see [Upgrading the outbox table](#upgrading-the-outbox-table). Code that finds a row by `MessageId` alone, or reads the column `Order` with SQL, changes too. |

To retain the previous SQL Server layout, add this in `OnModelCreating`.
Apply **both** the nonclustered primary keys and the clustered secondary indexes
after the base mappings, before generating the migration.

```csharp
modelBuilder.ApplyInboxConfiguration();
modelBuilder.ApplyOutboxConfiguration();

modelBuilder.Entity<InboxProcessedMessage>(builder =>
{
    builder.HasKey(x => x.MessageId).IsClustered(false);
    builder.HasIndex(x => x.ProcessedAt).IsClustered();
});
modelBuilder.Entity<InboxProcessedHandler>(builder =>
{
    builder.HasKey(x => new { x.MessageId, x.HandlerKey }).IsClustered(false);
    builder.HasIndex(x => x.ProcessedAt).IsClustered();
});
modelBuilder.Entity<OutboxMessage>(builder =>
{
    builder.HasKey(x => new { x.MessageId, x.Receiver }).IsClustered(false);
    builder.HasIndex(x => new { x.Status, x.Partition, x.Order }).IsClustered();
});
```

With this layout, pass `clusteredByOrder: true` to `UpgradeNevoOutbox`. **An older
block with `HasKey(x => x.MessageId)` for `OutboxMessage` has to be corrected:** it
sets the key back to the message alone, and the first event for two receivers then
fails. The blocks for the inbox have not changed. Without these overrides, the
generated SQL Server migration makes the primary keys clustered and drops the
clustered secondary indexes. Inspect the migration before deployment.

### Upgrading the outbox table

The outbox table can hold one row per receiver of a message, and it keeps the order
of publishing. Every application with an outbox needs this migration.

1. Correct your own mapping of `OutboxMessage`: a `HasKey(x => x.MessageId)` (see the
   block above), and on SQLite any value generator or `ValueGeneratedOnAdd` for `Order`.
2. Update the package and run `dotnet ef migrations add UpgradeOutbox`.
3. Replace the generated operations on `OutboxMessages` with `UpgradeNevoOutbox()`, and
   let `Down` throw. Keep the generated model snapshot, and any operation on another
   table. The generated operations for this table cannot be applied on SQL Server,
   because EF cannot remove the identity from a column.
4. Stop the old version before you migrate. It writes to the column `Order`, which no
   longer exists.

```csharp
using NEvo.Messaging.EntityFramework;

public partial class UpgradeOutbox : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.UpgradeNevoOutbox();   // clusteredByOrder: true for the SQL Server layout above

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The outbox upgrade cannot be undone.");
}
```

Pass `schema:` when you passed one to `ApplyOutboxConfiguration`. The method adds the
new columns, copies `Order` to the column `Sequence`, gives the existing rows an empty
receiver, and replaces the primary key and the indexes. Rows keep their state and
order, and new rows come after them. There is no way back once a message has rows for
several receivers.

- It supports SQL Server and SQLite; for another provider it throws `NotSupportedException`.
- It expects the key and index names that the former mapping created
  (`PK_OutboxMessages`, `IX_OutboxMessages_Status_Order`,
  `IX_OutboxMessages_Status_Partition_Order`).
- On SQLite, EF rebuilds the table from the target model of the migration.

## Inbox and transactions on another connection

| # | Active EF transaction and inbox context | Result |
|---|---|---|
| 1 | No EF transaction is active | The inbox checks and saves on its own |
| 2 | The context uses the same `DbConnection` object as the transaction, whatever store it is registered for | It joins and deduplicates |
| 3 | Another connection, and the context is registered for **another store** than the transaction | It takes no part: nothing is checked or written |
| 4 | Another connection, and the context is registered for the store of the transaction, or for none | `TransactionGuaranteeException`, and the transaction rolls back |

**A message in row 3 is not deduplicated**, at the message level and at the handler level: a second delivery runs its handler
again, because a row on another connection cannot commit together with the changes. An example is an inbox in the business
database and a command of embedded [`NEvo.Iam`](NEvo.Iam.md) in another one. The **outbox** does not have this rule: a context
that cannot join is always rejected. See [the internals](../../development/inbox-outbox.md#the-inbox-and-a-transaction-on-another-connection).

## Limitations

Writes use partition zero. Provide a publisher. `GetMessagesToPublishAsync` takes no lock, so competing readers need their own,
or the leases of the [delivery storage](#outbox-delivery-storage) with the empty receiver.
See [inbox and outbox guarantees](../../development/inbox-outbox.md).

## Related packages

- [`NEvo.Messaging`](NEvo.Messaging.md) — the package this one extends; provides the
  `IMessageInbox`/`IMessageOutbox` contracts implemented here.
- [NEvo.EntityFramework](NEvo.EntityFramework.md) supplies the EF coordinator and `IDbContext`.

## Examples and tests

See `tests/NEvo.Messaging.EntityFramework.Tests/TransactionScenarioTests.Events.cs`
and, for the inbox and the outbox delivery in a running application,
`examples/BookingSystem/NEvo.Booking.ServiceHosting/ServiceMessaging.cs`.
