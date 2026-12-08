# Align EF packages, move IDbContext, and make EF schemas provider-agnostic

## Goal
Implement R1/D2/D10 package and schema alignment and create the relational test projects used by later Tasks.

## Scope
- `Directory.Packages.props`: `Aspire.Microsoft.EntityFrameworkCore.SqlServer` 8.0.1 → 9.0.0; add `Microsoft.EntityFrameworkCore.Sqlite` 9.0.0 (test projects only). Keep `Microsoft.EntityFrameworkCore.SqlServer` for examples/consumers.
- `src/NEvo.Messaging.EntityFramework/*.csproj`: remove `Microsoft.EntityFrameworkCore.SqlServer`, rely on `Microsoft.EntityFrameworkCore.Relational`; add downward `ProjectReference` to `NEvo.EntityFramework`.
- Move `IDbContext` from `NEvo.Messaging.EntityFramework` to `NEvo.EntityFramework` (namespace `NEvo.EntityFramework`), adding `Database` and `ChangeTracker` (api-draft §4). `IInboxDbContext` / `IOutboxDbContext` inherit it.
- `InboxEntityTypeConfiguration` / `OutboxEntityTypeConfiguration`: remove `.IsClustered(...)`; remove `HasMaxLength(1024)` on `OutboxMessage.Headers`; keep `Order` `ValueGeneratedOnAdd()` and `"nEvo"` schema.
- Rename misnamed static class in `ModelBuilderExtensions.cs` to `ModelBuilderExtensions` (same method names).
- Create `tests/NEvo.EntityFramework.Tests` and `tests/NEvo.Messaging.EntityFramework.Tests` (xUnit, FluentAssertions, FluentAssertions.LanguageExt, SQLite in-memory shared-connection fixture). SQLite quirks (e.g. `ValueGenerator<long>` for `OutboxMessage.Order`, schema handling) stay strictly inside test fixtures.
- Smoke tests: inbox/outbox model builds and round-trips basic rows on SQLite.
- `NEvo.Orchestrating.EntityFramework` is not changed beyond compile fixes (out of scope per overview Non-goals).
- **Example compile and schema compensation (keeps examples buildable and startable after this Task):**
  - If an example loses `Microsoft.EntityFrameworkCore.SqlServer` transitively, add the explicit package reference to that example project (examples are consumers; SQL Server stays allowed there). Adjust any Aspire 9.0.0 API changes in example `Program.cs`.
  - `NEvo.ExampleApp.ServiceA.Api` and `ServiceB.Api` `ExampleDbContext.OnModelCreating`: after `ApplyInboxConfiguration()` / `ApplyOutboxConfiguration()`, re-apply the previous SQL Server layout locally (`IsClustered(false)` on the inbox/outbox keys/indexes that had it) so existing example databases keep their physical layout and PKs do not silently become clustered. This is the pattern the docs will recommend to SQL Server consumers.
  - Add one EF Core migration per affected example `DbContext` (ServiceA, ServiceB) for the remaining model change (`OutboxMessage.Headers` `nvarchar(1024)` → unbounded), regenerating `ExampleDbContextModelSnapshot.cs`, so `AddMigrationWorker` (`Migrate()`) does not fail on pending model changes.

## Acceptance criteria
- AC1: `NEvo.EntityFramework` and `NEvo.Messaging.EntityFramework` build without referencing `Microsoft.EntityFrameworkCore.SqlServer`.
- `NEvo.EntityFramework` still references no messaging project; package DAG stays downward-only.
- The full solution **including `examples/ExampleApp`** builds.
- ServiceA/ServiceB have no pending model changes (the new migration + snapshot match the model; checkable with `dotnet ef migrations has-pending-model-changes` where tooling is available, otherwise by a test/assertion comparing the snapshot model with the runtime model).

## Verification
- `dotnet build`
- `dotnet test`
