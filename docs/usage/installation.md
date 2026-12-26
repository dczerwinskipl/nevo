---
id: guides.installation
type: product
title: Installation
status: current
summary: >
  How to reference NEvo packages in a new project today, and the open question around
  NuGet publishing this guide does not paper over.
read_when:
  - installing NEvo packages and registering core services in DI
---

# Installation

This guide is for **consumers** — adding NEvo to a new project of your own. If you're
setting up this repository itself to build, test, or contribute to NEvo, see
`docs/development/local-setup.md` instead; that page covers prerequisites, build/test
commands, and running the example applications, which this guide does not repeat.

## Prerequisites

NEvo targets only `net10.0`. Consumers need **.NET 10 or later**. Retarget earlier
applications and every library that references NEvo, update the deployment runtime,
and align any direct ASP.NET Core, EF Core and database provider references with
.NET 10. See [Local setup](../development/local-setup.md#prerequisites) for SDK selection.

When migrating existing code, check these two dependency changes.

- NEvo.Core no longer brings in `System.Linq.Async` 6.0.1. Use .NET 10's built-in
  async LINQ for overlapping operators such as `ToListAsync`. Check for package-only
  operators before removing a direct reference. Keeping both implementations can
  cause ambiguous calls (CS0121).
- If your application has its own Swagger OAuth setup, note that the Swashbuckle 10 and
  Microsoft.OpenApi 2.x combination uses `Microsoft.OpenApi` in place of
  `Microsoft.OpenApi.Models`. Pass a document callback to `AddSecurityRequirement`
  and use `new OpenApiSecuritySchemeReference("oauth", document)` for the existing
  scheme. Preserve the `api` scope and token URL.

## Constraints and failure modes

**No NuGet feed exists yet.** This repository has no NuGet publishing configured:

- No `.nuspec` file and no `NuGet.config` anywhere in the repository.
- `Directory.Build.props` sets no packaging properties (`IsPackable`, `PackageId`,
  `Version`, etc.) for any project.
- `.github/workflows/dotnet.yml` — the only CI workflow — restores, builds, and tests;
  it has no `dotnet pack` or publish step.

There is currently no `dotnet add package NEvo.Core` (or similar) that pulls from a
real, published feed. Do not treat any such command as available until this is
resolved.

## Steps

The only path this repository's own build supports today: clone the repository and
reference the specific package project(s) you need directly.

```bash
git clone <this-repository-url>
```

```xml
<ItemGroup>
  <ProjectReference Include="..\nevo\src\NEvo.Core\NEvo.Core.csproj" />
  <ProjectReference Include="..\nevo\src\NEvo.Messaging\NEvo.Messaging.csproj" />
</ItemGroup>
```

Adjust the relative path to wherever you cloned the repository. See
[Choosing packages](choosing-packages.md) for which package provides what, and each
package's own doc for its exact dependencies — reference only what you need; e.g. a
minimal service needs just `NEvo.Core`, add `NEvo.Messaging` when you need message
dispatch.

## Verification

```bash
dotnet build
```

A successful build confirms the reference resolves and the referenced package's public
API is available to your project.

## Next steps

Continue to the [Quick start](quick-start.md) guide for a minimal working setup using
`NEvo.Core` and `NEvo.Messaging`.
