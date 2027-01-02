---
id: packages.nevo-entityframework
type: reference
title: NEvo.EntityFramework
status: current
dependencies:
  - NEvo.Core
  - NEvo.Transactions
summary: >
  Provider-independent EF Core transaction coordination, the EF transaction
  provider for NEvo.Transactions, and startup migrations.
read_when:
  - inspecting NEvo.EntityFramework shared persistence infrastructure
---

# NEvo.EntityFramework

## Purpose

Coordinate local relational transactions independently of messaging and optionally
run migrations on host startup.

## When to use

Use this package for EF transaction coordination or a migration worker.

## When not to use

Services without EF persistence can omit this package.

## Responsibilities

- Coordinate enlisted contexts on a single connection and local transaction.
- Implement `ITransactionProvider` for `NEvo.Transactions` (`EfTransactionProvider`),
  so direct execution and Messaging share one EF provider.
- Maintain opt-in shadow concurrency tokens (`EntityVersions`) for client-seen version checks.
- Run pending EF Core migrations on application startup, with retry
  (`MigrationBackgroundService<TDbContext>`).
- Provide a DI registration helper for the migration worker
  (`AddMigrationWorker<TDbContext>`).
- Define a shared `ActivitySource` name for migration telemetry (`Telemetry.Migration`).

## Dependencies

References `NEvo.Core` and `NEvo.Transactions`, and uses `Microsoft.EntityFrameworkCore.Relational`. Applications choose the database provider.

## Public surface

`IDbContext` exposes `Database`, `ChangeTracker`, sets, CRUD and save operations.
`NEvo.EntityFramework.Transactions` provides `IEfTransactionCoordinator`,
`IEfTransaction`, `IEfConnectionScope` and `EfTransactionOptions`.
`EfTransactionProvider` (moved from `NEvo.Messaging.EntityFramework`, where it was
`EfMessagingTransactionProvider`) adapts the coordinator to `ITransactionProvider`.
Use `AddEntityFrameworkTransactions<TDbContext>()` for an existing scoped context
or `AddEntityFrameworkTransactions(builder => builder.AddDbContext<AppDbContext>())`.
Both overloads register the coordinator, `EfTransactionProvider` and
`AddTransactionalExecution()` (`ITransactionalExecutor`); no Messaging is needed.
For multiple participants use `AddEntityFrameworkSharedConnection` and
`AddTransactionalDbContext<TDbContext>` as in [persistence development](../../development/persistence-development.md).

`EfTransactionProvider` translates `DbUpdateConcurrencyException`, also one inside an
`AggregateException`, into [`ConcurrencyConflictException`](NEvo.Transactions.md#concurrency-conflicts)
when an error leaves a handler or a transaction: from the save before the commit, a checkpoint,
direct execution, the save of the EF inbox, and as the cause of `TransactionAbortedException`.
It does not look below any other exception, so a wrapper of your own stays what it is.
`SaveChangesAsync`, `IEfTransactionCoordinator` and `IEfTransaction` keep EF Core exceptions.
With `RetryOnConcurrencyConflict` on, the general conflict is retried like the EF Core one.
See [what changes for existing code](NEvo.Transactions.md#what-changes-for-existing-code).

```csharp
public class MigrationBackgroundService<TDbContext>(
    ILogger<MigrationBackgroundService<TDbContext>> logger,
    IServiceProvider serviceProvider
) : BackgroundService where TDbContext : DbContext;
```

On start, it retries `TDbContext.Database.MigrateAsync()` up to 10 times, waiting
`retryAttempt` seconds between attempts (1s, 2s, ... up to 10s) via Polly, logging a
warning on each retry. Each attempt runs in its own DI scope
(`serviceProvider.CreateScope()`).

```csharp
public static class Telemetry
{
    public static string Migration = "NEvo.EntityFramework.Migration";
}
```

Used as the `ActivitySource` name for both the outer "Migrating database" and
per-attempt "Migrating database attempt" spans.

## Entity versions

`NEvo.EntityFramework.EntityVersions` provides an opt-in shadow concurrency token so domain
entities do not need a persistence-only `Version` property:

```csharp
// Mapping (opt-in per entity)
modelBuilder.Entity<Room>(entity => entity.HasVersion());

// Read projection
var dto = await db.Rooms
    .AsNoTracking()
    .Select(room => new RoomDto(room.Id, room.Name, EF.Property<Guid>(room, "Version")))
    .SingleAsync(ct);

// Write handler
var room = await db.Rooms.SingleAsync(r => r.Id == command.RoomId, ct);
return await db.RequireVersion(room, command.Version).BindAsync(async current =>
{
    current.Rename(command.Name);
    await db.SaveChangesAsync(ct);
    return Either<Exception, Guid>.Right(db.VersionOf(current));
});
```

- `HasVersion<TEntity>` configures a `Guid` shadow property named `"Version"` as a
  non-database-generated concurrency token.
- An interceptor registered by `AddTransactionalDbContext` (and `AddEntityFrameworkTransactions`)
  assigns a new random `Guid` whenever a configured entity is inserted or modified, or when
  an owned part of it (in the same row, nested, mapped to JSON, or in an owned table) is
  added, modified or deleted (including clearing an optional owned reference). Ordinary child
  entities are not owned types and do not advance the parent's version.
- Unchanged saves do not advance the version. Deleting and recreating an entity with the same
  key assigns a new random version, so a stale version from before the deletion is rejected.
- `VersionOf<TEntity>` reads the current tracked shadow version; `RequireVersion<TEntity>`
  returns `Right(entity)` when it matches `seen`, or `Left(OutdatedVersionException)` otherwise.
  Both throw `InvalidOperationException` if the entity is detached or did not opt in with `HasVersion()`.
- If another writer commits between `RequireVersion` and `SaveChangesAsync`, EF Core throws
  `DbUpdateConcurrencyException`, which `EfTransactionProvider` translates to
  `ConcurrencyConflictException`. With `RetryOnConcurrencyConflict` enabled, the transaction
  engine retries the lost database race in a fresh scope, where `RequireVersion` sees the new
  version and returns `OutdatedVersionException` without retrying again.
- **When the version is not maintained automatically:** a `DbContext` registered only with
  plain `AddDbContext` (without `AddTransactionalDbContext` or `AddEntityFrameworkTransactions`)
  has no interceptor, so the shadow `Version` stays `Guid.Empty` and `RequireVersion` keeps
  accepting it. Bulk operations (`ExecuteUpdate`, `ExecuteDelete`) and raw SQL also bypass
  `SaveChanges` and its interceptor, so any such write must set the `Version` column itself.
- **Compatibility:** purely additive. Entities without `HasVersion()` — including entities that
  declare their own CLR `Version` property — are untouched.

## Transient database errors

A failure is transient when the same work may succeed later. `EfTransactionProvider.IsTransientFailure` says so, after a
confirmed rollback, for a `TimeoutException`, a `DbException` with `IsTransient` and, with retries on concurrency conflicts,
a `DbUpdateConcurrencyException`. `SqlException` and `SqliteException` never set `IsTransient`, and this package references no
database provider, so the application adds rules:

```csharp
services.AddEntityFrameworkTransactions(builder => builder.TreatAsTransient(
    e => e is SqlException { Number: 1205 or 4060 or -2 } or SqlException { Class: >= 20 }));
```

- Rules of several calls add up and one yes is enough. They hold for every store of the application, and a rule is asked
  about every `DbException` among the causes of a failure, so keep it free of side effects.
- One rule serves the answer of `/dispatch` of [`NEvo.Messaging.Web`](NEvo.Messaging.Web.md) and the retry of transactions,
  which stays off by default.
- The execution strategy of EF Core for SQL Server wraps the errors it calls transient in a plain
  `InvalidOperationException`. The provider looks through an exception of exactly that type when a `DbException` is among its
  causes, and then only a rule can say yes.
- A rule is not asked about cancellation, configuration, guarantee, duplicate, aborted-transaction, uncertain-commit or
  concurrency failures, nor about any type derived from `InvalidOperationException`.
- Without a rule every answer is as before.
- Only `EfTransactionProvider` asks the rules. An `ITransactionProvider` of your own that was registered first decides alone.

## Configuration

```csharp
builder.Services.AddMigrationWorker<MyDbContext>();
```

Registers `MigrationBackgroundService<MyDbContext>` as a hosted service
(`IHostedService`) — migrations run automatically on application startup. The retry
count (10) and backoff (linear, 1-10s) are not currently configurable; changing them
requires editing `MigrationBackgroundService` itself.

## Limitations

- If all 10 retries fail, the whole host stops — see `docs/project/known-issues.md` §
  "A persistently failing migration takes the whole host down".
- Automatic migrations on startup are explicitly called out in
  `docs/development/transaction-model.md` as "appropriate for development but may not
  be suitable for production deployment" — this decision is deferred, not resolved.
- Retry count and backoff are hardcoded, not configurable per consumer.
- No rollback or down-migration support — only `MigrateAsync()` (forward) is called.

## Related packages

- [NEvo.Core](NEvo.Core.md) supplies shared primitives.
- [NEvo.Transactions](NEvo.Transactions.md) defines the engine and the provider contract
  this package implements.
- [NEvo.Messaging.EntityFramework](NEvo.Messaging.EntityFramework.md) depends on
  this foundation and adapts it to message transactions.

## Examples and tests

See `tests/NEvo.EntityFramework.Tests` for relational coordination tests and
[Choosing packages](../../usage/choosing-packages.md) for registration examples.
