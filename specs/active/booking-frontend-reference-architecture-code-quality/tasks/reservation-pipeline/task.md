# Move reservation commands to the host operation store

Row 6, A1–8/18/21/27, S7. Move Reservations to D-18 use-case files with room hold coordination shared only as designed. Replace ReservationAccess, runners, side channels and domain versions with command bindings, typed results, F6 and standard endpoints. In Booking.Hosting configure OperationsDbContext, one operations.Operations table per host and up to three tries for store races including inter-module messages. Migrate existing entities and remove only Reservations’ old table without copying outcomes. Keep RoomManagement working until row 7. Update web requests, demo, README and walkthrough together.
 
Before retiring old handling, run T46–48 on Reserve and Change period against both implementations, including two-host different contents after rollback. Require the new cases green before removal. Verify T43/44/49, real room refusal, exhausted retries, no Reservations audit and no hidden retry on stale version. Compare upgraded and empty databases including lost answers across upgrade. Test handler registration against assembly types with a missing-handler control.

## Verification and handoff

AC36 applies before code changes. Confirm recorded owner approval of findings and relevant APIs. Characterize existing behaviour before edits. Keep the example runnable. Use R44 tests with separate preparation, action and checks, names What_When_Expected and one behaviour each. List changed expectations with their requirement and map old guarantees to new test names. Run dotnet build then dotnet test synchronously at the root.

Run dotnet test tests/NEvo.Booking.Tests --filter Category=SqlServer with SQL Server enabled in both deployments. Use test clocks for expiry.

For every affected command test N1/N2, AC28–29 and AC48/52–55 in both deployments. Bind hotelId, load by id and hotel, compare unauthorized 403 bytes for existing and absent hotels, test wrong-hotel 404, changed-hotel reuse, same bytes on replay without replayed, expired IDs, lost rights, simultaneous requests and killed connections. Keep errors as Either to the boundary. Update the present UI and its tests together. Remove touched suppressions. In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.

Run nevo-specflow docs check and refresh indexes with --write if needed.

Exercise lost commit acknowledgements on both sides of the commit and terminate an active connection from outside. Repeat the guarantee matrix for both hosts. Keep A25 visible as a baseline failure until management-pipeline.
