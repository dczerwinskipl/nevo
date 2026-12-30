# Standardize NEvo.Booking.Tests naming, phases, and full verification

## Goal

Bring every test in `tests/NEvo.Booking.Tests` under the documented testing standard (`UnitOfWork_StateUnderTest_ExpectedBehavior` with visible Arrange-Act-Assert / Given-When-Then phases), add an automated naming check, simplify redundant boilerplate in the spirit of `code-readability.md` without losing any coverage of the 401 baseline cases, verify AC10 end to end, and run the full solution test suite to verify AC1 (R6, R8, R13, R25, AC1, AC5, AC8, AC10, AC13, AC18).

## Scope

### Owns
- `tests/NEvo.Booking.Tests/` (all test classes across root, `Domain/`, `Monolith/`, `Scenarios/`, `Services/`).
- Automated test-naming guard in `tests/NEvo.Booking.Tests/` verifying every `[Fact]` and `[Theory]` method in `NEvo.Booking.Tests` follows the three-part `UnitOfWork_StateUnderTest_ExpectedBehavior` pattern (AC13).

### Out of scope
- Renaming or restructuring tests outside `tests/NEvo.Booking.Tests` and new framework test projects (non-goal, R13).
- Changing Booking production code unless a genuine bug is uncovered by tests.

## Requirements & Contracts

1. **Three-part test names & visible phases (R8, R13, AC13):**
   - Every `[Fact]` and `[Theory]` method in `tests/NEvo.Booking.Tests` has three underscore-separated parts (`UnitOfWork_StateUnderTest_ExpectedBehavior`).
   - Every test body has clearly visible Arrange-Act-Assert (or Given-When-Then) phases (comments or clearly separated phase helpers).
   - Add an automated reflection test in `NEvo.Booking.Tests` enforcing the three-part naming rule across the assembly.
2. **Full coverage parity with the 401 baseline cases (AC8):**
   - Every business rule, integration contract, authorization check, transaction boundary, concurrency race, repeated-message check, and failure case covered by the 401 baseline tests (Monolith and Services, SQLite and SQL Server) remains covered.
   - Where tests are simplified, merged, or removed, include an explicit mapping table in the finish feedback listing each removed/merged test and the exact test that replaces it (AC8).
3. **End-to-end Booking verification (AC10):**
   - Run the front-end checks in `examples/BookingSystem/web` (`npm run typecheck`, `npm test`, `npm run build`).
   - Verify the demo script and end-to-end reservation flow in **both setups that support them** (per `examples/BookingSystem/README.md` and `docs/usage/example-app-walkthrough.md`):
     1. **Docker Compose (UI + microservices):** from `examples/BookingSystem`, run `node demo/prepare-compose.mjs`, `docker compose up --build --wait`, and `node demo/demo-data.mjs microservices`, then sign in on `http://localhost:7209` as `rafal` and **make, confirm, change dates, and cancel** one reservation on the screens.
     2. **.NET Aspire (`NEvo.Booking.AppHost`, monolith and microservices profiles):** start `--launch-profile monolith` + `node examples/BookingSystem/demo/demo-data.mjs monolith` (and `--launch-profile microservices` + `demo-data.mjs microservices` with the UI/Vite or API calls) and confirm the create/confirm/change/cancel scenario succeeds.
   - **If Docker/Compose or browser UI verification cannot be executed in this environment, do NOT finish the Task silently with only a remark:** ask the owner in the session to perform the manual screen check or explicitly accept leaving AC10's screen check open.

## Testing & Verification

Because the full `NEvo.Booking.Tests` suite takes ~6 minutes (including `Category=SqlServer`), run it in logical filter parts during development, then run both `NEvo.Booking.Tests` passes **and** the full solution suite (`dotnet test`) as the final implementation check (AC1, AC8). Report explicitly if `NEVO_TEST_SQLSERVER` is unavailable locally.

Note (agent note `46921c2f`): if only `OutboxDeliveryWorkerTests.ADatabaseThatGoesAwayAndComesBack_OnSqlServer` fails with a 1-minute timeout during parallel `dotnet test` load, re-run `dotnet test tests/NEvo.Messaging.EntityFramework.Tests` standalone before investigating a regression.

### Verification commands
```bash
dotnet build
dotnet test tests/NEvo.Booking.Tests --filter "Category!=SqlServer"
dotnet test tests/NEvo.Booking.Tests --filter "Category=SqlServer"
dotnet test
```
And in `examples/BookingSystem/web`:
```bash
npm run typecheck
npm test
npm run build
```
