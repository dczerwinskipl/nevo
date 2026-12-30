# Migrate Booking Availability module to DDD building blocks

## Goal

Verify post-save audit behavior early, then refactor Booking's Availability module (`NEvo.Booking.Availability.Domain` and `NEvo.Booking.Availability`) to use `AggregateRoot<RoomId>`, strongly typed ids, `NEvo.Ddd.Refusal`, maintenance domain events, `MaintenanceAuditTrail`, and `AddDomainEventCheck<AvailabilityDbContext>`, keeping `RoomManagement` strictly free of DDD packages (R2, R3, R6, R11, R14, R17, R22, AC2, AC3, AC5, AC8, AC9, AC10, AC17).

## Scope

### Owns
- **Early risk verification (must run before refactoring all four maintenance handlers — `architecture.md` Risks):**
  - Add and run a test proving that calling `IAuditLog.Record(...)` inside an `IDomainEventHandler<T>` executed **after** `db.SaveRoomAsync(...)` (still inside the `[Audited]` command transaction) persists the audit entry on commit and rolls it back on failure.
- `examples/BookingSystem/NEvo.Booking.Availability.Domain/`:
  - Reference `NEvo.Ddd` (keeping only `LanguageExt.Core` + `NEvo.Ddd`; no Messaging, EF Core, or ASP.NET Core — R18, AC9).
  - Define module-local typed ids (`RoomId`, `HotelId` with `public static explicit operator Guid(HotelId id) => id.Value;`, `HoldId`, `ReservationId`, `MaintenanceId`, `ClaimId` as appropriate), each `readonly record struct` implementing `ITypedId<TSelf, Guid>` and overriding `ToString() => Value.ToString()` (D8, D26).
  - Replace local `Refusal` with `NEvo.Ddd.Refusal`.
  - Make `Room : AggregateRoot<RoomId>` raising maintenance domain events (`MaintenancePlanned`, `MaintenanceChanged`, `MaintenanceCompleted`, `MaintenanceCancelled`) via `Raise(...)`.
- `examples/BookingSystem/NEvo.Booking.Availability/`:
  - Reference `NEvo.Messaging.Ddd` and `NEvo.Ddd.EntityFramework`.
  - Remove `RefusalTranslation`; use `RefusalExtensions.ToException`.
  - Update `AvailabilityDbContext.ConfigureConventions` to call `builder.ConvertTypedIds(typeof(Room).Assembly)`.
  - Update permission binding to `bindings.For<Room>().Dimension(HotelScope.Hotel, r => (Guid)r.HotelId)`.
  - Audit all EF Core queries and in-memory LINQ sorts (`FreeRoomQueries`, `MaintenanceCommands`, etc.) so EF `Where` compares typed ids directly and any in-memory `OrderBy`/`ThenBy` uses `.Value` (F22).
  - Update the four maintenance command handlers (`PlanMaintenanceHandler`, `ChangeMaintenanceHandler`, `CompleteMaintenanceHandler`, `CancelMaintenanceHandler`) to save and then call `domainEvents.DispatchAsync(room, cancellationToken)`.
  - Add `internal sealed class MaintenanceAuditTrail(IAuditLog audit)` implementing `IDomainEventHandler<MaintenancePlanned>`, `IDomainEventHandler<MaintenanceChanged>`, `IDomainEventHandler<MaintenanceCompleted>`, `IDomainEventHandler<MaintenanceCancelled>`, recording `new AuditEvent("maintenance.<action>", Target: $"maintenance:{e.Maintenance}")` (verifying plain `Guid` text via `IFormattable`/`ToString()` — AC17).
  - Register `services.AddDomainEvents()` (parameterless — F21), `services.AddDomainEventCheck<AvailabilityDbContext>()`, and `MaintenanceAuditTrail` in `MessageHandlerExtractorConfiguration`.
- `tests/NEvo.Booking.Tests/`:
  - Finalize `ModuleReferenceTests.cs` enforcing AC9: `Reservations.Domain` and `Availability.Domain` reference only `NEvo.Ddd` and `LanguageExt.Core`; `RoomManagement.Domain` references only `LanguageExt.Core` and `RoomManagement` reaches no `NEvo.Ddd*` package; no `*.Contracts` project contains any `IDomainEvent` (AC6, AC9).
  - Update `Domain/AvailabilityRoomTests.cs` for typed ids and `DomainEvents.Should().Equal(...)` (AC2).

### Out of scope
- Touching `NEvo.Booking.RoomManagement` or `NEvo.Booking.RoomManagement.Domain` (stays CRUD without DDD — R11, AC9).
- Changing `NEvo.Booking.Availability.Contracts`, `NEvo.Booking.Availability.Api` JSON shapes, Booking UI code (`examples/BookingSystem/web`), or database migrations (R22, AC17).
- Full test-renaming pass across all of `NEvo.Booking.Tests` (`standardize-booking-tests`).

## Requirements & Contracts

1. **Post-save audit confirmed first**: run the audit-after-save test before converting the remaining maintenance handlers.
2. **No schema change**: EF Core pending model changes check passes with no new migration.
3. **RoomManagement untouched**: `RoomManagement` and `RoomManagement.Domain` have zero DDD references (R11, AC9).
4. **Booking front end and contracts stay green (AC10, AC17)**: run the front-end checks in `examples/BookingSystem/web` (`npm run typecheck`, `npm test`, `npm run build`) to confirm UI compatibility.

## Testing & Verification

- Write any new tests (post-save audit, `MaintenanceAuditTrail`, domain rules) following R8 naming (`UnitOfWork_StateUnderTest_ExpectedBehavior`) and visible phases.
- Run targeted `NEvo.Booking.Tests` filters during iteration covering Availability, Reservation, Claim, Authorization, RefusalCode, ModuleReference, Host, Failure, Repeated, and `Category=SqlServer`, then run the full `NEvo.Booking.Tests` suite before finishing so no hold, race, authorization, or refusal regression leaks into `standardize-booking-tests`.
- Run front-end verification in `examples/BookingSystem/web`.

### Verification commands
```bash
dotnet build
dotnet test tests/NEvo.Booking.Tests --filter "FullyQualifiedName~Availability|FullyQualifiedName~Reservation|FullyQualifiedName~Claim|FullyQualifiedName~Authorization|FullyQualifiedName~RefusalCode|FullyQualifiedName~ModuleReference|FullyQualifiedName~Host|FullyQualifiedName~Failure|FullyQualifiedName~Repeated|Category=SqlServer"
dotnet test tests/NEvo.Booking.Tests --filter "Category!=SqlServer"
dotnet test tests/NEvo.Booking.Tests --filter "Category=SqlServer"
```
And in `examples/BookingSystem/web`:
```bash
npm run typecheck
npm test
npm run build
```
