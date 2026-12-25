---
id: guides.inbox-outbox
type: product
title: Inbox/outbox
status: current
summary: >
  Enabling idempotent message processing and transactional publish in your own
  handler, with EF registration, redelivery behavior and schema migration.
read_when:
  - enabling transactional outbox or idempotent inbox in a service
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
when using the store directly or providing another external strategy.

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
receiver by `Order`, then `MessageId`, optionally filtering by partition. Writes
currently use partition zero and an empty receiver. Supply your own publisher and
coordinate readers to avoid duplicate sends.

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
| Outbox table with one row per message, ordered by a database number | **Add an EF migration** with `UpgradeNevoOutbox()`; see [Upgrading the outbox table](#upgrading-the-outbox-table). |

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
