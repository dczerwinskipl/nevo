# Design & contracts

## Package ownership & contracts

The migration covers the entire checkout. Keep shared targeting in `Directory.Build.props`, dependency versions in `Directory.Packages.props` and SDK selection in `global.json`. Check project-level overrides and the AppHost SDK independently. Preserve the existing solution membership and verify the separate event-sourcing test project identified in the [overview](overview.md).

At implementation time, record the selection date, release or package metadata sources, old and new SDK and package versions, and compatibility reasons for exceptions. Use stable .NET 10 releases for the SDK, ASP.NET Core, EF Core and corresponding Extensions packages. Check Aspire SDK, hosting and client integrations together against the selected SDK. Independently versioned components need compatible releases. Avoid floating pins. Explain each additional dependency change with a restore, compile or runtime constraint.

Keep Aspire in ExampleApp. ServiceDefaults must retain service discovery, HTTP resilience, telemetry and health checks. A minimal NEvo consumer must remain able to omit messaging, authorization and persistence.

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
2. Run `dotnet restore`, `dotnet build` and `dotnet test` at the root. Record suite names and passed, failed and skipped counts. Reconcile discovery against the nine solution test projects at baseline, including EF Core and messaging persistence. Investigate missing suites or new skips. Separately run restore and build against the exact out-of-solution path in the overview.
3. With the documented container runtime and local HTTPS prerequisites, run `dotnet run --project examples/ExampleApp/NEvo.ExampleApp.Orchestration/NEvo.ExampleApp.Orchestration.AppHost`. Capture dashboard or log evidence for sql, each database and each hosted API. Confirm successful database access and service readiness using health checks where mapped or equivalent successful requests. Check for migration, discovery and connection errors. A running host alone is insufficient. Documents.Api only needs to build.
4. Check setup, CI and consumer guidance against the verified commands. State the minimum target, SDK policy, Aspire prerequisites, launch path and any required consumer changes. Review [Research](research.md) against the final dependency graph and report optional candidates separately.
