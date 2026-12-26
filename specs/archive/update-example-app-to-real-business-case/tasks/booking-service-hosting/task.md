# Run RoomManagement and Availability as separate services

The first split. It must need no change in a module (R4). The scenario tests of the monolith now also run against services.

## Scope

- `NEvo.Booking.ServiceHosting`: everything that only a split needs, in one project, so that a reader sees its cost. The monolith does not reference it.
  - one context for inbox and outbox with migrations, and the delivery of the outbox;
  - `/dispatch` that requires a permission as a whole and rejects events without a handler;
  - calls to other services with client credentials. Resolve the client factory when a message is sent, as `ServiceBDispatch.cs` does; otherwise the host waits for itself (known issue).
- `NEvo.Booking.RoomManagement.Service` and `NEvo.Booking.Availability.Service`, each with its own database.
  - RoomManagement sends its events to Availability and answers `GetRoomNames`.
- Clients of the services in the setup of the identity host. `examples/IamConsole` compiles `IdentitySetup.cs`, so prefer configuration over a change of that file.
- Users of the services come from `local-roles` for now.

**If a module file has to change, stop and look for the reason.** The split may only change hosts and configuration. A real defect of a module is corrected for both setups and named in the feedback.

## Tests

- The second setup in the frame of the scenario tests: separate hosts on **real ports**, connected over REST, with the identity host in the test process. All existing scenarios run in both setups.
- `/dispatch`: 401 without a token, 403 for a user, success for the other service. A service cannot run a command of a user (403).
- Availability is stopped while a room is registered: the room is known after the restart.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- `git diff --stat` shows no change in the module projects, or the feedback explains each one
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
