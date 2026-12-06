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

- .NET SDK 10.0.201 (pinned in `global.json`)
- SQL Server or SQL Server LocalDB (for example applications with persistence)
- .NET Aspire workload (for `examples/ExampleApp/Orchestration/`)

Install Aspire workload:
```bash
dotnet workload install aspire
```

## Build

```bash
dotnet build
```

## Test

```bash
dotnet test
```

## Nevo SpecFlow (optional AI workflow)

Specification management, documentation discovery, and AI sessions are provided externally
by the `nevo-specflow` CLI (`@nevo/specflow`).

```bash
nevo-specflow project bootstrap   # once per fresh clone
nevo-specflow docs check          # validate docs and indexes
nevo-specflow start               # start local SpecFlow UI and Runtime API (port 4319)
```

## Example applications

The example applications require SQL Server and a running Identity service. See
`examples/ExampleApp/` for service-specific setup. The Aspire host
(`NEvo.ExampleApp.Orchestration.AppHost`) can orchestrate all services together.

The examples are the primary way to verify end-to-end behavior until integration tests
are added.
