# Make reservation writes versioned and safe to replay

R10–14/21/29, AC1/2/5/15/28–32. First characterize writes, audit, races and E6 with API and UI regressions. Add only the two example Operations projects per API draft and narrow ModuleReferenceTests exception. Implement N1/N2 runner, permissions, fingerprint, locking, separate acceptance, atomic result, post-rollback refusal and cleanup. Integrate Reservations domain, persistence, reads and endpoints with one migration, opaque random concurrency tokens and UUIDv7 identities for all existing user commands. Apply D-5/6 including K12. Adapt current web requests, retry snapshots, demo and walkthrough together. Keep Reserve again for its own Task.

## Acceptance

In NEvo.Booking.Tests run the full backend Verification operation matrix in both deployments per command including no-op, bad input, rights, changed contents, replay after edits, simultaneous hosts, killed connections, audit and clock-driven cleanup. Prove E6 changed days cannot replay the first proposal. Record both SQL race expectations as 503 operation.try-again.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
Run dotnet build then dotnet test synchronously at the root.
Run dotnet test tests/NEvo.Booking.Tests --filter Category=SqlServer with SQL Server enabled. Use a test clock for time limits.
In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.
Run nevo-specflow docs check and refresh indexes with --write if needed.
