# Migrate ExampleApp to the reworked persistence and transaction APIs

## Goal
Bring `examples/ExampleApp` to the final registration experience (AC7, api-draft "Compatibility & migration notes"). Earlier Tasks already kept the examples compiling and startable (stage orders, schema migration, `AddInbox`, temporary removal of `TransactionScope`); this Task restores transactional behavior and finishes the migration.

## Scope
- `NEvo.ExampleApp.ServiceA.Api` and `ServiceB.Api`: add `AddTransactionalMessaging()` and `AddEntityFrameworkMessageTransactions<ExampleDbContext>()` (replacing the `TODO(migrate-example-app)` left by `transactional-pipeline-middleware`); keep `AddInbox(...)`, `AddEntityFrameworkInbox<ExampleDbContext>()`, `AddEntityFrameworkOutbox<ExampleDbContext>()` (+ `AddOutbox()` where external publishing uses the outbox); remove `settings.DisableRetry = true`.
- `NEvo.ExampleApp.Identity.Api`: remove `settings.DisableRetry = true`; no transactional messaging unless it already used it.
- Verify (and fix if missed) that all NEvo-shipped middleware registrations in ServiceA, ServiceB and Documents.Api pass explicit stage constants (Logging `Observability`, UserContext `Authorization`, ValidatePermission handler `Authorization`, Polly handler `Resilience`).
- Verify the schema state from `align-ef-packages-and-schema`: ServiceA/ServiceB keep the local re-application of the full previous layout (non-clustered PKs + clustered `ProcessedAt` and `(Status, Partition, Order)` indexes) and their migrations/snapshots have no pending model changes; add a migration if any later Task changed the example model.
- Adopt `[EventExecution(EventExecutionMode.Parallel)]` only where an example intends parallel fan-out.

## Acceptance criteria
- The full solution including `examples/ExampleApp` builds.
- Example commands run inside an EF-managed local transaction again (Aspire SQL Server retrying strategy enabled, no `DisableRetry`).
- No pending EF model changes for ServiceA/ServiceB `ExampleDbContext`.

## Verification
- `dotnet build`
- `dotnet test`
