---
id: packages.nevo-messaging-entityframework
type: reference
title: NEvo.Messaging.EntityFramework
status: current
dependencies:
  - NEvo.Messaging
  - NEvo.EntityFramework
summary: >
  EF transaction adapter, inbox and outbox stores, registration and schema migration.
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
- EF model configuration helpers (`ApplyInboxConfiguration`, `ApplyOutboxConfiguration`)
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
```

```csharp
public static class ModelBuilderExtensions // in Configurations namespace
{
    public static ModelBuilder ApplyInboxConfiguration(this ModelBuilder modelBuilder, string schema = "nEvo");
    public static ModelBuilder ApplyOutboxConfiguration(this ModelBuilder modelBuilder, string schema = "nEvo");
}
```

`GetMessagesToPublishAsync` reads `Created` rows ordered by `Order` then `MessageId`.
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
Both EF store helpers use `TryAddScoped` for the store and context interface.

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

To retain the previous SQL Server layout, follow ExampleApp in `OnModelCreating`.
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
    builder.HasKey(x => x.MessageId).IsClustered(false);
    builder.HasIndex(x => new { x.Status, x.Partition, x.Order }).IsClustered();
});
```

With these overrides and no other model changes, the migration should only alter
`Headers`. Without them, the generated SQL Server migration makes the primary keys
clustered and drops the clustered secondary indexes. Inspect the migration before deployment.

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

Writes use partition zero. Provide a publisher and locking for competing readers.
See [inbox and outbox guarantees](../../development/inbox-outbox.md).

## Related packages

- [`NEvo.Messaging`](NEvo.Messaging.md) — the package this one extends; provides the
  `IMessageInbox`/`IMessageOutbox` contracts implemented here.
- [NEvo.EntityFramework](NEvo.EntityFramework.md) supplies the EF coordinator and `IDbContext`.

## Examples and tests

See `tests/NEvo.Messaging.EntityFramework.Tests/TransactionScenarioTests.Events.cs`
and the ExampleApp ServiceA and ServiceB API projects.
