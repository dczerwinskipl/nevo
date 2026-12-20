---
id: spec.update-to-dotnet-10
type: change
title: "Update to dotnet 10"
status: draft
change: update-to-dotnet-10
---

# Update to dotnet 10

## Context

The SDK pin in global.json is already 10.0.201. Directory.Build.props still targets net9.0, CI requests SDK 9.0.x and installs the Aspire workload, and central platform packages and the separate Aspire AppHost SDK still reference 9.0.0.

## Goal

Move the unpublished NEvo stack to .NET 10 only. The owner accepts breaking compatibility with earlier versions. Select the latest stable .NET 10 SDK and platform packages and the latest stable Aspire compatible with that stack. Record selected versions and explain any compatibility constraints.

## Non-goals

No multi-targeting, legacy compatibility shims, unrelated dependency refresh, feature redesign or package publication. Optional simplifications require separate owner approval.

## Constraints

Keep capabilities opt-in and preserve package boundaries, messaging behavior and transaction semantics. Document breaking changes. Limit other dependency updates to those needed for compatibility.

## Affected Areas

- Shared build configuration, SDK pin, libraries, tests and examples.
- Directory.Packages.props, Microsoft.Extensions, ASP.NET Core, EF Core and providers, Aspire AppHost SDK, hosting integrations and ServiceDefaults.
- GitHub Actions, setup and launch instructions, current framework and consumer documentation.

## Acceptance Criteria & Verification

1. Verify every tracked .NET project targets only net10.0. Local setup and CI use the selected SDK and supported Aspire prerequisites without relying on .NET 9.
2. On a clean checkout with documented prerequisites, `dotnet restore`, `dotnet build` and `dotnet test` succeed for NEvo.sln. Confirm all existing suites run, including relational persistence tests. Separately verify restore and build of `tests/NEvo.Ddd.EventSourcing/NEvo.Ddd.EventSourcing.Tests.csproj`. This tracked project explicitly targets net9.0 and uses local package versions despite central management. The solution uses a different project in `tests/NEvo.Ddd.EventSourcing.Tests/`.
3. Launch ExampleApp through AppHost with documented container prerequisites. Verify SQL Server and the three referenced databases become available and Identity, ServiceB and ServiceA start without dependency or connection errors. Record resource states. Documents.Api is covered by the build and is outside this startup check.
4. Review existing code for C# 14 and .NET 10 features that reduce complexity. For each proposal, identify the code location, current pattern, replacement, benefit, risks and verification. If none qualify, document reviewed areas and reasons. Leave optional changes for separate approval.
5. Verify centralized configuration across every tracked project, including projects outside the solution. All inherit net10.0 from the root `Directory.Build.props` and use central package management from `Directory.Packages.props`. No project declares a local target, package version, version override or SDK version. SDK pins come from `global.json`. Check declarations as well as evaluated values so matching local duplicates also fail verification.
