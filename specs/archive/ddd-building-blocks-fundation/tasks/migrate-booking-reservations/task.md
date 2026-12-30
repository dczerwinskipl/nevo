# Migrate Booking Reservations module to DDD building blocks

## Goal

Refactor Booking's Reservations module (`NEvo.Booking.Reservations.Domain` and `NEvo.Booking.Reservations`) to use `AggregateRoot<ReservationId>`, strongly typed ids, `NEvo.Ddd.Refusal`, domain events, `IDomainEventDispatcher`, `ReservationEventMapper`, and `AddDomainEventCheck<ReservationsDbContext>`, while preserving all business behavior, command ordering, contracts, HTTP API, and database schema (R2, R3, R6, R10, R11, R15, R17, R22, AC2, AC3, AC5, AC8, AC9, AC17).

## Scope

### Owns
- `examples/BookingSystem/NEvo.Booking.Reservations.Domain/`:
  - Reference `NEvo.Ddd` (keeping only `LanguageExt.Core` + `NEvo.Ddd`; no Messaging, EF Core, or ASP.NET Core — R18, AC9).
  - Define module-local typed ids: `ReservationId`, `HotelId` (with `public static explicit operator Guid(HotelId id) => id.Value;`), `RoomId`, `HoldId` — each `readonly record struct` implementing `ITypedId<TSelf, Guid>` and overriding `ToString() => Value.ToString()` (D8, D26).
  - Replace local `Refusal` with `NEvo.Ddd.Refusal`.
  - Make `Reservation : AggregateRoot<ReservationId>` raising domain events (`HoldGivenUp`, `Cancelled`, etc.) via `Raise(...)` instead of returning event/hold tuples for callers to publish manually.
- `examples/BookingSystem/NEvo.Booking.Reservations/`:
  - Reference `NEvo.Messaging.Ddd` and `NEvo.Ddd.EntityFramework`.
  - Remove module-local `Refusal` translation; use `RefusalExtensions.ToException`.
  - Update `ReservationsDbContext.ConfigureConventions` to call `builder.ConvertTypedIds(typeof(Reservation).Assembly)`.
  - Update permission binding to `bindings.For<Reservation>().Dimension(HotelScope.Hotel, r => (Guid)r.HotelId)`.
  - **Typed-id query & in-memory sorting audit (F22):**
    - In EF Core `Where` clauses, compare typed ids directly (never `.Value`).
    - In `ScreenReservationQueries.WaitingPageAsync` (in-memory sort after `ToListAsync`), sort by `.ThenBy(waiting => waiting.Reservation.Id.Value)` because `ITypedId` does not implement `IComparable` (F22). Audit all other in-memory LINQ sorts in the module.
  - Update command handlers preserving exact business ordering (Constraints, `architecture.md`):
    - `ReserveRoom`: save, `HoldRoom` (no domain events).
    - `ChangeReservationPeriod`: save, `HoldRoom`, **then dispatch**; if dispatch fails, release the new hold.
    - `WithdrawPeriodChange`: save, dispatch (`HoldGivenUp` -> `PeriodGivenUp`).
    - `ConfirmReservation`: save, **dispatch, then** `ConfirmClaim` (`HoldGivenUp` -> `PeriodGivenUp`).
    - `CancelReservation`: save, dispatch (`[HoldGivenUp..., Cancelled]` -> single `ReservationCancelled`).
  - Add `internal sealed class ReservationEventMapper : IIntegrationEventMapper<Reservation>` turning `[HoldGivenUp..., Cancelled]` into one `ReservationCancelled`, and `[HoldGivenUp]` (without `Cancelled`) into `PeriodGivenUp`.
  - Register `services.AddDomainEvents()` (parameterless — F21), `services.AddDomainEventCheck<ReservationsDbContext>()`, and `services.AddIntegrationEventMapper<Reservation, ReservationEventMapper>()`.
- `tests/NEvo.Booking.Tests/`:
  - Update `Domain/ReservationTests.cs` for typed ids and `DomainEvents.Should().Equal(...)` (AC2), plus add unit tests for `ReservationEventMapper` (single vs split dispatch — R24, AC4).
  - Update `ModuleReferenceTests.cs`: allow `NEvo.Ddd` in `Reservations.Domain`, ensure `RoomManagement.Domain` has zero DDD references, and add assertion that no `*.Contracts` project contains any `IDomainEvent` type (AC6, AC9).

### Out of scope
- Changing `NEvo.Booking.Reservations.Contracts`, `NEvo.Booking.Reservations.Api` routes/JSON shapes, or database migrations (schema and wire contracts stay `Guid` — R22, AC17).
- Migrating `Availability` (`migrate-booking-availability`).
- Full test-renaming pass across all of `NEvo.Booking.Tests` (`standardize-booking-tests`).

## Requirements & Contracts

1. **No schema change**: EF Core pending model changes check in `NEvo.Booking.Tests` must pass with no new migration.
2. **No contract/HTTP JSON change (R22, AC17)**: all existing Booking scenario, contract, failure, and repeated-message tests pass in both Monolith and Services setups.
3. **Unit-testable aggregate (AC2)**: `ReservationTests` verifies domain rules and `DomainEvents` with no host, database, or mock.

## Testing & Verification

- Write any new tests (such as `ReservationEventMapperTests`) following R8 naming (`UnitOfWork_StateUnderTest_ExpectedBehavior`) and visible phases.
- Run targeted `NEvo.Booking.Tests` filters during iteration covering Domain, ModuleReference, Host/pending model changes, Reservation scenarios (Monolith & Services), Authorization, RefusalCode, Failure, Repeated messages, and SQL Server tests, then run the full `NEvo.Booking.Tests` suite once before finishing to catch any cross-module regression.

### Verification commands
```bash
dotnet build
dotnet test tests/NEvo.Booking.Tests --filter "FullyQualifiedName~Reservation|FullyQualifiedName~Authorization|FullyQualifiedName~RefusalCode|FullyQualifiedName~ModuleReference|FullyQualifiedName~Host|FullyQualifiedName~Failure|FullyQualifiedName~Repeated|Category=SqlServer"
dotnet test tests/NEvo.Booking.Tests --filter "Category!=SqlServer"
dotnet test tests/NEvo.Booking.Tests --filter "Category=SqlServer"
```
(Report explicitly if `Category=SqlServer` tests could not run due to missing local SQL Server.)
