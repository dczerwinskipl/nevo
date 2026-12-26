# Remove the old example and finish the documentation

Last Task: `examples/ExampleApp` disappears, and nothing refers to it any more (AC7, AC9).

## Scope

- **First** check the table of old and new tests from `booking-authorization` against "What the replacement must preserve". Add what is missing before you delete something.
- Delete `ServiceA`, `ServiceB`, the rest of `examples/ExampleApp` and `tests/NEvo.ExampleApp.Tests`, also from `NEvo.sln`.
- **Docs that still name them:** `guides.quick-start` (its description of the old endpoints is wrong today already), `guides.installation`, `guides.inbox-outbox`, `docs/usage/README.md`, `development.architecture-overview`,
  `development.coding-conventions`, `development.package-boundaries`, `development.testing`, `development.local-setup`, `packages.classification`, `packages.nevo-messaging-entityframework`, `README.md`, and the comment in
  `.github/workflows/dotnet.yml`. Search for more; this list is from the time of planning.
- `development.testing`: `NEvo.Booking.Tests`, `NEvo.EventSourcingExample.Tests` and the SQL Server tests of the outbox. Statements that SQL Server coverage is missing are partly out of date.
- **No knowledge may stay only in this Specification.** Compare the table "Documentation" in the architecture with `docs/` and close what is missing.

## Verification

Final check of the whole change (AC9):

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
- `dotnet list NEvo.sln package --vulnerable --include-transitive` reports nothing new
- In `web/iam`: `npm ci` and `npm run build`, then `dotnet build examples/IamConsole/NEvo.IamConsole.Host`, and `docker build --file examples/IamConsole/Dockerfile --target iam .`
- A search for `ExampleApp`, `ServiceA` and `ServiceB` outside `specs/` finds nothing about the old example. The document id `guides.example-app-walkthrough` and its file name stay.
- A table in the feedback: each acceptance criterion with the test or the check that shows it
