# Simplify Booking and Documents examples and adopt mapping API

## Goal

Apply every example simplification B-1 through B-7 listed in `code-readability.md`, adopting `AddIntegrationEventMapping` in Booking Reservations and the Documents example and simplifying `Reservation.Cancel()` to raise only `Cancelled`, while keeping all inter-module messages, HTTP API, contracts, and schema identical (R6, R10, R25, D31–D34, AC4, AC18).

## Scope

### Owns
- **B-1 (`examples/BookingSystem/NEvo.Booking.Reservations/` & `NEvo.Booking.Reservations.Domain/`):**
  - Replace `ReservationEventMapper.cs` with `ReservationIntegrationEvents.cs` (`AddReservationIntegrationEvents()` registering `HoldGivenUp` -> `PeriodGivenUp` and `Cancelled` -> `ReservationCancelled` via `AddIntegrationEventMapping`, called from `AddReservations()`).
  - Update `Reservation.Cancel()` to raise only `Cancelled` (D32), since cancelling ends every hold and Availability's `ReservationCancelled` handler already frees all claims of the reservation.
- **B-2 (`examples/BookingSystem/NEvo.Booking.Reservations.Domain/Reservation.cs`):**
  - Simplify `ProposePeriod`, `Confirm`, `WithdrawProposal`, and `Cancel` using early returns for refusals (Example 3) and remove `EnsureNotCancelled`.
- **B-3 (`examples/BookingSystem/NEvo.Booking.Reservations/ReservationCommands.cs`):**
  - Refactor `ChangeReservationPeriod` and `ReserveRoom` into named steps (`ProposeAsync`, `HoldAndGiveUpEarlierAsync`, `SaveAndHoldAsync`, `AskToHold`, and callback-free `ReleaseOnFailureAsync`, Example 4). Preserve exact order: save before hold, hold before dispatch, release only when hold or dispatch fails (never on load/domain/save failure), 5-second cleanup timeout, "not found" before "invalid period".
- **B-4 (`examples/BookingSystem/NEvo.Booking.Reservations/ScreenReservationQueries.cs`):**
  - Simplify `WaitingPageAsync` into two named sequences (`stillHaveTime` and `ranOut`, Example 5), keeping `.ThenBy(reservation => reservation.Id.Value)` for in-memory typed-id sorting (F22).
- **B-5 (`examples/BookingSystem/NEvo.Booking.Availability/MaintenanceCommands.cs`):**
  - Extract `PlanAsync(room, command, ct)` from `PlanMaintenanceHandler`'s async lambda and name the existence check `isUsedElsewhere`.
- **B-6 (`examples/BookingSystem/NEvo.Booking.Availability/ClaimHandlers.cs`):**
  - Name the three ids before calling `Room.Hold` in `HoldRoomHandler`; replace the ternary-with-pattern around the query in `FindRoomOfHoldAsync` with an early return.
- **B-7 (`examples/EventSourcing/NEvo.EventSourcingExample.Documents.Api/`):**
  - Replace `DocumentEventMapper` with `Domain/DocumentIntegrationEvents.cs` (`AddDocumentIntegrationEvents()` mapping `DocumentApproved` -> `DocumentWasApproved` via `AddIntegrationEventMapping`, with a comment stating why drafts and edits stay private — Example 1, D32).
- **Named tests only (`code-readability.md#tests-that-change`):**
  - Update `ReservationTests.Cancel_EndsTheReservationAndItsProposal` and `ReservationTests.Cancel_WithoutAProposal_GivesUpItsOneHold` so they expect only `Cancelled`.
  - Replace `ReservationEventMapperTests` (3 tests) with `ReservationIntegrationEventTests` dispatching `HoldGivenUp` and `Cancelled` through `AddReservations()` and asserting the published integration events (following R8 naming and visible phases).

### Out of scope
- Editing any other test in `NEvo.Booking.Tests` or `NEvo.EventSourcingExample.Tests` (if any other test fails, behavior changed — stop and report it — D31).
- Touching `RoomManagement` (stays CRUD without DDD — AC9) or code under `code-readability.md#looked-at-and-kept`.
- Full test renaming pass across `NEvo.Booking.Tests` (`standardize-and-verify-booking-tests`).

## Requirements & Contracts

1. **Same inter-module messages and behavior (R6, D32, AC18):** Booking modules and Documents emit the exact same integration events and preserve both Monolith and Services behavior (including repeated-delivery message counts).
2. **Only the named tests change (D31, AC18):** no other existing test is modified.
3. **Checklist items 8, 9, 10, 12** from `code-readability.md#checklist-for-the-final-review` hold for all changed example code.

## Verification commands

Run each test suite cleanly (including `Category=SqlServer` for Booking):
```bash
dotnet build
dotnet test tests/NEvo.EventSourcingExample.Tests
dotnet test tests/NEvo.Booking.Tests --filter "Category!=SqlServer"
dotnet test tests/NEvo.Booking.Tests --filter "Category=SqlServer"
```
(Report explicitly if `Category=SqlServer` tests could not run due to missing local SQL Server.)
