# Keep hotels with a name in RoomManagement

Gap M2 and the decisions U7 and U8: today a hotel is only an id. This Task adds hotels as data, with a read and three actions.

## Scope

- Domain: `Hotel` with an id, a name and a version for simultaneous changes, beside `Room`.
- Table `rooms.Hotels` and one migration `Hotels` that only adds it. No reference between `Rooms` and `Hotels`.
- R4 `GET /api/hotels`, A1 `POST /api/hotels`, A2 `/api/hotels/rename`, A3 `/api/hotels/delete`, with the rules, refusal codes and answers of "R4: hotels", "A1 to A3: hotels" and "What a screen gets".
- The permission `hotels.manage`, scoped by hotel, for the role `hotel-manager`: in the service and in the role template of the monolith.
- `Iam__Bootstrap__Grants__6` = `hotels.manage` in the launch profile of the monolith. Without it `admin` can no longer assign `hotel-manager`.
- Audit: `hotel.added`, `hotel.renamed`, `hotel.deleted`.
- `development.local-setup`: an existing `booking-iam.db` does not get the new right; delete the file and run the demo script again.

**What must be right**

- Registering a room does not look at the list of hotels and works as before (C1).
- Rooms out of use count as rooms when a hotel is deleted.
- Adding in a hotel without the right is 403. Renaming or deleting there is the same 404 as for a hotel that does not exist.
- `hotel.already-added` is checked before the name.

## Tests

- Unit tests of `Hotel`.
- Scenarios in every mode: name, rename, delete, name again; every refusal; another hotel; a hotel with a room out of use; reception reads the name; the audit log; `hotels.manage` in the answer of R1.
- `MonolithHostTests`, `ServiceHostTests`, `MonolithSqlServerTests` and `ServicesSqlServerTests` compare exact lists of tables or migrations and get the new one. No other existing test changes.

## Verification

- `dotnet build` and `dotnet test` from the root
- The `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in the feedback.
- `nevo-specflow docs check`
