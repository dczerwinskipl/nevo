---
id: development.local-setup
type: engineering
title: Local setup
status: current
read_when:
  - setting up the development environment
  - running the example applications
  - starting Nevo SpecFlow locally
summary: >
  Prerequisites, .NET build and test commands, running the example applications, and
  optional Nevo SpecFlow local runtime setup.
related:
  - development.testing
---

# Local setup

## Prerequisites

Install the .NET 10 SDK and run `dotnet --version` from the repository root.
CI reads [global.json](../../global.json). Its `latestPatch` policy selects the
highest installed 10.0.4xx patch at or above 10.0.405. Building the Aspire AppHost
fetches the Aspire CLI bundle, which has the dashboard and the orchestrator, through
`dnx`, so the first build needs a network connection. No installed Aspire CLI,
container engine or SQL Server is needed to build or test.
Without a SQL Server, the `Category=SqlServer` tests are skipped (see "Test").

All projects inherit `net10.0` from [Directory.Build.props](../../Directory.Build.props).
Keep package versions in [Directory.Packages.props](../../Directory.Packages.props)
and the SDK version in `global.json`. Omit local targets, versions and version overrides
even for projects outside the solution.

## Build

Run the CI sequence from the repository root for `NEvo.sln`.

```bash
dotnet restore
dotnet build --no-restore
```

## Test

```bash
dotnet test --no-build --verbosity normal
```

The `Category=SqlServer` tests of `NEvo.Iam.Tests`, `NEvo.Iam.Identity.Tests` and `NEvo.ExampleApp.Tests` use the server named by
`NEVO_TEST_SQLSERVER`, or SQL Server LocalDB when it is installed, and are reported as skipped when there is neither. CI provides a SQL Server
service container. To run only the sign-in test of the example identity host:

```bash
dotnet test tests/NEvo.ExampleApp.Tests --filter FullyQualifiedName~ExampleHostTests
```

See [Testing strategy](testing-strategy.md#sql-server-tests).

This runs every test project of the solution, including the SQLite relational suites
(see [test projects](testing-strategy.md#test-projects)). The solution uses
the event-sourcing project in `tests/NEvo.Ddd.EventSourcing.Tests/`. CI also
restores and builds a separate project with the same filename outside the solution.

```bash
dotnet restore tests/NEvo.Ddd.EventSourcing/NEvo.Ddd.EventSourcing.Tests.csproj
dotnet build tests/NEvo.Ddd.EventSourcing/NEvo.Ddd.EventSourcing.Tests.csproj --no-restore
```

## Front end

The IAM login pages and admin console are in `web/iam` and need Node 24. `NEvo.sln` builds without it: the compiled login pages are
in the repository, and no project of the solution needs the console to build. AppHost builds it in a container when it starts. See [IAM front end](iam-frontend.md#commands).

## Nevo SpecFlow (optional AI workflow)

Specification management, documentation discovery, and AI sessions are provided externally
by the `nevo-specflow` CLI (`@nevo/specflow`).

```bash
nevo-specflow project bootstrap   # once per fresh clone
nevo-specflow docs check          # validate docs and indexes
nevo-specflow start               # start local SpecFlow UI and Runtime API (port 4319)
```

## Example applications

For live startup, start Docker with Linux containers (verified on Linux/amd64).
Check engine access and the localhost HTTPS certificate from the repository root.

```bash
docker info
dotnet dev-certs https --check --trust
```

If needed, run `dotnet dev-certs https --trust` and accept the trust prompt.
Then launch ExampleApp through Aspire.

```bash
dotnet run --project examples/ExampleApp/NEvo.ExampleApp.Orchestration/NEvo.ExampleApp.Orchestration.AppHost
```

Open the dashboard URL printed by AppHost. Wait for all nine resources to show
**Running** and **Healthy**. AppHost builds the admin console from `web/iam` as a
container, which makes the first start slower. It starts SQL Server 2022 (`sql`) with
a persistent volume and creates `IdentitySql`, `ServiceBSql` and `ServiceASql`.
Initial probes can fail while the databases are being created. Use the dashboard
endpoints to check that `/health` returns HTTP 200 on Identity, ServiceB and ServiceA
and that Identity serves `/.well-known/openid-configuration` over HTTPS. The solution
builds Documents.Api, but AppHost does not launch it.
