# Repair the outbox table and give applications a migration

Capability 4 of the API draft (D8): the table can hold one row per receiver, keeps the order of publishing (F2) and works on SQLite (F5). Nothing is delivered yet.

**Before you start:** the owner must have approved the public API (C1, decision request in the agent notes). Without that approval, do not start.

## Scope

- `OutboxMessage` with the new properties and the new `Status` values. The constructor and existing properties stay.
- The mapping: key `MessageId` and `Receiver`; `Order` stored in the column `Sequence` and set by the application when the object is created, in rising order also within one transaction.
- `UpgradeNevoOutbox(schema, clusteredByOrder)` for SQL Server and SQLite, as "Every application with an outbox needs this migration" describes.
- `GetMessagesToPublishAsync` leaves out rows that have a receiver. Otherwise `IMessageOutbox` behaves as before.
- **The migrations of `ServiceA` and `ServiceB`.** Both use the clustered layout of the guide, and EF refuses to migrate when the model has changed without a migration. Correct their mapping and add the
  migration exactly as the guide will say, with `clusteredByOrder: true`. This also proves the documented way. Both projects disappear in a later Task.

## Tests

- SQLite with the mapping of the package, without the value generator of the test project (AC4).
- Six events published in one transaction are read back in that order, on SQL Server and SQLite.
- `UpgradeNevoOutbox` on a table made by the **old** mapping, with five waiting rows and a published one, on SQL Server (both layouts) and SQLite: state and order stay, new rows come after them, **the table equals the
  model**, and one event for two receivers can be saved.
- The SQL Server tests of this package are new: `Category=SqlServer`, with the shared `SqlServerDatabase` as `NEvo.ExampleApp.Tests` links it. CI needs no change for them.

## Docs

- `guides.inbox-outbox`: the migration steps and the **corrected block** for the SQL Server layout.
- `packages.nevo-messaging-entityframework`: new columns, the same block, and "follow ExampleApp", which will no longer exist.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
