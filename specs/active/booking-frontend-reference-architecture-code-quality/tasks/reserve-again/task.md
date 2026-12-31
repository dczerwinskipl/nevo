# Replace the two requests with one ReserveAgain command

R15/21, AC5–7/15/31. Reproduce E3/E5 first with failing tests including lost reply then cancellation. Implement ReserveAgain in Reservations domain, handlers and API with the approved four fields, checks, one SaveChanges, operation-keyed Availability hold, cancellation event and compensation in order. Connect current web action to one request with stable retry identity. Document each failure row in Booking README with both modules’ state, release owner and deadline.

## Acceptance

Run N1/N2 and concurrency tests in both deployments. Inject every backend failure-table case including silent Availability, lost replies and precommit failure. Verify both reservation writes or neither, fresh deadline, no extension, K6/K9 and no third reservation. Supply row-by-row evidence before removing OldKeptAlert and both translations (AC6a).

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
Run dotnet build then dotnet test synchronously at the root.
Run dotnet test tests/NEvo.Booking.Tests --filter Category=SqlServer with SQL Server enabled. Use a test clock for time limits.
In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.
Run nevo-specflow docs check and refresh indexes with --write if needed.
