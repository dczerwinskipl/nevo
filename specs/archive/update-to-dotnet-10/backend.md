# Design & contracts

## Package ownership & contracts

The migration covers the entire checkout. Keep shared targeting in `Directory.Build.props`, dependency versions in `Directory.Packages.props` and SDK selection in `global.json`. Check project-level overrides and the AppHost SDK independently. Preserve the existing solution membership and verify the separate event-sourcing test project identified in the [overview](overview.md).

At implementation time, record the selection date, release or package metadata sources, old and new SDK and package versions, and compatibility reasons for exceptions. Use stable .NET 10 releases for the SDK, ASP.NET Core, EF Core and corresponding Extensions packages. Check Aspire SDK, hosting and client integrations together against the selected SDK. Independently versioned components need compatible releases. Avoid floating pins. Explain each additional dependency change with a restore, compile or runtime constraint.

Keep Aspire in ExampleApp. ServiceDefaults must retain service discovery, HTTP resilience, telemetry and health checks. A minimal NEvo consumer must remain able to omit messaging, authorization and persistence.

## Central configuration and migration

Use the repository's existing MSBuild imports and NuGet Central Package Management. Centralize version selection while retaining each project's choice of references. Shared PackageVersion entries do not install dependencies into every project.

| Authority | Change | Guard against drift |
| --- | --- | --- |
| Root `Directory.Build.props` | Set TargetFramework to net10.0 once. Retain nullable and implicit using defaults. | Keep the parent import in `tests/Directory.Build.props`. Remove local LangVersion preview in NEvo.Core and NEvo.Messaging so the .NET 10 SDK selects stable C# 14. |
| Root `Directory.Packages.props` | Keep ManagePackageVersionsCentrally enabled and set CentralPackageVersionOverrideEnabled to false. Maintain one version per explicit package ID. | Keep PackageReference items versionless. Preserve IncludeAssets and PrivateAssets. Do not opt projects out of central management. |
| Root `global.json` | Pin sdk.version with latestPatch roll-forward. Resolve the Aspire project SDK by its supported SDK name through msbuild-sdks. | Refer to that SDK by name only in AppHost. SDK resolution precedes ordinary package restore. Keep explicit Aspire PackageReference versions in the central NuGet file. |

### Standalone test project

In `tests/NEvo.Ddd.EventSourcing/NEvo.Ddd.EventSourcing.Tests.csproj`, remove the redundant property group. The root and test props already provide all five settings after retargeting. Remove Version from FluentAssertions, Microsoft.NET.Test.Sdk, Moq, xunit, xunit.runner.visualstudio and coverlet.collector. All six already have matching central entries. Preserve the existing project reference and asset filters. Do not copy the other test project's dependency list or merge the two projects.

### Compatibility and coupling

Restore the aligned platform packages together. Inspect direct and transitive dependencies for downgrade conflicts, especially OpenIddict with EF Core, Swagger tooling with ASP.NET Core OpenAPI, and ServiceDefaults with Aspire. These are compatibility checks, not confirmed failures. If System.Linq.Async overlaps with platform operators, identify the affected calls and resolve only the demonstrated conflict. Keep optional cleanup in [Research](research.md).

Preserve the current project graph. Core stays independent, CQRS remains usable without EF, web or authorization, and SQLite remains test-only in the EF packages. No public API or DI contract changes are designed. No new runtime waits, shared schemas or cross-service database access are introduced. Compare project references and restored dependencies before and after the upgrade. Escalate any required new dependency or change to these boundaries for owner review.

### Aspire and developer environment

Use the selected Aspire release's supported AppHost SDK declaration and hosting references. Check which references the SDK supplies implicitly to avoid duplicates. Preserve ServiceDefaults registrations, SQL volume and service wiring. Keep container startup separate from normal build and test.

In `.github/workflows/dotnet.yml`, configure setup-dotnet with `global-json-file: global.json`, remove the 9.0.x selector and legacy Aspire workload step, and keep the restore, build and test sequence. Verify the standalone project explicitly in CI as well. This adds a separate build but covers the gap left by solution membership.

Update `docs/development/architecture-overview.md` and the framework description in `.nevo/agent-instructions.md`. Correct `docs/development/local-setup.md` with the SDK policy, actual AppHost path, container and HTTPS setup, and the three hosted APIs. In `docs/usage/installation.md`, state the consumer target floor and retain the link to setup for SDK selection.

## Data and persistence

Keep EF Core runtime, design tooling and SQL Server and SQLite providers compatible. Preserve existing mappings, migrations, database names and transaction ownership. No schema redesign or destructive reset is part of this migration. SQLite coverage exercises relational behavior. The live SQL Server check independently verifies provider startup and connectivity.

## Invariants

- Preserve handler order, cancellation, context isolation, authorization checks and event fan-out, including early termination on rollback.
- Preserve inbox duplicate detection, outbox atomicity, transaction enlistment, retries and rollback outcomes.
- Preserve the AppHost graph. Identity uses IdentitySql. ServiceB uses ServiceBSql and Identity. ServiceA uses ServiceASql, Identity and ServiceB. Both dependent services receive the Identity HTTPS URL. Keep existing resource references and readiness dependencies.

## Errors and recovery

Resolve restore conflicts, ambiguous APIs and startup failures at their source. Keep compatibility fixes traceable to the failing operation. Do not mask failures by disabling suites, suppressing checks or falling back to .NET 9. Missing container support or an unavailable SQL Server leaves the smoke check incomplete. Record the failing resource and sanitized diagnostics, correct the prerequisite or defect and repeat the check. Preserve persistent volumes and omit credentials from evidence.

## Verification

Record the environment, commands, results and any outstanding failures against the overview criteria.

1. From a clean checkout, compare `dotnet --version` with the SDK policy. Enumerate tracked projects and inspect effective TargetFramework and TargetFrameworks. Each must resolve exclusively to net10.0. Check that CI provisions the same SDK policy and runs restore, build and test without legacy workload assumptions.
   - Audit tracked project XML and repository imports, including conditional items, for local TargetFramework or TargetFrameworks, versioned SDK declarations, PackageVersion entries outside the central file, and PackageReference Version or VersionOverride in attribute or child form. Reject local duplicates even if values match.
   - For each project (29 at baseline), use `dotnet msbuild <project> -getProperty:TargetFramework,TargetFrameworks,LangVersion,ManagePackageVersionsCentrally -getItem:PackageReference,PackageVersion`. Confirm net10.0, stable C# 14, central management enabled and a unique central entry for each explicit package. Distinguish SDK-generated items from authored references. After restore compare direct resolved versions with the selected pins and investigate discrepancies.
2. Run `dotnet restore`, `dotnet build` and `dotnet test` at the root. Record suite names and passed, failed and skipped counts. Reconcile discovery against the nine solution test projects at baseline, including EF Core and messaging persistence. Investigate missing suites or new skips. Separately run restore and build against the exact out-of-solution path in the overview.
3. With the documented container runtime and local HTTPS prerequisites, run `dotnet run --project examples/ExampleApp/NEvo.ExampleApp.Orchestration/NEvo.ExampleApp.Orchestration.AppHost`. Capture dashboard or log evidence for sql, each database and each hosted API. Confirm successful database access and service readiness using health checks where mapped or equivalent successful requests. Check for migration, discovery and connection errors. A running host alone is insufficient. Documents.Api only needs to build.
4. Check setup, CI and consumer guidance against the verified commands. State the minimum target, SDK policy, Aspire prerequisites, launch path and any required consumer changes. Review [Research](research.md) against the final dependency graph and report optional candidates separately.
