# ExampleApp cryptography advisory verification

## Resolution

Verified on 2026-12-21 with .NET SDK 10.0.405 and Aspire 17.0.2. The baseline fresh transitive audit reported NU1903 for Microsoft.Bcl.Cryptography 10.0.15 in all six ExampleApp projects. The advisory lists 10.0.0 through 10.0.15 as affected and 10.0.16 as the first patched .NET 10 release. [Advisory](https://github.com/advisories/GHSA-jhxf-6qff-p2jg) · [Patched package](https://www.nuget.org/packages/Microsoft.Bcl.Cryptography/10.0.16)

The baseline `dotnet nuget why NEvo.sln Microsoft.Bcl.Cryptography` showed these paths.

- AppHost reached the package through Aspire.Hosting.SqlServer 17.0.2, directly and through Microsoft.Data.SqlClient 7.1.1. AspNetCore.HealthChecks.SqlServer 9.0.0 also led to SqlClient.
- ServiceDefaults reached it through Aspire.Microsoft.EntityFrameworkCore.SqlServer 17.0.2, directly and through SqlClient, including via the EF Core SQL Server provider. Documents, Identity, ServiceA and ServiceB inherited the ServiceDefaults path.
- Identity also reached it through its explicit EF Core SQL Server 10.0.16 reference and SqlClient. ServiceA also reached it through JwtBearer 10.0.16 and IdentityModel 8.19.2, and through its reference to ServiceB. SqlClient also led through IdentityModel in ServiceA.

Both SQL integrations were already on their latest stable version and their net10.0 groups still declared Microsoft.Bcl.Cryptography 10.0.15. Owner decision `76884b84-270f-8f92-826b-920d18742576` authorized one central 10.0.16 pin in `Directory.Packages.props` and versionless references in the two projects that own the SQL integrations. AppHost resolves the patched version through its own reference. The ServiceDefaults reference supplies the patched version to the four APIs. [Hosting metadata](https://api.nuget.org/v3-flatcontainer/aspire.hosting.sqlserver/17.0.2/aspire.hosting.sqlserver.nuspec) · [Client metadata](https://api.nuget.org/v3-flatcontainer/aspire.microsoft.entityframeworkcore.sqlserver/17.0.2/aspire.microsoft.entityframeworkcore.sqlserver.nuspec)

## Restore, build and test

- `dotnet restore NEvo.sln --force --no-http-cache -p:NuGetAudit=true -p:NuGetAuditMode=all` succeeded. The restore emitted neither the target NU1903 nor an audit data retrieval warning. The separate baseline OpenTelemetry.Exporter.OpenTelemetryProtocol 1.8.1 NU1902 still appeared. [OpenTelemetry advisory](https://github.com/advisories/GHSA-4625-4j76-fww9)
- Compared restored target library identities before and after across all 29 tracked projects. The only changes were six substitutions of Microsoft.Bcl.Cryptography 10.0.15 with 10.0.16, one each in AppHost, ServiceDefaults, Documents.Api, Identity.Api, ServiceA.Api and ServiceB.Api. Assets confirmed central package management in all six. The repository diff adds one central version and two references. Central overrides remain disabled, and the project references, SDK and AppHost topology are unchanged.
- Root `dotnet build` succeeded with 44 warnings and zero errors, including Documents.Api. The subsequent root `dotnet test` recorded 523 passes, zero failures and zero skips. Suite counts were Core 21, Orchestrating 5, Messaging 175, Messaging.Cqrs 106, Web.Authorization 13, Messaging.Authorization 17, Ddd.EventSourcing 73, EntityFramework 24 and Messaging.EntityFramework 93.
- Separately restored and built `tests/NEvo.Ddd.EventSourcing/NEvo.Ddd.EventSourcing.Tests.csproj`.

## Live AppHost

Docker Desktop was running Linux/amd64 containers and the localhost HTTPS development certificate was trusted. Launched the verified build with `dotnet run --no-build --project examples/ExampleApp/NEvo.ExampleApp.Orchestration/NEvo.ExampleApp.Orchestration.AppHost`.

| Resource | Aspire status | Additional check |
| --- | --- | --- |
| sql | Running, Healthy | SQL Server 2022 accepted a read-only query on the existing persistent volume |
| IdentitySql | Running, Healthy | ONLINE, 2 rows in EF migration history |
| ServiceASql | Running, Healthy | ONLINE, 2 rows in EF migration history |
| ServiceBSql | Running, Healthy | ONLINE, 2 rows in EF migration history |
| Identity | Running, Healthy | HTTPS port 7204 returned HTTP 200 on `/health` and `/.well-known/openid-configuration` |
| ServiceA | Running, Healthy | HTTP port 7205 returned HTTP 200 on `/health` and `POST /api/world_noAuth` |
| ServiceB | Running, Healthy | HTTP port 7206 returned HTTP 200 on `/health` and logged the dispatch marker from ServiceA |

The Aspire resource list came from `aspire describe`. Read-only `sqlcmd` queries verified database status and migration counts. The first SQL probe had a command-line quoting error and succeeded after passing the SQL on standard input. The API resource logs showed no migration, SQL connection or discovery errors. Stopped the verification AppHost and preserved the SQL volume.
