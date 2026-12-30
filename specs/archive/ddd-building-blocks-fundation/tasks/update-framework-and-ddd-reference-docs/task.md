# Update framework architecture, package reference, testing, and known-issues docs

## Goal

Promote all architectural, package-boundary, transaction, messaging, event-sourcing, testing-strategy, and known-issue knowledge introduced by this Specification (including D33–D38 from `code-readability.md`) into durable repository documentation under `docs/` and root `README.md`, keeping indexes and front-matter checks completely green (R1, R8, R19, R20, R21, AC13, AC14, AC18, plus notes `6a83f246`, `b06baad4`, and `ef34a343`).

## Scope

### Owns
- **New package reference docs** (matching `docs/templates/package-doc-template.md`):
  - `docs/reference/packages/NEvo.Ddd.md` — include both `DomainEventConfigurationException` (D29) and `UndispatchedDomainEventsException` (D37) alongside `IDomainEvent`, `IEntity<TId>`, `IAggregateRoot<TId>`, `IDomainEventSource`, `AggregateRoot<TId>`, `ITypedId<TSelf, TValue>`, `Refusal`.
  - `docs/reference/packages/NEvo.Messaging.Ddd.md` — document `IDomainEventHandler<T>`, `IIntegrationEventMapper<TAggregate>`, `IDomainEventDispatcher`, `DomainEventOptions` (host-wide), `RefusalExtensions`, `AddDomainEvents`, both overloads of `AddIntegrationEventMapping` (D33–D35), `AddIntegrationEventMapper` (multiple per aggregate, additive inheritance, order — D34, D36), and `AddCustomDomainEventCheck<TValidator>()` (D37, noting it does not cover EF Core contexts).
  - `docs/reference/packages/NEvo.Ddd.EntityFramework.md` — document `AddDomainEventCheck<TDbContext>()` and `ConvertTypedIds` (noting `UndispatchedDomainEventsException` lives in `NEvo.Ddd`).
- **Package classification, boundaries, and architecture overview:**
  - `docs/reference/packages/classification.md` (update package count from 21 to 24; add DDD section covering `NEvo.Ddd`, `NEvo.Messaging.Ddd`, `NEvo.Ddd.EntityFramework`, and cross-link `NEvo.Ddd.EventSourcing`).
  - `docs/development/package-boundaries.md` (add `NEvo.Ddd` [zero dependencies], `NEvo.Messaging.Ddd` -> `NEvo.Ddd` + `NEvo.Messaging`, `NEvo.Ddd.EntityFramework` -> `NEvo.Ddd` + `NEvo.EntityFramework`, updated `NEvo.Ddd.EventSourcing` -> `NEvo.Ddd` + `NEvo.Messaging.Ddd` + `NEvo.Messaging.Cqrs`).
  - `docs/development/architecture-overview.md` (add the three new packages to the module map; update the sentence stating event sourcing should not drive refactoring per F9).
- **Transactions maintainer & package docs:**
  - `docs/development/extension-points.md`, `docs/development/transaction-model.md`, `docs/reference/packages/NEvo.Transactions.md` — document `ITransactionValidator` (`ValidateAsync` and `Abandon`), invocation order, zero-overhead no-validator path, and explicitly state D38 (a validator only reads and answers; local transaction rollback is not external compensation; `Abandon` forgets validator notes).
- **Messaging maintainer & package docs:**
  - `docs/development/messaging-pipeline.md`, `docs/development/processing-model.md`, `docs/development/inbox-outbox.md`, `docs/development/failure-semantics.md`, `docs/reference/packages/NEvo.Messaging.md` — document the internal in-process message's seven pipeline behaviors, removal of `[DomainEvent]`, narrow `/dispatch` refusal rule D11, and domain-event vs integration-event failure/unwrapping semantics D27.
- **Event sourcing maintainer & package docs:**
  - `docs/development/event-sourcing.md`, `docs/reference/packages/NEvo.Ddd.EventSourcing.md` — document plain private `IDomainEvent` aggregate events, `IDomainEventDispatcher`, `AddIntegrationEventMapping` / `IIntegrationEventMapper`, startup and non-host validation (refusal of `Event`-derived events D22 and refusal of mappings/mappers for event-sourced states D36/N-6/F41), where `Id`/`CreatedAt` belong, and the complete breaking-change migration table per R19/AC14.
- **Testing strategy:**
  - `docs/development/testing-strategy.md` — update Conventions to the three-part naming rule `UnitOfWork_StateUnderTest_ExpectedBehavior` and visible Arrange-Act-Assert / Given-When-Then phases (R8/F8/AC13); add `NEvo.Ddd.Tests`, `NEvo.Messaging.Ddd.Tests`, and `NEvo.Ddd.EntityFramework.Tests` to Required tests per subsystem.
- **Known issues (`docs/project/known-issues.md`):**
  - **Note `6a83f246`:** record that `/dispatch` accepts messages marked `[PrivateMessage]` (while domain events are refused per D11/R1 so non-DDD hosts do not change), including the caveat that any future fix must check explicit attributes only because `DefaultCommandDispatchStrategyFactory` treats unmarked commands as private (refusing unmarked commands would break `HoldRoom`, `ConfirmClaim`, `ReleaseHold`).
  - **Note `b06baad4`:** record that `CommandDispatcher.DispatchAsync`, `EventPublisher`, and `QueryDispatcher` assign `messageContextAccessor.MessageContext ??= CreateContext()` in a non-`async` method, leaving the context in the caller's `AsyncLocal` flow across sequential dispatches to different hosts/scopes (workaround: isolate each host/scope in `Task.Run` or `IMessageContextAccessor.BeginScope`).
  - **Note `ef34a343`:** record that `[Audited]` without an explicit operation name on an `IDomainEventHandler<T>` records the internal envelope name (`DomainEventMessage\`1`) because `NEvo.Messaging.Audit` has no access to the internal in-process message (workaround: pass an explicit operation name such as `[Audited("room.moved")]`).
- **Root repository README & navigation/generated index:**
  - `README.md` (repository root: update package count from 21 to 24, add `NEvo.Ddd`, `NEvo.Messaging.Ddd`, and `NEvo.Ddd.EntityFramework` to the Packages tables, and update `NEvo.Ddd.EventSourcing` description and Roadmap).
  - `docs/README.md`, `docs/index.generated.md` (regenerated via `nevo-specflow docs check --write`).

### Out of scope
- Any `.cs` or `.csproj` edits (docs-only Task).
- Editing `docs/development/coding-conventions.md` (already updated in `simplify-framework-code-and-conventions`; verify cross-links only).
- User-facing DDD guide and example walkthrough updates (`write-ddd-guide-and-walkthroughs`).

## Requirements & Contracts

1. Every package reference doc matches the exact final public API in `src/` after `add-mapping-api-and-custom-check`.
2. Checklist items 5, 6, 7 from `code-readability.md#checklist-for-the-final-review` (reference/maintainer doc portions) are satisfied.
3. Every breaking change from `api-draft.md` (including the silent-receiver warning for external event-sourcing hosts) is captured in the event sourcing migration notes (R19, AC14).

## Verification commands

Docs-only Task:
```bash
nevo-specflow docs check --write
nevo-specflow docs check
```
