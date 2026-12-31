# Distinguish stale client versions from lost database races

Row 3, F6, A8/A27. Add HasVersion, VersionOf and RequireVersion in NEvo.EntityFramework with a random shadow concurrency token maintained by AddTransactionalDbContext. Add OutdatedVersionException in NEvo.Transactions per draft. Document both APIs, read projections, compatibility and retry semantics in package references and transaction-model.

Package tests cover insert, tracked update, unchanged save, recreation, no opt-in, stale no-op and concurrent write after the check. Show ordinary races can retry and derived outdated conflicts never retry. Both map to 409 outside F5. Check SQLite and run both SQL Server suites. Run `dotnet test tests/NEvo.EntityFramework.Tests --filter Category=SqlServer` for the new package tests and `dotnet test tests/NEvo.Ddd.EntityFramework.Tests --filter Category=SqlServer` for consumer regressions. Confirm both execute SQL Server tests.

## Verification and handoff

AC36 applies before code changes. Confirm recorded owner approval of findings and relevant APIs. Characterize existing behaviour before edits. Keep the example runnable. Use R44 tests with separate preparation, action and checks, names What_When_Expected and one behaviour each. List changed expectations with their requirement and map old guarantees to new test names. Run dotnet build then dotnet test synchronously at the root.

Keep existing package directions and opt-in behaviour. Add no package or reference. For each F change include package tests, compatibility notes and a before/after consumer comparison for AC39.

Run nevo-specflow docs check and refresh indexes with --write if needed.
