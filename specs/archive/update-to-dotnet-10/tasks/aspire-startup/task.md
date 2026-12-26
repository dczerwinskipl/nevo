# Verify SQL Server and the three hosted APIs under Aspire

## Deliverable

Cover AC3. Exercise the migrated ExampleApp with a container runtime and trusted development HTTPS. Own necessary startup compatibility fixes in ExampleApp AppHost, ServiceDefaults and hosted API startup. Follow the selected SDK prerequisites over stale workload guidance. Preserve resource names, SQL volume, discovery, telemetry, resilience, health checks and existing readiness order. Never reset data or change schema ownership.

## Proof

Run dotnet build and dotnet test synchronously. Run dotnet run --project examples/ExampleApp/NEvo.ExampleApp.Orchestration/NEvo.ExampleApp.Orchestration.AppHost. Record prerequisites, sanitized resource states for sql, IdentitySql, ServiceBSql and ServiceASql, and evidence of successful database access. Verify Identity, ServiceB and ServiceA via mapped health endpoints or successful requests. Check Identity HTTPS references, ServiceA discovery of ServiceB and logs for migration or connection errors. Documents.Api requires build coverage only.

Correct and rerun failed checks after fixes. Report missing infrastructure separately from regressions. Host startup alone or unavailable containers leave AC3 incomplete. Hand verified launch steps and evidence to documentation.
