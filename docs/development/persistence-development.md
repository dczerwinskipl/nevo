---
id: development.persistence-development
type: engineering
title: Adding a persistence mechanism
status: current
read_when:
  - adding a new persistence mechanism to NEvo itself
  - implementing an EF-backed inbox, outbox, or repository
summary: >
  How to add a new persistence mechanism to NEvo itself, as distinct from a consumer
  configuring an existing one. Worked example: NEvo.Messaging.EntityFramework.
related:
  - development.transaction-model
  - development.extension-points
---

# Adding a persistence mechanism

## Subsystem responsibility

This document covers adding a new persistence mechanism **to NEvo itself** (a new
package providing an implementation of a persistence-facing interface, the way
`NEvo.Messaging.EntityFramework` does for inbox/outbox) — not a consumer configuring an
existing one, which is a usage-guide topic.

## Intended extension points

**Worked example (complete):** `NEvo.Messaging.EntityFramework`
(`docs/reference/packages/NEvo.Messaging.EntityFramework.md`) — contrast with
`NEvo.Orchestrating.EntityFramework`
(`docs/reference/packages/NEvo.Orchestrating.EntityFramework.md`), an **incomplete**
one (an EF entity shape and table configuration with no actual repository
implementation), if you want a concrete example of what to avoid leaving half-finished.

1. Define a `DbContext`-extending interface for the tables you need (see
   `IInboxDbContext`/`IOutboxDbContext` — each exposes the specific `DbSet<T>`
   properties your implementation needs, not the whole `DbContext`).
2. Implement the actual contract you're persisting for (`IMessageInbox`/`IMessageOutbox`
   in this example — `EntityFrameworkMessageInbox`/`EntityFrameworkMessageOutbox`)
   against that interface.
3. Add EF model configuration (`IEntityTypeConfiguration<T>` — see
   `InboxEntityTypeConfiguration`/`OutboxEntityTypeConfiguration`) and expose an
   `ApplyXxxConfiguration(this ModelBuilder)` extension so a consumer wires it into
   their own `DbContext.OnModelCreating`.
4. Expose `AddXxx<TDbContext>()` in `Microsoft.Extensions.DependencyInjection`.
   Follow `AddEntityFrameworkInbox` and `AddEntityFrameworkOutbox` by using
   `TryAddScoped` for the store and the interface resolving the existing context.

## Transaction ownership

Keep relational infrastructure in `NEvo.EntityFramework`. Derive store interfaces
from `NEvo.EntityFramework.IDbContext` to expose `Database`, `ChangeTracker`,
sets and persistence operations. Keep SQL Server clustering and provider selection
in the application. Base mappings use relational EF Core and unbounded JSON headers.

For one context registered with `AddDbContext` or Aspire, call
`services.AddEntityFrameworkTransactions<AppDbContext>()`. The scoped
`IEfTransactionCoordinator.ExecuteInTransactionAsync` owns the local transaction,
flushes enlisted work before commit and rolls back on failure. Pass `EfTransactionOptions`,
a callback returning `Task<Either<Exception, T>>` and the cancellation token.
Check participation with `EnsureEnlisted` before accessing an active store.

For multiple contexts, share one physical `DbConnection` per scope and store key.
Here the application supplies Microsoft.Data.SqlClient and the SQL Server EF provider.

```csharp
services.AddEntityFrameworkSharedConnection(_ => new SqlConnection(connectionString));
services.AddTransactionalDbContext<OrdersDbContext>((sp, connection, options) =>
    options.UseSqlServer(connection));
services.AddTransactionalDbContext<InventoryDbContext>((sp, connection, options) =>
    options.UseSqlServer(connection));
```

`IEfConnectionScope` owns the connection. `AddTransactionalDbContext` registers
each context and enlists it on resolution. Identical connection strings alone
cannot share a local transaction. Use the [messaging adapter](../usage/choosing-packages.md)
when dispatch owns the boundary.

## Role concurrency in NEvo.Iam

An effective grant from a role depends on two sets of rows, its permissions and its assignments. Two operations that each
write one and read the other can both commit a combination nobody checked (write skew), which neither a unique key nor
SQLite tests reveal. `NEvo.Iam` closes it with a revision on the role, and any new operation on roles must follow it:

1. read the role first, tracked, before anything derived from it (`RoleRevision.ReadAsync`);
2. validate;
3. advance the revision and save only that (`RoleRevision.AdvanceAsync`), before adding any other change;
4. write the change and its audit records in the same transaction.

Advance the revision of **every role the evaluation depends on**: an edit of an assignment's scope or restrictions, role
deletion, and with role inheritance each role of the evaluated hierarchy. Never write the role, role-permission or
assignment tables with `ExecuteUpdate` or `ExecuteDelete`: bulk DML bypasses the token. An operation that only removes
access from an assignee (a revocation) does not take part.

## Required tests

`dotnet build` confirms your implementation satisfies the interface; run the relevant
package's own test project as a starting point for testing your extension, and add
characterization tests per `docs/development/testing-strategy.md` if you're modifying
existing behavior rather than adding new behavior alongside it.
