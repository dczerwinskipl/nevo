# Protect room and hotel writes including deletion replay

R10–14/24/29, AC1–3/5/23/28/29/32. Characterize creates, edits and deletion first. Apply Operations to RoomManagement domain, persistence and API with its own migration, UserOperations and cleaner. Version all reads, require seen tokens for changes, deactivation, rename and deletion. Keep creates distinct. Adapt existing Booking web callers, demo and walkthrough together. Before adapting useAddRoom.ts, add a passing characterization of the existing changed-input retry, including the second request and its 401 behaviour. Keep that baseline green here. Leave the failing-before E2 regression, removal of the hidden update and visible S6/V6 change to management-ui.

## Acceptance

Repeat backend Verification matrix per command in both deployments including simultaneous writes, stopped host and expiry. Prove old tokens fail after hotel recreation, deletion replay checks recorded scope against current rights, malformed/unauthorized requests leave no row and changed creates never update.

Preserve the working example. Record replaced tests and their successors, and cite the requirement for each changed expectation (AC15). Remove lint suppressions for touched code once lint is installed.
Run dotnet build then dotnet test synchronously at the root.
Run dotnet test tests/NEvo.Booking.Tests --filter Category=SqlServer with SQL Server enabled. Use a test clock for time limits.
In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.
Run nevo-specflow docs check and refresh indexes with --write if needed.
