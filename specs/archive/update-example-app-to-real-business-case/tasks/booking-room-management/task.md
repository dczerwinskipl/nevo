# Build the first module and the monolith

RoomManagement from the endpoint to the database, in the monolith host. This Task sets the pattern that the other two modules follow.

## Scope

- `NEvo.Booking.RoomManagement.Contracts`: events `RoomRegistered` and `RoomDeactivated` with the room id as order key, and the query `GetRoomNames`.
- `NEvo.Booking.RoomManagement`: register, change, deactivate and list rooms; answer `GetRoomNames`; own `DbContext` with its own schema and migrations.
- `NEvo.Booking.RoomManagement.Api`: the endpoints. Only this project knows HTTP.
- `NEvo.Booking.Monolith`:
  - all contexts of the business data share one connection and one transaction; **no outbox and no inbox**;
  - migrations run one after another before the host starts;
  - Swagger, `ServiceDefaults`, bearer tokens and `local-roles` from configuration. `booking-authorization` replaces this with embedded IAM.
- **Permissions** on the commands of users, with the scope `hotel`. Lists show only permitted rows, and an absent and an invisible room give the same answer. `GetRoomNames` is for other modules and has no permission of
  its own.
- **Audit:** one log per host, not per module, in an `AuditDbContext` that tracks the module's context. The store needs a name and must be the default store, otherwise every audited handler fails.
- The hotel is only an id and the scope of the roles; there is no module for hotels.

## Tests

In `tests/NEvo.Booking.Tests`:

- **The frame for the scenario tests.** A scenario knows a system with an HTTP address per module and users with roles, and does not know the setup. The second setup is added in `booking-service-hosting` without changes
  to the scenarios. A step that waits for an event polls for a short time.
- Scenarios of this module, with roles, hotel scope and audit (AC15).
- **References (AC1):** read the project files. Domain references only LanguageExt; Contracts no other module; the module project no host and no transport package. The test covers modules that are added later by itself.
- The migrations run on SQL Server (`Category=SqlServer`). On SQLite, `EnsureCreated` makes the tables of the first context only, so create them per context.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
