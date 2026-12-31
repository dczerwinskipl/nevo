# Isolate Availability holds across reservation attempts

Row 5, revised D-5, A6/28, R51. In Booking Reservations and Availability first capture T11/11a and reproduce the old derived-id failures with T46–48. Exercise changed contents at the hold boundary before the operation store permits them. Introduce a fresh HoldId per handler attempt. Permit only open holds of the same reservation for identical days to coexist. Keep firm, overlapping different dates, maintenance and other reservations exclusive. Reject a proposal of the existing days in Reservations with room.not-available. Keep existing public messages.
 
Prove actual held and confirmable days, expiry, independent users and releases, late HoldRoom and ReleaseHold in both orders between services, and rollback in both deployments. Run races on SQL Server. Record the temporary overlap limitation in Booking README. Keep the existing identity store working until row 6 proves the full API cases.

## Verification and handoff

AC36 applies before code changes. Confirm recorded owner approval of findings and relevant APIs. Characterize existing behaviour before edits. Keep the example runnable. Use R44 tests with separate preparation, action and checks, names What_When_Expected and one behaviour each. List changed expectations with their requirement and map old guarantees to new test names. Run dotnet build then dotnet test synchronously at the root.

Run dotnet test tests/NEvo.Booking.Tests --filter Category=SqlServer with SQL Server enabled in both deployments. Use test clocks for expiry.

Run nevo-specflow docs check and refresh indexes with --write if needed.

Apply the backend Verification split. Inject delayed messages only between services. In the monolith verify the equivalent rollback cases without delayed delivery. Record the known A25 fixture failure separately until management-pipeline repairs it.
