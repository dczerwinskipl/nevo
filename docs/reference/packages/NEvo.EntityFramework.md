---
id: packages.nevo-entityframework
type: reference
title: NEvo.EntityFramework
status: current
dependencies:
  - NEvo.Core
summary: >
  Provider-independent EF Core transaction coordination and startup migrations.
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
- Run pending EF Core migrations on application startup, with retry
  (`MigrationBackgroundService<TDbContext>`).
- Provide a DI registration helper for the migration worker
  (`AddMigrationWorker<TDbContext>`).
- Define a shared `ActivitySource` name for migration telemetry (`Telemetry.Migration`).

## Dependencies

References `NEvo.Core` and uses `Microsoft.EntityFrameworkCore.Relational`. Applications choose the database provider.

## Public surface

`IDbContext` exposes `Database`, `ChangeTracker`, sets, CRUD and save operations.
`NEvo.EntityFramework.Transactions` provides `IEfTransactionCoordinator`,
`IEfTransaction`, `IEfConnectionScope` and `EfTransactionOptions`.
Use `AddEntityFrameworkTransactions<TDbContext>()` for an existing scoped context
or `AddEntityFrameworkTransactions(builder => builder.AddDbContext<AppDbContext>())`.
For multiple participants use `AddEntityFrameworkSharedConnection` and
`AddTransactionalDbContext<TDbContext>` as in [persistence development](../../development/persistence-development.md).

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
- [NEvo.Messaging.EntityFramework](NEvo.Messaging.EntityFramework.md) depends on
  this foundation and adapts it to message transactions.

## Examples and tests

See `tests/NEvo.EntityFramework.Tests` for relational coordination tests and
[Choosing packages](../../usage/choosing-packages.md) for registration examples.
