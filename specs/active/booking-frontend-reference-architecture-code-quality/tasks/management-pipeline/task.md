# Migrate room and hotel writes and remove the Booking runners

Row 7 replaces management-writes. Retain its built code and review its guarantees before migration. Reproduce A25 in both SQL setups, then correct RoomManagementOperationSqlTests to delete a hotel without rooms. Preserve the two-host and killed-transaction assertions. Characterize existing add-room retry and 401 for the later E2 repair.
 
Apply row 6 to RoomManagement rooms and hotels, including host store registration, D-18, F6, route bindings, web, demo and walkthrough. Migrate existing rows and drop its UserOperations table without copying outcomes. Remove RoomManagementAccess, both Booking.Operations projects, references, exceptions and obsolete migrations infrastructure where safe for upgrades. Test clean and upgraded stores, all N10 rows including T40–42, deletion replay after recreation and expiry, stale no-op, atomic races and create never updating. Check handler registration, module direction and service-provider dependencies by type with failing controls. Cover A1–9/18/21/24/25/27 and S7.

## Verification and handoff

AC36 applies before code changes. Confirm recorded owner approval of findings and relevant APIs. Characterize existing behaviour before edits. Keep the example runnable. Use R44 tests with separate preparation, action and checks, names What_When_Expected and one behaviour each. List changed expectations with their requirement and map old guarantees to new test names. Run dotnet build then dotnet test synchronously at the root.

Run dotnet test tests/NEvo.Booking.Tests --filter Category=SqlServer with SQL Server enabled in both deployments. Use test clocks for expiry.

For every affected command test N1/N2, AC28–29 and AC48/52–55 in both deployments. Bind hotelId, load by id and hotel, compare unauthorized 403 bytes for existing and absent hotels, test wrong-hotel 404, changed-hotel reuse, same bytes on replay without replayed, expired IDs, lost rights, simultaneous requests and killed connections. Keep errors as Either to the boundary. Update the present UI and its tests together. Remove touched suppressions. In examples/BookingSystem/web run npm run typecheck, npm test, npm run lint and npm run build.

Run nevo-specflow docs check and refresh indexes with --write if needed.
