# ExampleApp Aspire startup verification

AC3 passed on Windows x64 with .NET SDK 10.0.405, Aspire 17.0.2 and Docker Desktop's Linux/amd64 engine (28.3.0). `docker info` confirmed the Linux engine and `dotnet dev-certs https --check --trust` confirmed a trusted localhost development certificate.

## Reproduce from the repository root

1. Select the SDK pinned by `global.json` and confirm it with `dotnet --version`.
2. Start the Docker Linux container engine and confirm access with `docker info`. Trust the local HTTPS development certificate with `dotnet dev-certs https --trust` if needed.
3. Run `dotnet run --project examples/ExampleApp/NEvo.ExampleApp.Orchestration/NEvo.ExampleApp.Orchestration.AppHost`. The AppHost SDK supplies the Aspire CLI used by this launch. The verification used NuGet restore and did not install the legacy Aspire workload. Open the dashboard URL printed by the launch and wait for the resources to become healthy.

## Live resource evidence

The Aspire resource table reported the following after startup. API endpoint URLs are from this run.

| Resource | State | Health | Additional evidence |
| --- | --- | --- | --- |
| sql | Running | Healthy | SQL Server 2022 container with the AppHost-managed persistent data volume |
| IdentitySql | Running | Healthy | ONLINE, 2 rows in EF migration history |
| ServiceBSql | Running | Healthy | ONLINE, 2 rows in EF migration history |
| ServiceASql | Running | Healthy | ONLINE, 2 rows in EF migration history |
| Identity | Running | Healthy | `https://localhost:7204/health` returned HTTP 200 |
| ServiceB | Running | Healthy | `http://localhost:7206/health` returned HTTP 200 |
| ServiceA | Running | Healthy | `http://localhost:7205/health` returned HTTP 200 |

Read-only `sqlcmd` queries in the SQL container verified ONLINE in `sys.databases` and read each database's `dbo.__EFMigrationsHistory`. Each API logged two EF migrations being applied. Review of the API resource logs found no migration, SQL connection or discovery failures. Initial requests during startup timed out before the APIs were ready and succeeded once resources were healthy. SQL Server logged one transient 18456 state 38 per database when Aspire probed before initial database creation. Aspire then created all three databases and all four SQL resources converged to Healthy without intervention.

Identity's `/.well-known/openid-configuration` returned HTTP 200 over trusted HTTPS. The running ServiceA and ServiceB resources both resolved `IdentityUrl` to `https://localhost:7204`. ServiceA received `services__ServiceB__http__0=http://localhost:7206`. Sending `POST /api/world_noAuth` to ServiceA with the JSON body `{"foo":"aspire-startup-smoke"}` returned HTTP 200, and ServiceB logged the marker, confirming cross-service dispatch through discovery.

## Build and test

Ran root `dotnet build` and then `dotnet test` synchronously using SDK 10.0.405. The solution, including Documents.Api, built with 0 errors and 56 previously observed warnings. All nine suites passed with 523 passes, zero failures and zero skips. The live checks required no code changes or data reset.
