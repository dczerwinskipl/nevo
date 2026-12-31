---
id: guides.inbox-outbox
type: product
title: Inbox/outbox
status: current
summary: >
  Enabling idempotent message processing and transactional publish in your own
  handler, with EF registration, redelivery behavior, delivery of events to other
  hosts and schema migration.
read_when:
  - enabling transactional outbox or idempotent inbox in a service
  - delivering events to other hosts, or finding, repeating and discarding undelivered events
---

# Inbox/outbox

## Goal

Make your own handler idempotent (safe to process the same message twice) and/or
publish messages transactionally alongside your handler's own state change.

## Prerequisites

- [`NEvo.Messaging.EntityFramework`](../reference/packages/NEvo.Messaging.EntityFramework.md)
  referenced.
- `NEvo.Messaging.Cqrs` for `AddCommands()` in this example and a relational EF provider.
- A `DbContext` you control, to implement `IInboxDbContext`/`IOutboxDbContext` against.

## Steps

### 1. Wire your `DbContext`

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

By default the inbox and outbox tables live in the `nEvo` schema. Pass a different one with
`ApplyInboxConfiguration("messaging")` / `ApplyOutboxConfiguration("messaging")`. Changing the schema on an
existing database requires a migration that moves the tables.

### 2. Register the pipeline and EF stores

For one context, start with the application's usual scoped `AddDbContext<MyDbContext>`
or Aspire registration. Import `Microsoft.Extensions.DependencyInjection`.

```csharp
services.AddMessages().AddCommands().AddEvents();
services.AddTransactionalMessaging();
services.AddEntityFrameworkMessageTransactions<MyDbContext>();
services.AddInbox(o => o.EnableHandlerLevel = true);
services.AddEntityFrameworkInbox<MyDbContext>();
services.AddEntityFrameworkOutbox<MyDbContext>();
services.AddOutbox();
```

The EF helpers supply scoped storage. `AddInbox` enables deduplication.
`AddOutbox` registers the default external publish strategy. Omit that last call
when using the store directly or providing another external strategy. With `AddOutbox()`
an event is stored instead of running its handlers here, and your own publisher sends it.
To have NEvo send it, see [Deliver events to other hosts](#deliver-events-to-other-hosts).

### 3. Choose redelivery behavior

**On root event redelivery, the inbox skips a committed sequential `RequiresNew`
handler only when `InboxOptions.EnableHandlerLevel = true`.** The default is
`false`. If a sibling fails, the root event rolls back its message inbox row,
so the successful handler runs again by default. Enabling handler records saves
the handler key with its independent commit.

- `EnableMessageLevel = true` checks `MessageId` for commands and sequential events.
  Success registers the message after processing. Result messages (`IMessage<TResult>`,
  including queries) bypass the inbox.
- `ParallelEventMode = ParallelEventInboxMode.HandlerLevelOnly` skips the message
  check and tracks each handler by `(MessageId, HandlerKey)` even when
  `EnableHandlerLevel` is false. Redelivery skips recorded successes and retries
  missing handlers. Use `RequiresNew` for atomic per-handler writes. The default
  `Suppress` gives only best-effort deduplication. `Disabled` bypasses both checks.
- `RequireTransaction = true` enforces middleware ordering when transactions are
  registered. It allows non-transactional processing and does not open a transaction.

### What the inbox guarantees

1. **Detection.** A committed key makes the check succeed as a duplicate. Middleware
   skips the work and returns success.
2. **Execution.** Two concurrent deliveries can both pass the check and run the handler.
3. **Commit.** EF flushes the inbox key immediately inside the enlisted transaction.
   A competing insert for the same key can return `Left(DuplicateMessageProcessingException)`.
   The losing transaction rolls back its business changes and outbox rows.
4. **External effects.** HTTP calls and direct broker sends can happen twice.
   Use downstream idempotency keys or stage delivery in the outbox.

### Several databases in one host

The inbox belongs to one `DbContext`. What it does depends on the transaction in which a message runs:

| # | Active EF transaction and inbox context | Result |
|---|---|---|
| 1 | No EF transaction is active | The inbox checks and saves on its own |
| 2 | The context uses the same `DbConnection` object as the transaction, whatever store it is registered for | It joins and deduplicates |
| 3 | Another connection, and the context is registered for **another store** than the transaction | It takes no part: nothing is checked or written |
| 4 | Another connection, and the context is registered for the store of the transaction, or for none | `TransactionGuaranteeException`, and the transaction rolls back |

**A message in row 3 is not deduplicated:** a second delivery runs its handler again. The inbox row and the changes would have
to commit together, and two connections cannot do that. This is what happens to the commands of embedded
[`NEvo.Iam`](../reference/packages/NEvo.Iam.md) when the inbox is in your business database; your own commands are still
deduplicated. Make such a handler safe to repeat, or keep its state in the database of the inbox.

Row 4 is a configuration mistake: register the context for the store it really belongs to. The **outbox** does not have
row 3: a context that cannot join the transaction is always rejected, because a message that was left out would be lost.

### Saving and reading envelopes

`SaveMessageAsync` stages the row in an active enlisted EF transaction. The next
flush (including a nested dispatch checkpoint or the pre-commit checkpoint) writes
it alongside business changes. Only commit makes it durable. Outside a transaction
EF saves immediately. A persistence failure marks an active transaction rollback-only.

EF serializes the string header dictionary as JSON using `System.Text.Json`.
`GetMessagesToPublishAsync` restores `MessageContextHeaders` with the message ID,
type, payload and partition key. Blank legacy headers become empty headers.
Malformed JSON fails the batch with `Left`. Reads select `Created` rows without a
receiver by `Order`, then `MessageId`, optionally filtering by partition.
`SaveMessageAsync` writes partition zero and an empty receiver. For such rows, supply your
own publisher and coordinate readers to avoid duplicate sends.

`Order` is set when the row is created. It rises within a process, also within one
transaction; between instances it is only as exact as their UTC clocks.

Forward the `CancellationToken` to every store call. Both `IMessageInbox` overload
pairs return `Task<Either<Exception, bool>>` for `IsAlreadyProcessedAsync` and
`Task<Either<Exception, Unit>>` for `RegisterProcessedAsync`. The middleware handles
these calls. To save directly, return the write result from a unit handler.

```csharp
return await messageOutbox.SaveMessageAsync(envelope, cancellationToken);
```

For polling, await `GetMessagesToPublishAsync(50, cancellationToken: cancellationToken)`
and handle `Left` before enumerating the `Right` list of `MessageEnvelopeDto`.
See the [full contracts](../development/inbox-outbox.md).

## Deliver events to other hosts

With the outbox delivery, one published event runs the handlers of this host and is also sent to other hosts.
A background worker sends the stored rows; you write no publisher.

### 1. Register the delivery

The sender needs the `DbContext` of step 1, the [upgraded table](#upgrading-the-outbox-table) if it already had one,
logging, and [`NEvo.Messaging.Web`](../reference/packages/NEvo.Messaging.Web.md) for REST:

```csharp
builder.Services.AddMessages().AddCommands().AddEvents();
builder.Services.AddTransactionalMessaging();
builder.Services.AddEntityFrameworkMessageTransactions<MessagingDbContext>();

builder.Services.AddEntityFrameworkOutboxDelivery<MessagingDbContext>();
builder.Services.AddRestEventReceiver(o => { o.Name = "availability"; o.BaseAddress = availability; },
    typeof(ReservationCancelled), typeof(PeriodGivenUp));
```

`AddEntityFrameworkOutboxDelivery` takes the place of `AddOutbox()` and `AddEntityFrameworkOutbox<TDbContext>()`.
`BaseAddress` is the address of the receiver's message endpoints **with a trailing slash**, for example
`https://availability.internal/internal/messages/`. Authentication is set on the same options
(`AuthenticationStrategy`). For client credentials, read the
[known issue](../project/known-issues.md#client-credentials-authentication-configured-through-options-hangs-the-client) first:
resolve `IHttpClientServiceFactory` only when a message is sent, or the client hangs.

The receiver needs the inbox, because an event can arrive more than once:

```csharp
builder.Services.AddMessages().AddCommands().AddEvents();
builder.Services.AddTransactionalMessaging();
builder.Services.AddEntityFrameworkMessageTransactions<MessagingDbContext>();
builder.Services.AddEntityFrameworkInbox<MessagingDbContext>();
builder.Services.AddInbox();

app.MapMessagesEndpoints(o => o.RejectEventsWithoutHandler = true);
```

Protect that endpoint as for commands. By default an event without a handler counts as delivered;
`RejectEventsWithoutHandler` answers with a failure instead, so a wrong route shows at the sender. A host with several
modules maps the endpoint once for all of them
([a host with several modules](cross-service-messaging.md#a-host-with-several-modules)).

### 2. Routes

`AddRestEventReceiver` routes its event types to the receiver of that name. A route can also be added by hand, for
[a transport of your own](../development/transport-development.md#a-transport-for-outbox-events):

```csharp
builder.Services.AddEntityFrameworkOutboxDelivery<MessagingDbContext>(o => o
    .Route(typeof(ReservationCancelled), "availability", "billing"));
```

- A route is for exactly that type, not for derived types. Further calls add receivers.
- The host does not start when a routed receiver has no transport, or has two.
- Each receiver gets its own row, with its own attempts, and its own delivery loop.

| Published event | With the delivery registered |
|---|---|
| Handlers here and receivers elsewhere | The rows are stored, then the handlers run |
| Handlers here only | The handlers run; nothing is stored |
| Receivers only | The rows are stored |
| Neither | `Left(EventWithoutReceiverException)` |
| `[PrivateMessage]` | Stays in this process |

Rows and handlers that **join** the active transaction commit or roll back together. A parallel or isolated
(`RequiresNew`, `Suppress`) handler commits on its own: its work stays when the rows are rolled back, and it can run again
when the publisher repeats. Outside a transaction the rows are saved at once. See [Events](events.md#handlers-here-and-receivers-elsewhere).

**SQLite** has one writer. A sequential handler with its own transaction runs after the publisher has written its rows,
so it cannot write: publishing returns `Left` ("database is locked" with a database file, "database table is locked" with a
shared cache). Let the handler join the transaction, or use SQL Server.

### 3. Order key

```csharp
public sealed record ReservationCancelled([property: PartitionKey(Type = "reservation")] Guid ReservationId) : Event;
```

`PartitionKey` is in `NEvo.Messaging.Attributes`. Events with the same key reach a receiver in the order of publishing; here
the key is `reservation:<id>`, and without `Type` it is the value alone. An event without the attribute, or with a `null`
value, has no order. Two such properties make publishing return `Left`.

**Keep keys short:** the column holds 255 characters. SQL Server refuses a longer one when the row is flushed. In a
transaction and without a handler of this host, publishing can therefore return `Right`; the command returns
`Left(DbUpdateException)` either way. SQLite does not check the length.

The order has [limits](#limits).

### After a failed publish

**Outside a transaction, use a new DI scope after publishing returned `Left` for a row that the database refused.** The row
stays tracked in the `DbContext` of the scope, so every later publish in that scope fails too, also for a correct event.
The same is true with `AddOutbox()`. In a transaction, let the failure end the operation.

### What is retried and what is set aside

| Outcome of a send | What happens |
|---|---|
| Delivered (any 2xx answer) | The row is marked as published |
| The receiver is not reached: connection, token, wrong address, redirect, proxy | Deferred, not counted, without a limit |
| The receiver cannot work now, or gives no answer in time | Deferred, not counted, without a limit |
| The receiver does not accept the event (for example 413) or fails to handle it | Counted. After `MaxAttempts` the row is set aside and logged as an error |

The exact table of answers is in [how the caller reads an answer](../reference/packages/NEvo.Messaging.Web.md#how-the-caller-reads-an-answer).

- **Pauses** start at one second and double up to `MaxPause` (5 minutes). With `MaxAttempts` 10 an event is set aside after
  about eight and a half minutes.
- **A whole receiver is paused** only after three different events in a row were not reached, without a success between them.
- **One bad event does not stop the others.** It delays only the later events of its key, and the rows deferred least often
  are taken first.
- **A receiver with SQL Server or SQLite** needs rules for the errors of its database, see below. Without them an outage and
  a deadlock are answered as a failure, which counts.

`BatchSize` (20), `PollInterval` (1 s) and `LeaseDuration` (30 s) are set on the same options. A call that lasts longer than
its lease is cancelled.

### Database errors that are temporary

`SqlException` and `SqliteException` do not say themselves that they are temporary, and NEvo references no database
provider. Add the rule of your database in the **receiver**, next to its other registrations:

```csharp
// SQL Server: deadlock, database not available, time limit, lost connection
services.AddEntityFrameworkTransactions(b => b.TreatAsTransient(
    e => e is SqlException { Number: 1205 or 4060 or -2 } or SqlException { Class: >= 20 }));

// SQLite: database or table locked
services.AddEntityFrameworkTransactions(b => b.TreatAsTransient(
    e => e is SqliteException { SqliteErrorCode: 5 or 6 }));
```

With a rule, such an event is deferred and no attempt is counted. The same rule makes a transaction with retries enabled try
again. These are starting points: add the numbers of other errors that pass by themselves in your setup. See
[transient database errors](../reference/packages/NEvo.EntityFramework.md#transient-database-errors).

### Find, repeat and discard events

Every undelivered event, waiting or set aside, is available from `IOutboxDeliveryStore` (`NEvo.Messaging.Outbox`). NEvo has
no endpoint or screen for it; call it from your own operator code.

```csharp
public static async Task<Either<Exception, IReadOnlyList<UndeliveredEvent>>> FindAsync(
    IOutboxDeliveryStore store, CancellationToken cancellationToken) =>
    await store.GetUndeliveredAsync(100, receiver: "availability", cancellationToken: cancellationToken);

// After the cause is repaired: send it again, with both counters at zero
public static Task<Either<Exception, bool>> RepeatAsync(
    IOutboxDeliveryStore store, UndeliveredEvent row, CancellationToken cancellationToken) =>
    store.RetryAsync(row.MessageId, row.Receiver, cancellationToken);

// Give it up, so that later events of its key can go
public static Task<Either<Exception, bool>> GiveUpAsync(
    IOutboxDeliveryStore store, UndeliveredEvent row, CancellationToken cancellationToken) =>
    store.DiscardAsync(row.MessageId, row.Receiver, cancellationToken);
```

The list has set aside rows first, then rows with an error, then the others. `Status`, `Attempts`, `Deferrals`,
`NextAttemptAt`, `LastError` and `Behind` (later events of the same key and receiver that wait) say what is going on.
`RetryAsync` and `DiscardAsync` return `Right(false)` when there is no such undelivered row or a worker holds it.

`LastError` contains the reason of the receiver, the `detail` of its answer, cut to 1,000 characters. `/dispatch` logs thrown
exceptions, but not a `Left` of an event: to log that in the receiver, do it in the handler or in a logging middleware.

### Moving from your own publisher

1. Apply the [table upgrade](#upgrading-the-outbox-table).
2. **Empty the outbox with your old publisher first.** Waiting rows have an empty receiver, the worker does not take them and
   does not warn about them. Alternatively set `Receiver` of the waiting rows with SQL in the migration.
3. Replace `AddOutbox()` and your publisher with `AddEntityFrameworkOutboxDelivery` and the receivers. From now on the
   handlers of this host run when the event is published, and an event with neither handler nor receiver is a `Left`.

The worker warns once, at start, about waiting rows whose receiver has no transport, for example after a receiver was renamed.

### Limits

- **Published and discarded rows are not deleted.** Remove them yourself, for example by age.
- **The order follows the moment of publishing.** For one key that is right only when changes of the same object exclude
  each other, for example through a row version. Two instances whose clocks differ by more than the time between two changes
  can swap them. If they differ by more than the lease, one worker takes rows that another still sends: delivery stays at
  least once, but the order of a key can be lost.
- **A set aside event holds back later events with the same key** until `RetryAsync` or `DiscardAsync`.
- **A receiver with an older NEvo** sends no `nevoOutcome`, so its failures answered with 500 are deferred and never counted.
  Update receivers first.
- **`OAuthAuthenticationStrategy` keeps its token** in its instance until shortly before it expires. A token that the
  receiver rejects earlier, for example after the signing key was replaced, is still used until then. An answer without
  `expires_in` is not kept, and an instance that is created for every call asks for a token every time
  ([`NEvo.Web`](../reference/packages/NEvo.Web.md)).
- **Any 2xx answer counts as delivered**, also one that a proxy sends.
- On SQL Server set `READ_COMMITTED_SNAPSHOT ON` (EF Core does so for a database that it creates), otherwise publishers,
  workers and operators can deadlock.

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
| Public `TransactionExecutionContext` | Removed. Use `context.GetTransactionContext()` or the scoped `ITransactionContext`. |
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

## Verification

Deliver the same message ID twice and verify a single committed change. In a fresh
scope, read the envelope and compare the payload and headers. Repeat with a new ID
and a forced failure after staging. Verify that no business, inbox or outbox rows
for that attempt survived rollback.

## Next steps

[Troubleshooting](troubleshooting.md) — for diagnosing failures once inbox/outbox is
wired up.
