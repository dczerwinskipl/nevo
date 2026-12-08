# Document persistence, inbox/outbox, package references, and usage

## Goal
Update persistence, package and consumer usage documentation (AC7, architecture "Authoritative documentation updates").

## Scope
- `docs/development/inbox-outbox.md` and `docs/usage/inbox-outbox.md`: async/`Either`/`CancellationToken` contracts, `AddInbox`/`AddOutbox`/`AddEntityFrameworkInbox`/`AddEntityFrameworkOutbox`, `InboxOptions` defaults (**prominently: `EnableHandlerLevel = false` and its consequence for sequential `RequiresNew` handlers on redelivery**, parallel `HandlerLevelOnly`), header JSON round-trip, 4 inbox concepts, outbox staged in tx.
- `docs/development/persistence-development.md`: `NEvo.EntityFramework` foundation (`IDbContext`, coordinator, single vs shared-connection registration, `AddTransactionalDbContext`), provider-agnostic EF conventions.
- `docs/development/package-boundaries.md`: `NEvo.Messaging.EntityFramework → NEvo.EntityFramework` edge; SQLite test-only package.
- `docs/reference/packages/NEvo.Core.md`, `NEvo.EntityFramework.md`, `NEvo.Messaging.md`, `NEvo.Messaging.Cqrs.md`, `NEvo.Messaging.EntityFramework.md`.
- `docs/usage/` pages affected (`commands.md`, `queries.md`, `events.md`, `choosing-packages.md`, `example-app-walkthrough.md`, `troubleshooting.md`) with api-draft examples (single and multi-`DbContext` registration) and the breaking-change migration table.
- `docs/project/known-issues.md`: outbox DI helper and header serialization resolved; locking/partitioning/background publisher still deferred; SQL Server container tests deferred.

## Acceptance criteria
- Docs match the implemented public API names and the ExampleApp registration.

## Verification
- `nevo-specflow docs check` (use `--write` if indexes need regeneration)
