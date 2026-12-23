---
id: guides.example-app-walkthrough
type: product
title: ExampleApp walkthrough
status: current
summary: >
  End-to-end guide to examples/ExampleApp's 5 projects: the Invoice reference module with
  its two authorization modes, the Document event-sourcing flow (and why it doesn't
  actually persist anything by default), and cross-service dispatch.
read_when:
  - running or exploring the NEvo ExampleApp end-to-end scenarios
---

# ExampleApp walkthrough

`examples/ExampleApp` is the primary way to see NEvo's pieces working together — it is
also, in places, unfinished or misleading if taken at face value. This guide states
what's actually there, cites the file for every claim, and calls out where behavior
doesn't match what you'd reasonably expect.

## Goal

Run the `examples/ExampleApp` projects and exercise: the Invoice reference module under
both authorization modes, the event-sourcing "decidable" flow, and cross-service message
dispatch.

## Prerequisites

Follow [Local setup](../development/local-setup.md#example-applications) to start
Docker with Linux containers and trust the local HTTPS certificate. AppHost supplies
SQL Server in a container. If you run the APIs independently, provide your own SQL
Server connection strings and configure the service endpoints.

## The 5 projects

| Project | Role |
|---|---|
| `NEvo.ExampleApp.Identity.Api` | OAuth2 token server on [`NEvo.Iam.Identity`](../reference/packages/NEvo.Iam.Identity.md): protocol endpoints and keys; no login pages and no registered clients yet |
| `NEvo.ExampleApp.ServiceA.Api` | Main demo service: the Invoice reference module (scoped permissions, two authorization modes), cross-service dispatch |
| `NEvo.ExampleApp.ServiceB.Api` | Receives dispatched commands from ServiceA |
| `NEvo.ExampleApp.Orchestration.AppHost` | .NET Aspire host — runs all of the above together, plus a shared SQL Server container |
| `NEvo.ExampleApp.Orchestration.ServiceDefaults` | Shared OpenTelemetry/health-check/service-discovery wiring, referenced by the 3 API projects |

**Naming note:** "Orchestration" here is .NET Aspire's service-topology orchestration
(running multiple services together for local dev) — unrelated to
`docs/reference/packages/NEvo.Orchestrating.md`'s saga orchestration. Neither
`NEvo.Orchestrating` nor `NEvo.Orchestrating.EntityFramework` is used anywhere in
`examples/ExampleApp`.

## Running the full set

`NEvo.ExampleApp.Orchestration.AppHost/Program.cs` defines the topology: a SQL Server
container (`.WithDataVolume()`, persistent lifetime) with 3 databases
(`IdentitySql`, `ServiceASql`, `ServiceBSql`), the `Identity` project, `ServiceB`
(waits for `Identity`), and `ServiceA` (waits for `ServiceB`). `ServiceA` no longer
depends on the Identity service: it validates JWT bearer tokens itself and gets
`Authorization__Mode` (`local-roles`) from the AppHost.

```bash
dotnet run --project examples/ExampleApp/NEvo.ExampleApp.Orchestration/NEvo.ExampleApp.Orchestration.AppHost
```

The exact Aspire dashboard URL/port, and whether any additional local configuration
(connection strings, certificates) is needed beyond what Aspire provisions
automatically, depends on your local Aspire/Docker setup — watch the console output
when running the command above; Aspire prints the dashboard URL there.

The SQL Server admin password is hardcoded in `Program.cs`
(`ParameterResource("sqlServerPassword", ...)`) — fine for local dev, not something to
carry into any other environment.

## Scenario 1: get a token

`ServiceA.Api` validates JWT bearer tokens itself. In Development the issuer is the
host's own `dotnet user-jwts` signing key (from user secrets); tokens carry `sub` and
plain `role` claims, with no JSON scopes. Outside Development the host must configure an
external trusted issuer (`Authentication:Schemes:Bearer:Authority` and `ValidAudiences`)
and refuses to start with a development signing key. `Identity.Api` is not used yet: it has
no login pages or registered clients, and the examples are not wired to it.

```bash
cd examples/ExampleApp/NEvo.ExampleApp.ServiceA.Api
dotnet user-jwts create --name anna              # --name sets `sub`; do not use --claim sub=... (it adds a second sub and the token is rejected)
```

The full commands for both modes are in
`examples/ExampleApp/NEvo.ExampleApp.ServiceA.Api/WALKTHROUGH.md`.

## Scenario 2: the Invoice reference module

`ServiceA.Api` implements the level 1–2 reference scenario: an accountant who may read
invoices of companies A and B, create and update in A, approve in B (up to an approval
limit) and delete nothing. The handlers use only the common path
(`authorizer.For<P>().Query(...)`, `EnsureAsync`, `RequireSome`) and are identical under
the two compositions, selected by one key, `Authorization:Mode` (one launch profile each):

| Mode | Where the access comes from |
|---|---|
| `claims-roles` | `LocalRoles.AssignFromScopedClaim("role")`: each `role` claim value carries one role and that role's scope |
| `local-roles` | `LocalRoles` assignments of the token's `sub`, read from `Authorization:LocalRoles`; role claims are ignored |

Reading an invoice that is absent or not visible gives the same `404`; a missing grant
gives `403`; no or an invalid token gives `401`. The scenario is covered end to end,
through real JWT validation in both modes, by `tests/NEvo.ExampleApp.Tests`.

### Local persistence in ServiceA and ServiceB

Each API registers its own `ExampleDbContext` with Aspire SQL Server and calls
`AddMigrationWorker<ExampleDbContext>()`. After the messaging registrations,
both configure the same local transaction and stores.

```csharp
builder.Services.AddTransactionalMessaging();
builder.Services.AddEntityFrameworkMessageTransactions<ExampleDbContext>();
builder.Services.AddInbox(o => o.EnableHandlerLevel = true);
builder.Services.AddEntityFrameworkInbox<ExampleDbContext>();
builder.Services.AddEntityFrameworkOutbox<ExampleDbContext>();
```

The APIs enable handler records and register outbox storage. They omit `AddOutbox()`.
Their contexts call `ApplySqlServerClustering` after both base configurations.
See the [migration guide](inbox-outbox.md) for the corresponding indexes.
The HTTP dispatch in scenario 4 crosses the local transaction boundary.

## Scenario 3: the Document event-sourcing flow

The Document event-sourcing example no longer lives in `ServiceA.Api` — it moved to its
own standalone project, `examples/ExampleApp/NEvo.ExampleApp.Documents.Api`, with its
own domain namespace (no longer imported from
`NEvo.Ddd.EventSourcing.Tests.Mocks`), its own `[RequirePermission<ApproveDocuments>]`
check on approval, and its own reload-after-write query. `ServiceA.Api` maps no Document routes
at all today.

Run it directly — no other example project or Identity.Api needs to be running:

```bash
dotnet run --project examples/ExampleApp/NEvo.ExampleApp.Documents.Api
```

Then follow its own `WALKTHROUGH.md`
(`examples/ExampleApp/NEvo.ExampleApp.Documents.Api/WALKTHROUGH.md`) for the full
create → query → change → approve (401/403/success) → query-again flow, or
[Event Sourcing](event-sourcing.md) § "Example: the Documents service" for a summary
tied to the rest of that guide.

## Scenario 4: cross-service dispatch

`ServiceA.Api` registers `AddRestMessageDispatcher` targeting `ServiceB`'s
`/api/messages/` for `ServiceBCommand` (`Program.cs`). `POST /api/world` on `ServiceA` (requires a
valid token) dispatches a `ServiceBCommand`, which — because it's
configured as an externally-routed type — goes out over REST to `ServiceB`'s
`POST /api/messages/dispatch` endpoint instead of being handled locally.
`ServiceBCommandHandler` on the receiving side just writes `message.Foo` to the
console.

```bash
curl -X POST http://localhost:7205/api/world \
  -H "Authorization: Bearer <token>" \
  -H "Content-Type: application/json" \
  -d '{"foo":"hello from A"}'
```

Watch `ServiceB`'s console output for the printed value, not `ServiceA`'s — that's how
you confirm the dispatch actually crossed the service boundary. Note also that
`ServiceB`'s `/api/messages/dispatch` endpoint (the receiving side) has no
`.RequireAuthorization()` call — unlike `ServiceA`'s equivalent — so this internal
dispatch path is unauthenticated in this example (see
`docs/project/known-issues.md` § "Example app: ServiceB's internal dispatch endpoint
is unauthenticated").

## Troubleshooting

- **Startup fails with "'Authorization:Mode' must be ...":** start a launch profile
  (`claims-roles` or `local-roles`) or set `Authorization__Mode`.
- **`401` on every call:** the token was not signed by the host's `user-jwts` key — create
  it from the ServiceA project folder (see its `WALKTHROUGH.md`).
- **`403` on every call in `claims-roles`:** the `role` claim must carry the scope, for
  example `accountant;company=<id>` — a bare role has no scope and grants nothing.
- **Looking for the Document event-sourcing flow:** it's a separate, standalone
  project now, not part of this walkthrough's 5-project topology — see Scenario 3.
- **SQL Server connection details, whether Identity needs additional seed data beyond
  self-registration, and exact Aspire dashboard access:** depend on your local
  Aspire/Docker environment, not something this guide can state generically — see
  "Running the full set" above.

## Next steps

- `docs/reference/packages/classification.md` — the packages this example combines.
- `docs/reference/packages/NEvo.Messaging.Authorization.md`,
  `docs/reference/packages/NEvo.Ddd.EventSourcing.md` — the two packages with the most
  notable gaps surfaced in this walkthrough.
