# .NET 10 stack migration evidence

## Release selection

Selected on 2026-12-20 using the official .NET 10 release index and NuGet stable release and dependency metadata.

| Pin | Before | After | Selection |
| --- | --- | --- | --- |
| .NET SDK | 10.0.201 | 10.0.405 | December 8 SDK. Retains latestPatch roll-forward. |
| Runtime-coupled Extensions, ASP.NET Core, EF Core runtime, design, providers and tools | 9.0.0 | 10.0.16 | December 8 platform servicing release. |
| Microsoft.Extensions.Http.Resilience | 8.5.0 | 10.11.1 | Latest stable on the independently versioned .NET 10 Extensions line. |
| Microsoft.Extensions.ServiceDiscovery | 8.0.1 | 10.11.1 | Latest stable on the same line. |
| Aspire.AppHost.Sdk, Aspire.Hosting.AppHost, Aspire.Hosting.SqlServer, Aspire.Microsoft.EntityFrameworkCore.SqlServer | 9.0.0 | 17.0.2 | December 16 stable release with .NET 10 hosting and SQL integration assets. |
| OpenTelemetry.Extensions.Hosting | 1.9.0 | 1.18.0 | Minimum required by the .NET 10 assets of Aspire's EF Core SQL Server integration. |
| Swashbuckle.AspNetCore.Swagger, SwaggerGen and SwaggerUI | 6.6.2 | 10.3.1 | Compatible Swashbuckle line for Microsoft.OpenApi 2.x. ASP.NET Core OpenAPI 10.0.16 requires Microsoft.OpenApi from 2.13.0 up to 3.0.0 exclusive. Swashbuckle 11.0.1 requires 3.11.0. |
| System.Linq.Async | 6.0.1 | Framework | The project build reported CS0121 for the sequential event strategy's ToListAsync. Removing the overlapping package let the existing call bind to the framework method with the same cancellation token. |

Sources

- [.NET 10 release index](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json)
- [Aspire AppHost SDK](https://www.nuget.org/packages/Aspire.AppHost.Sdk/17.0.2), [hosting](https://www.nuget.org/packages/Aspire.Hosting.AppHost/17.0.2) and [EF Core SQL Server integration](https://www.nuget.org/packages/Aspire.Microsoft.EntityFrameworkCore.SqlServer/17.0.2)
- [HTTP resilience](https://www.nuget.org/packages/Microsoft.Extensions.Http.Resilience/10.11.1) and [service discovery](https://www.nuget.org/packages/Microsoft.Extensions.ServiceDiscovery/10.11.1)
- [ASP.NET Core OpenAPI](https://www.nuget.org/packages/Microsoft.AspNetCore.OpenApi/10.0.16), [Swashbuckle Swagger 10.3.1](https://www.nuget.org/packages/Swashbuckle.AspNetCore.Swagger/10.3.1) and [Swashbuckle Swagger 11.0.1](https://www.nuget.org/packages/Swashbuckle.AspNetCore.Swagger/11.0.1)

## Baseline and dependency comparison

Windows x64 selected SDK 10.0.201 for the baseline. Root restore produced assets for all 28 solution projects. The separate event-sourcing project's restore failed with NU1008 for the six inline package versions. The nine solution suites discovered and passed 523 tests on .NET 9. Compared project references and per-project resolved package identities and versions against that baseline. All 70 authored project edges, solution membership and the tests parent import were preserved.

- ServiceA and ServiceB resolve Microsoft.OpenApi 2.13.0, up from 1.6.17. Identity resolves 2.7.5 through Swagger, up from 1.6.14. ServiceA's Swagger OAuth configuration now uses the document-bound security scheme reference and retains its scheme ID, scope and token URL.
- Identity compiles with OpenIddict 5.6.0 and EF Core/ASP.NET Core Identity 10.0.16. IdentityModel resolves to 8.16.0 and restore reports no downgrade. Live database and identity behavior belong to the ExampleApp verification.
- Aspire's SQL integration resolves SqlClient 7.1.1, up from 5.2.2, and OpenTelemetry 1.18.0 transitively. ServiceDefaults retains its discovery, resilience, telemetry and health registrations.
- The AppHost keeps one explicit, centrally pinned hosting reference. The SDK's implicit hosting reference is conditional on the explicit reference being absent. AppHost resource wiring is preserved.
- The EF Core and messaging relational suites continue using SQLite. The standalone project retains its six package references and asset filters. No new explicit package IDs were introduced.

## Verification

Installed the Microsoft Windows x64 SDK ZIP locally and verified its SHA-512 hash against release metadata. In a clean copy of the tracked tree with the migration applied, `dotnet --version` reported 10.0.405. Ran root `dotnet restore`, `dotnet build` and `dotnet test` in order, waiting for each to succeed. Separate `dotnet restore` and `dotnet build` succeeded for `tests/NEvo.Ddd.EventSourcing/NEvo.Ddd.EventSourcing.Tests.csproj`. Its build reported zero warnings and errors.

Audited tracked project and import XML, including attribute and child-element pins. Across all 29 tracked projects, MSBuild evaluation showed TargetFramework net10.0, empty TargetFrameworks, LangVersion 14.0, central management enabled and version overrides disabled. Each explicit reference had one central entry and matched its restored version. The evaluated graph covered 45 distinct explicit package IDs.

| Solution suite | Baseline passed | Migration passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| NEvo.Core.Tests | 21 | 21 | 0 | 0 |
| NEvo.Ddd.EventSourcing.Tests | 73 | 73 | 0 | 0 |
| NEvo.EntityFramework.Tests | 24 | 24 | 0 | 0 |
| NEvo.Messaging.Authorization.Tests | 17 | 17 | 0 | 0 |
| NEvo.Messaging.Cqrs.Tests | 106 | 106 | 0 | 0 |
| NEvo.Messaging.EntityFramework.Tests | 93 | 93 | 0 | 0 |
| NEvo.Messaging.Tests | 175 | 175 | 0 | 0 |
| NEvo.Orchestrating.Tests | 5 | 5 | 0 | 0 |
| NEvo.Web.Authorization.Tests | 13 | 13 | 0 | 0 |
| Total | 523 | 523 | 0 | 0 |

TRX test identities matched across the baseline and migration. Root build reported zero errors and 56 warnings, including repeated diagnostics. Aspire 17 emits ASPIRE012 and CS0618 for the staged AppHost SDK and generic project-resource API. Adopting its replacement requires a new explicit dependency and resource declaration changes. .NET 10 also emits NU1510 for existing framework-provided references. Optional cleanup remains for owner review.

NuGet still reports the baseline OpenTelemetry exporter advisory. The new Aspire SQL integration graph also resolves Microsoft.Bcl.Cryptography 10.0.15 and emits NU1903. These warnings remain visible. [Exporter advisory](https://github.com/advisories/GHSA-4625-4j76-fww9) and [Microsoft.Bcl.Cryptography advisory](https://github.com/advisories/GHSA-jhxf-6qff-p2jg).
