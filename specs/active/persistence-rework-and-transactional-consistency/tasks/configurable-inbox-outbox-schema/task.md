# Configurable inbox/outbox schema on ApplyInboxConfiguration / ApplyOutboxConfiguration

## Goal
Close the gap recorded in `notes.md` ("Open: `schema` parameter …"): `api-draft.md` §5 promises
`ApplyInboxConfiguration(this ModelBuilder modelBuilder, string schema = "nEvo")` and
`ApplyOutboxConfiguration(this ModelBuilder modelBuilder, string schema = "nEvo")`, but the implemented code
(after `align-ef-packages-and-schema`) has parameterless methods and a hard-coded `"nEvo"` schema. Owner decision
(breakdown attempt 4): keep the parameter and implement it.

## Scope
- `src/NEvo.Messaging.EntityFramework/Configurations/ModelBuilderExtensions.cs`: add the optional `string schema = "nEvo"` parameter to both methods (source-compatible for existing parameterless call sites); guard with `Check.NullOrEmpty` (or equivalent) for null/whitespace.
- `InboxEntityTypeConfiguration` / `OutboxEntityTypeConfiguration`: accept the schema via constructor (keep a parameterless constructor defaulting to `"nEvo"` so existing direct usages keep working) and use it in `ToTable(...)`.
- Do **not** change the default: existing databases, the ExampleApp models/snapshots and migrations stay unchanged (no new example migration).
- Tests in `tests/NEvo.Messaging.EntityFramework.Tests`: model metadata assertions (`IEntityType.GetSchema()` / `GetTableName()`) for default `"nEvo"` and a custom schema for all three entities; argument guard test. Use model metadata rather than SQLite DDL, because SQLite ignores schemas.
- Docs: in `docs/reference/packages/NEvo.Messaging.EntityFramework.md` and `docs/usage/inbox-outbox.md`, document the optional `schema` parameter (default `"nEvo"`, changing it on an existing database requires a migration that moves the tables). `docs-persistence-packages-usage` runs later and must keep this content.
- Out of scope: editing `notes.md` (the open item there was resolved by creating this Task).

## Acceptance criteria
- Both extension methods match the api-draft §5 signatures.
- Default behavior and the ExampleApp model are unchanged (ServiceA/ServiceB have no pending model changes).
- The full solution including `examples/ExampleApp` builds.

## Verification
- `dotnet build`
- `dotnet test`
- `nevo-specflow docs check`
