# Standardize NEvo.Booking.Tests naming, phases, and full verification

## Goal

Bring every test in `tests/NEvo.Booking.Tests` under the documented testing standard (`UnitOfWork_StateUnderTest_ExpectedBehavior` with visible Arrange-Act-Assert / Given-When-Then phases), add an automated naming check, simplify redundant test boilerplate without losing any coverage of the 401 baseline cases, and verify the full Booking suite plus demo/UI flow (R6, R8, R13, AC5, AC8, AC10, AC13).

## Scope

### Owns
- `tests/NEvo.Booking.Tests/` (all test classes across root, `Domain/`, `Monolith/`, `Scenarios/`, `Services/`).
- Automated test-naming guard in `tests/NEvo.Booking.Tests/` verifying every `[Fact]` and `[Theory]` method in `NEvo.Booking.Tests` follows the three-part `UnitOfWork_StateUnderTest_ExpectedBehavior` pattern (AC13).

### Out of scope
- Renaming or restructuring tests outside `tests/NEvo.Booking.Tests` and new framework test projects (non-goal, R13).
- Changing Booking production code unless a genuine bug is uncovered by tests.

## Requirements & Contracts

1. **Three-part test names & visible phases (R8, R13, AC13)**:
   - Every `[Fact]` and `[Theory]` method in `tests/NEvo.Booking.Tests` has three underscore-separated parts (`UnitOfWork_StateUnderTest_ExpectedBehavior`).
   - Every test body has clearly visible Arrange-Act-Assert (or Given-When-Then) phases (comments or clearly separated phase helpers).
   - Add an automated reflection test in `NEvo.Booking.Tests` enforcing the three-part naming rule across the assembly.
2. **Full coverage parity with the 401 baseline cases (AC8)**:
   - Every business rule, integration contract, authorization check, transaction boundary, concurrency race, repeated-message check, and failure case covered by the 401 baseline tests (Monolith and Services, SQLite and SQL Server) remains covered.
   - Where tests are simplified, merged, or removed, include an explicit mapping table in the finish feedback listing each removed/merged test and the exact test that replaces it (AC8).
3. **End-to-end Booking verification (AC10)**:
   - Verify the demo script (`examples/BookingSystem/demo/demo-data.mjs` / `prepare-compose.mjs`) and Booking UI flow (make, change, and cancel a reservation on the screens if runnable in the environment, or report clearly what was run and any environment limits).

## Testing & Verification

Because the full `NEvo.Booking.Tests` suite took ~5m 44s at baseline (401 cases including `Category=SqlServer`), run it in logical filter parts during development, then run a final full verification pass covering all non-SQL-Server and `Category=SqlServer` tests (report explicitly if `NEVO_TEST_SQLSERVER` is unavailable locally).

### Verification commands
```bash
dotnet build
dotnet test tests/NEvo.Booking.Tests --filter "Category!=SqlServer"
dotnet test tests/NEvo.Booking.Tests --filter "Category=SqlServer"
```
(Also confirm `npm run typecheck`, `npm test`, `npm run build` in `examples/BookingSystem/web` if any UI/API check was touched, and verify demo script compatibility.)
