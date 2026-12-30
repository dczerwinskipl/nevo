# Update framework architecture, package reference, testing, and known-issues docs

## Goal

Promote all architectural, package-boundary, transaction, messaging, event-sourcing, testing-strategy, and known-issue knowledge introduced by this Specification into durable repository documentation under `docs/`, keeping indexes and front-matter checks completely green (R1, R8, R19, R20, R21, AC13, AC14, plus owner decision 4A for note `6a83f246`).

## Scope

### Owns
- **New package reference docs** (matching `docs/templates/package-doc-template.md`):
  - `docs/reference/packages/NEvo.Ddd.md`
  - `docs/reference/packages/NEvo.Messaging.Ddd.md`
  - `docs/reference/packages/NEvo.Ddd.EntityFramework.md`
- **Package classification, boundaries, and architecture overview:**
  - `docs/reference/packages/classification.md` (update package count from 21 to 24; add DDD section covering `NEvo.Ddd`, `NEvo.Messaging.Ddd`, `NEvo.Ddd.EntityFramework`, and cross-link `NEvo.Ddd.EventSourcing`).
  - `docs/development/package-boundaries.md` (add `NEvo.Ddd` [zero dependencies], `NEvo.Messaging.Ddd` -> `NEvo.Ddd` + `NEvo.Messaging`, `NEvo.Ddd.EntityFramework` -> `NEvo.Ddd` + `NEvo.EntityFramework`, updated `NEvo.Ddd.EventSourcing` -> `NEvo.Ddd` + `NEvo.Messaging.Ddd` + `NEvo.Messaging.Cqrs`).
  - `docs/development/architecture-overview.md` (add the three new packages to the module map; update the sentence stating event sourcing should not drive refactoring per F9).
- **Transactions maintainer & package docs:**
  - `docs/development/extension-points.md`, `docs/development/transaction-model.md`, `docs/reference/packages/NEvo.Transactions.md` (document `ITransactionValidator` with `ValidateAsync` and `Abandon`, invocation order, rollback/abandon rules, and zero-overhead no-validator path).
- **Messaging maintainer & package docs:**
  - `docs/development/messaging-pipeline.md`, `docs/development/processing-model.md`, `docs/development/inbox-outbox.md`, `docs/development/failure-semantics.md`, `docs/reference/packages/NEvo.Messaging.md` (document the internal in-process message's seven pipeline behaviors, removal of `[DomainEvent]`, narrow `/dispatch` refusal rule D11, and domain-event vs integration-event failure/unwrapping semantics D27).
- **Event sourcing maintainer & package docs:**
  - `docs/development/event-sourcing.md`, `docs/reference/packages/NEvo.Ddd.EventSourcing.md` (document plain private `IDomainEvent` aggregate events, `IDomainEventDispatcher`, `IIntegrationEventMapper`, startup validation D22, where `Id`/`CreatedAt` belong, and the complete breaking-change migration table per R19/AC14).
- **Testing strategy:**
  - `docs/development/testing-strategy.md` (update Conventions to the three-part naming rule `UnitOfWork_StateUnderTest_ExpectedBehavior` and visible Arrange-Act-Assert / Given-When-Then phases per R8/F8/AC13; add `NEvo.Ddd.Tests`, `NEvo.Messaging.Ddd.Tests`, and `NEvo.Ddd.EntityFramework.Tests` to Required tests per subsystem).
- **Known issues (owner decision 4A — note `6a83f246`):**
  - `docs/project/known-issues.md`: add an entry documenting that `/dispatch` currently accepts messages marked `[PrivateMessage]` (while domain events are refused per D11/R1 so non-DDD hosts do not change), including the caveat from note `6a83f246` that any future fix must check explicit attributes only because unmarked commands are treated as private by `DefaultCommandDispatchStrategyFactory` and refusing unmarked commands would break inter-service calls (`HoldRoom`, `ConfirmClaim`, `ReleaseHold`).
- **Root repository README & navigation/generated index:**
  - `README.md` (repository root: update package count from 21 to 24, add `NEvo.Ddd`, `NEvo.Messaging.Ddd`, and `NEvo.Ddd.EntityFramework` to the Packages tables, and update `NEvo.Ddd.EventSourcing` description and Roadmap).
  - `docs/README.md`, `docs/index.generated.md` (regenerated via `nevo-specflow docs check --write`).

### Out of scope
- Any `.cs` or `.csproj` edits (docs-only Task).
- User-facing DDD guide and example walkthrough updates (`write-ddd-usage-guides-and-walkthroughs`).

## Requirements & Contracts

1. Every package reference doc accurately reflects the final public API in `src/` (including `DomainEventConfigurationException` in `NEvo.Ddd`, `AddIntegrationEventMapper` constraints/validation D28, and host-wide `DomainEventOptions` F21).
2. Cross-links between maintainer docs, package reference docs, and `docs/project/known-issues.md` are valid and pass `nevo-specflow docs check`.
3. Every breaking change from `api-draft.md` (including the silent-receiver warning for external event-sourcing hosts) is captured in the event sourcing migration notes (R19, AC14).

## Verification

Docs-only Task: run `nevo-specflow docs check --write` (to refresh `docs/index.generated.md` if needed) followed by `nevo-specflow docs check` and confirm a clean pass with zero errors.

### Verification commands
```bash
nevo-specflow docs check --write
nevo-specflow docs check
```
