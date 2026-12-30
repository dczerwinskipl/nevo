# Consolidate samples into examples, decouple contracts, and fix review tests

## Goal

Consolidate `samples/` and `examples/` under a single `examples/` directory per owner approval (option 3A, D41, note `51cc79bd`), separate domain types from public integration contracts in the Ordering example, rename the stale Documents test (`6b1ce8a7`), and stabilize the flaky Booking outbox-table failure test (`872c8233`), preserving all business behavior and automated test coverage.

## Scope

### Owns
- **1. Consolidate `samples/` into `examples/Concepts/NEvo.Examples.Concepts` + `tests/NEvo.Examples.Concepts.Tests` (note `51cc79bd`, option 3A, D41):**
  - Move `samples/NEvo.Documentation.Samples` -> `examples/Concepts/NEvo.Examples.Concepts` (`NEvo.Examples.Concepts.csproj`) and `tests/NEvo.Documentation.Samples.Tests` -> `tests/NEvo.Examples.Concepts.Tests` (`NEvo.Examples.Concepts.Tests.csproj`), removing the top-level `samples/` directory completely.
  - Update `NEvo.sln` (remove the `samples` solution folder, place `NEvo.Examples.Concepts` under `examples`, and replace `NEvo.Documentation.Samples.Tests` with `NEvo.Examples.Concepts.Tests` under `tests`).
  - Audit every concept example against existing application examples (`examples/BookingSystem`, `examples/EventSourcing`, `examples/IamConsole`):
    - Existing application examples remain the primary reference implementations.
    - Keep independent concept examples ONLY where a pattern cannot be demonstrated naturally in an existing application, preserving automated test coverage for everything kept:
      - `Ordering/` (multi-mapping of one domain event, aggregate-aware single-event mapping, event-only batch mapper `OrderWithLinesMapper`, aggregate-aware batch mapper using `IAggregateIntegrationEventMapper<Order>`, summary batch mapper `StockSummaryMapper`, slice-based module registration).
      - `Patterns/` (value object `Money`, domain service `MoneyTransfer`, policy `TransferFeePolicy`, specification `WalletSpecifications`, wallet factory/persistence — drop anything purely redundant with Booking while keeping every R4/AC12 pattern backed by a compiled, tested example).
      - `DirectTransactionalExecution.cs`, `NestedExecution.cs` (direct `ITransactionalExecutor` without Messaging, not shown standalone in Booking/Documents).
      - `ConfigurationAudit.cs` and standalone authorization/IAM snippets (`Domain.cs`, `Reports.cs`, `InvoiceQueries.cs`, `InvoiceCommands.cs`, `Registration.cs`) where `docs/usage/authorization.md` and `docs/usage/audit.md` rely on standalone Level 1/2/3 concept examples (remove purely redundant demonstrations if any while preserving all automated coverage in `tests/NEvo.Examples.Concepts.Tests`).
  - **Domain/contract separation in `Ordering` (`51cc79bd` bullet 5):**
    - Review `GoodsReleased` and `OrderWasPlaced` (both currently reference the domain `OrderLine` type).
    - Introduce dedicated public contract DTO type(s) (e.g., `OrderLineDto` / `ReleasedLine` in a distinct `Contracts` namespace/file) so public integration events never depend on domain types, and map explicitly from domain `OrderLine` inside the mapping/mapper.
    - Demonstrate `IAggregateIntegrationEventMapper<Order>` cleanly (e.g., an aggregate-aware batch mapper in `Ordering` with automated test coverage in `OrderingExampleTests`).
  - Update `examples/Concepts/NEvo.Examples.Concepts/README.md` to accurately list the consolidated concept examples.
- **2. Rename stale Documents test (note `6b1ce8a7`):**
  - In `tests/NEvo.EventSourcingExample.Tests/DocumentsApprovalTests.cs`: rename `DocumentEventMapper_DocumentApproved_PublishesOnlyDocumentWasApproved` to `Approve_DocumentApproved_PublishesOnlyDocumentWasApproved` (matching B-7's removal of `DocumentEventMapper` and R8 three-part naming).
- **3. Stabilize Booking outbox-table failure test (note `872c8233`):**
  - In `tests/NEvo.Booking.Tests/Services/ServicesFailureTests.cs`: inspect `Outbox_MissingTable_FailsPublishingRequestsAndDeliversLater` and fix the timing race where an in-flight outbox HTTP delivery retry for the first cancellation can complete right after Availability restarts while the outbox table is renamed. Wait until no delivery is in flight (or quiesce/drain deterministically) before renaming the table, without weakening the test's assertions.
  - Run `Outbox_MissingTable_FailsPublishingRequestsAndDeliversLater` multiple times to verify stability.

### Out of scope
- Updating `docs/` markdown files and root `README.md` links (`update-docs-for-consolidated-examples-and-pr-summary`).
- Adding new projects beyond the single consolidated `examples/Concepts/NEvo.Examples.Concepts` + `tests/NEvo.Examples.Concepts.Tests`.
- Changing Booking or Documents business behavior.

## Requirements & Contracts

1. Zero files left under `samples/`; `NEvo.sln` builds cleanly with zero warnings/errors.
2. All Ordering public integration events (`OrderWasCancelled`, `GoodsReleased`, `OrderWasPlaced`, `StockLevelChanged`) reference only primitive/contract DTO types, never domain entities or domain value objects.
3. All code and tests follow `docs/development/coding-conventions.md` ("Readable code") and R8 test naming (`UnitOfWork_StateUnderTest_ExpectedBehavior` with visible phases).
4. Existing business behavior and test coverage are preserved across `NEvo.Examples.Concepts.Tests`, `NEvo.EventSourcingExample.Tests`, and `NEvo.Booking.Tests`.

## Verification commands

```bash
dotnet build
dotnet test tests/NEvo.Examples.Concepts.Tests
dotnet test tests/NEvo.EventSourcingExample.Tests
dotnet test tests/NEvo.Booking.Tests --filter "FullyQualifiedName~Outbox_MissingTable_FailsPublishingRequestsAndDeliversLater"
dotnet test tests/NEvo.Booking.Tests --filter "Category!=SqlServer"
dotnet test tests/NEvo.Booking.Tests --filter "Category=SqlServer"
dotnet test
```
(Report explicitly if `Category=SqlServer` tests could not run due to missing local SQL Server.)
