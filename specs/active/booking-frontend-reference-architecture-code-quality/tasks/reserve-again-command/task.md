# Make Reserve again one repeatable hotel-scoped command

R15/21, AC5–7/15/31. Reproduce E3/E5 first with failing tests including lost reply then cancellation. Implement ReserveAgain in Reservations domain, handlers and API with the five fields HotelId, ReservationId, NewReservationId, Version and OperationId, Command<SavedReservation>, IRepeatableMessage and hotel binding, checks, one SaveChanges, fresh Availability hold per attempt, cancellation event and compensation in order. Connect current web action to one request with stable retry identity. Document each failure row in Booking README with both modules’ state, release owner and deadline.

## Acceptance

Run N1/N2 and concurrency tests in both deployments. Inject every backend failure-table case including silent Availability, lost replies and precommit failure. Verify both reservation writes or neither, fresh deadline, no extension, K6/K9 and no third reservation. Supply row-by-row evidence before removing OldKeptAlert and both translations (AC6a).

Row 8 replaces reserve-again. Use D-18 and D-5. Extend T46–48 through this command including changed contents, late messages and confirmation of exactly the stored days. Preserve the existing failure table’s distinction between rollback in one host and expiring holds between hosts.

## Verification and handoff

AC36 applies before code changes. Confirm recorded owner approval of findings and relevant APIs. Characterize existing behaviour before edits. Keep the example runnable. Use R44 tests with separate preparation, action and checks, names What_When_Expected and one behaviour each. List changed expectations with their requirement and map old guarantees to new test names. Run dotnet build then dotnet test synchronously at the root.

Run dotnet test tests/NEvo.Booking.Tests --filter Category=SqlServer with SQL Server enabled in both deployments. Use test clocks for expiry.

For every affected command test N1/N2, AC28–29 and AC48/52–55 in both deployments. Bind hotelId, load by id and hotel, compare unauthorized 403 bytes for existing and absent hotels, test wrong-hotel 404, changed-hotel reuse, same bytes on replay without replayed, expired IDs, lost rights, simultaneous requests and killed connections. Keep errors as Either to the boundary. Update the present UI and its tests together. Remove touched suppressions. In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.

Run nevo-specflow docs check and refresh indexes with --write if needed.
