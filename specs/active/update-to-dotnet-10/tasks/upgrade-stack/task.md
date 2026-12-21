# Centralize the .NET 10 and Aspire migration

## Deliverable

Cover AC1, AC2 and AC5 for local builds. Capture baseline project references, test discovery and available dependency evidence. Record selection date, release sources, old and new pins and reasons for compatibility exceptions. Select latest stable .NET 10 SDK and platform packages plus latest compatible stable Aspire.

- Use global.json for SDK and Aspire MSBuild SDK pins, Directory.Build.props for net10.0, and Directory.Packages.props for NuGet versions. Disable version overrides. Keep the tests parent import and remove both local preview language settings.
- Normalize tests/NEvo.Ddd.EventSourcing/NEvo.Ddd.EventSourcing.Tests.csproj as specified in backend. Remove redundant properties and six versions, preserving assets, references and solution membership.
- Align Extensions, ASP.NET Core, EF Core providers and tools, AppHost, ServiceDefaults and integrations. Make only required restore and compile fixes across src, tests and examples. Preserve the AppHost graph. Check async LINQ overlap, OpenAPI and identity compatibility. Leave optional cleanup for owner review.
- Preserve downward references, APIs, DI and transaction and messaging semantics. Characterize affected behavior before any necessary refactor. Escalate new dependencies or contract changes.

## Proof

Audit declarations and evaluated MSBuild properties and items per backend Verification across every tracked project (29 at baseline). Reject duplicate local pins even if equal, verify C# 14 and compare resolved dependencies and project edges with baseline. Record dotnet --version. From a clean checkout run dotnet restore, dotnet build and dotnet test synchronously at root. Reconcile all nine solution suites including relational coverage and report counts and skips. Explicitly restore and build the standalone project above. Require clean passes and distinguish tooling or baseline failures from regressions.
