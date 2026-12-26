---
id: packages.nevo-iam-web
type: reference
title: NEvo.Iam.Web
status: draft
dependencies:
  - NEvo.Iam
  - NEvo.Messaging.Web
  - NEvo.Web.Authorization
summary: >
  HTTP management API of NEvo.Iam: MapNevoIam maps minimal-API endpoints over the IAM commands and queries,
  dispatched through NEvo messaging, with authentication required on every endpoint.
read_when:
  - hosting the IAM management API (MapNevoIam)
  - calling an IAM management endpoint, or diagnosing its 401, 403, 409 or 500 response
---

# NEvo.Iam.Web

## Purpose

`NEvo.Iam.Web` exposes the management commands and queries of [`NEvo.Iam`](NEvo.Iam.md) over HTTP. It holds no
authorization or business logic: each endpoint builds a message and dispatches it through NEvo messaging.

## Hosting

```csharp
services.AddMessages();
services.AddCommands();
services.AddQueries();
services.AddEvents();
services.AddTransactionalMessaging();
services.AddEntityFrameworkMessageTransactions();

services.AddNevoAuthorization(a => a.UseNevoIam().AddMessageAuthorization().AddHttpIdentity());
services.AddNevoIam(configuration, iam => iam.UseDbContext(o => o.UseSqlServer(connectionString)));

// The host chooses its authentication scheme.
app.UseAuthentication();
app.UseAuthorization();
app.MapNevoIam();                 // or app.MapNevoIam("/admin/iam")
```

`MapNevoIam` returns the `RouteGroupBuilder`, so the host can add conventions (rate limiting, CORS, OpenAPI
metadata) to every endpoint. It throws `InvalidOperationException` when `AddNevoIam`, `AddCommands` or
`AddQueries` was not called. `AddNevoIam` is what brings the security audit and the anti-escalation checks.

`AddHttpIdentity` turns the authenticated user into the execution identity and serves the permission policies.
Without it no request is allowed.

## Endpoints

Paths are relative to the prefix (`/iam` by default). A command is a `POST` whose JSON body is the command record.

| Method and path | Message | Permission |
|---|---|---|
| `GET /catalog` | `GetCatalog` | `iam.catalog.read` |
| `GET /roles` | `GetRoles` | `iam.roles.read` |
| `POST /roles` | `CreateRole` | `iam.roles.manage` |
| `POST /roles/permissions` | `UpdateRolePermissions` | `iam.roles.manage` |
| `POST /role-template-proposals/apply` | `ApplyRoleTemplateProposal` | `iam.roles.manage` |
| `POST /role-template-proposals/dismiss` | `DismissRoleTemplateProposal` | `iam.roles.manage` |
| `POST /assignments` | `AssignRole` | `iam.access.manage` |
| `POST /assignments/revoke` | `RevokeAssignment` | `iam.access.manage` |
| `POST /grants` | `GrantPermission` | `iam.access.manage` |
| `POST /grants/revoke` | `RevokeGrant` | `iam.access.manage` |
| `GET /access?kind=user&id=…` | `GetSubjectAccess` | `iam.access.read` |
| `GET /audit?take=…&from=…` | `GetAuditLog` | `iam.audit.read` |

`from` is optional and `take` is 1–1000. A command body may carry the message `id` and `createdAt`; when it does
not, the server sets them.

```json
POST /iam/assignments
{
  "subject": { "kind": "user", "id": "alice" },
  "roleId": "accountant",
  "scope": { "dimensions": { "tenant": { "values": ["acme"] } } }
}
```

## Authorization and audit

- Every endpoint requires an authenticated user (otherwise 401).
- The permission of the message (`[RequirePermission<…>]`) is enforced by the message pipeline and again by the
  handler, with the anti-escalation rules of `NEvo.Iam`.
- Query endpoints also check the permission at the endpoint. Command endpoints deliberately do not: a denied
  command reaches the pipeline and is written to the audit log as `Denied`.

## Responses

A success is `200`. Failures are mapped as on every [`NEvo.Messaging.Web`](NEvo.Messaging.Web.md) endpoint:

| Failure | Status |
|---|---|
| `UnauthorizedAccessException`, including a denied permission and anti-escalation | 403 |
| `ResourceNotFoundException` | 404 |
| A concurrency conflict, including `IamConcurrencyConflictException` | 409 |
| Anything else, including validation failures | 500 |

A request ASP.NET Core cannot bind (a missing `take`, `kind` or `id` parameter, or an unreadable body) is rejected
before anything is dispatched, normally with `400`, and writes no audit record.

The problem `detail` is the exception message. A 409 has the members of
[every NEvo conflict](NEvo.Messaging.Web.md#concurrency-conflicts). An IAM role conflict saved nothing; the endpoints
never repeat a command, so the caller reads the current state and sends it again. A conflict was `500` before: a
client or resilience handler that repeats every 5xx no longer repeats it.
