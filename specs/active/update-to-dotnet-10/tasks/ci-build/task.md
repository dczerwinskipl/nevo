# Use the shared SDK and build the standalone project in CI

## Deliverable

Cover CI in AC1, AC2 and AC5. In .github/workflows/dotnet.yml select the SDK through setup-dotnet global-json-file pointing to global.json. Remove the 9.0.x selector and legacy Aspire workload step. Preserve triggers and solution restore, build and test. Explicitly restore and build tests/NEvo.Ddd.EventSourcing/NEvo.Ddd.EventSourcing.Tests.csproj separately. Keep live container startup outside this workflow.

## Proof

Check workflow syntax, paths and order. Reproduce the workflow commands synchronously in a clean environment with the pinned SDK and no .NET 9 dependency. Confirm dotnet restore, dotnet build and dotnet test succeed for the solution and the standalone build succeeds with its own restore. Record SDK, commands, results and any differences between local verification and hosted CI.
