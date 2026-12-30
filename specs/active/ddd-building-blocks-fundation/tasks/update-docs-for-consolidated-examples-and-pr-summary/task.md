# Update docs for consolidated examples, batch mappers, template fix, and PR summary

## Goal

Update all repository documentation, package references, development guidelines, root `README.md`, and `docs/templates/guide-doc-template.md` to reflect the consolidated `examples/` structure (D41), aggregate-aware batch mappers (D39), the closed custom-check EF Core startup gap (D40), and the template fix (`4e81f6db`), and deliver a complete PR description summarizing verification results, documentation impact, and breaking changes (`51cc79bd` bullets 6 & 7).

## Scope

### Owns
- **1. Fix guide doc template (note `4e81f6db`):**
  - Update `docs/templates/guide-doc-template.md` front-matter snippet from `type: guide` to `type: product` so new usage guides conform to `nevo-specflow docs check`.
- **2. Update all `samples/` references to consolidated `examples/` (note `51cc79bd` bullet 6, D41):**
  - Replace every link and mention of `samples/NEvo.Documentation.Samples` and `tests/NEvo.Documentation.Samples.Tests` across `README.md` and `docs/`:
    - `README.md` (repository root)
    - `docs/development/package-boundaries.md`
    - `docs/development/testing-strategy.md` (update test project table and document the single-`examples/` guideline: application examples first, `examples/Concepts/NEvo.Examples.Concepts` only for independent concepts not naturally shown in an application)
    - `docs/development/transaction-model.md`, `docs/development/contributing.md` (if `samples/` is referenced)
    - `docs/reference/packages/NEvo.Audit.md`, `NEvo.Audit.EntityFramework.md`, `NEvo.Authorization.md`, `NEvo.Authorization.EntityFramework.md`, `NEvo.Messaging.Audit.md`, `NEvo.Messaging.Ddd.md`, `NEvo.Transactions.md`
    - `docs/usage/audit.md`, `docs/usage/authorization.md`, `docs/usage/choosing-packages.md`, `docs/usage/domain-driven-design.md`, `docs/usage/transactional-execution.md`
  - Prefer pointing docs to `examples/BookingSystem`, `examples/EventSourcing`, and `examples/IamConsole` where they already demonstrate a capability naturally, and to `examples/Concepts/NEvo.Examples.Concepts` for independent concepts.
  - Verify zero stale references to `samples/NEvo.Documentation.Samples` or `NEvo.Documentation.Samples.Tests` remain under `docs/` or `README.md`.
- **3. Document aggregate-aware batch mappers (D39), closed EF Core custom-check gap (D40), and decoupled Ordering contracts:**
  - `docs/reference/packages/NEvo.Messaging.Ddd.md`: document `IAggregateIntegrationEventMapper<in TAggregate>` and `AddAggregateIntegrationEventMapper<TAggregate, TMapper>()` (post-handler aggregate state, additive inheritance, ordering with mappings & event-only mappers, duplicate/null/events-only-dispatch refusals), and note that `DomainEventStartupValidator` now detects unchecked transactional EF Core `DbContext`s even when `AddCustomDomainEventCheck<TValidator>()` is used.
  - `docs/reference/packages/NEvo.Ddd.EntityFramework.md`: update startup-validation section to reflect D40 (unchecked transactional `DbContext` storing `IDomainEventSource` aggregates is caught at startup even alongside `AddCustomDomainEventCheck`).
  - `docs/usage/domain-driven-design.md` & `docs/usage/troubleshooting.md`:
    - Add `IAggregateIntegrationEventMapper<TAggregate>` / `AddAggregateIntegrationEventMapper` to the building blocks and "I need / I use" table, linking to the compiled example in `examples/Concepts/NEvo.Examples.Concepts/Ordering/`.
    - Update the `Ordering` code snippets (`GoodsReleased`, `OrderWasPlaced`) to use the decoupled contract DTOs (no domain `OrderLine` leakage).
    - Update the custom-check limits section: remove the old caveat that an unchecked `DbContext` slips past a custom check — explain instead that startup validation catches any unchecked transactional `DbContext` storing `IDomainEventSource` aggregates even when `AddCustomDomainEventCheck<TValidator>()` is registered (D40).
- **4. Complete PR description deliverable (note `51cc79bd` bullet 7):**
  - Include a complete, ready-to-paste PR description section in the Task's finish feedback covering:
    1. **Verification results:** build/test outcomes across the solution (unit, integration, SQL Server, Booking, Concepts, EventSourcing, front-end checks, `nevo-specflow docs check`), explicitly noting any environment-dependent manual checks.
    2. **Documentation impact:** all new and updated guides, package references, architecture/convention docs, template fix, and `examples/` consolidation.
    3. **Breaking changes:** complete summary matching `api-draft.md` (`[DomainEvent]` removed, `IAggregateRoot<TId>` moved, `IProjectable<TId>` removed, plain event-sourced events without `: Event`/`Id`/`CreatedAt`, explicit integration-event mapping, `EventSourcedCommandExecutor` constructor, and silent-receiver migration warning).
- **5. Regenerate docs index:**
  - Run `nevo-specflow docs check --write` and `nevo-specflow docs check`.

### Out of scope
- Any `.cs` or `.csproj` changes (docs-only Task).

## Verification commands

Docs-only Task:
```bash
nevo-specflow docs check --write
nevo-specflow docs check
```
Also verify no stale `samples/NEvo.Documentation.Samples` or `NEvo.Documentation.Samples.Tests` references remain in `docs/` or `README.md`.
