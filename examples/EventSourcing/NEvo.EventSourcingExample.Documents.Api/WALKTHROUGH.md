# Documents.Api walkthrough

This walkthrough demonstrates the Documents Event Sourcing example end to end.

Run the service directly — no other example project or Identity.Api needs to be
running. The authorization mode is the configuration key `Authorization:Mode`
(`claims-roles`: roles come from validated `role` claims; `local-roles`: roles are
assigned to `sub` from configuration); the domain code is identical in both. There is one
launch profile per mode. The service listens on `http://localhost:5299`.

Tokens are validated JWTs. In Development the issuer is this host's own `dotnet user-jwts`
signing key; outside Development the host needs an external trusted issuer
(`Authentication:Schemes:Bearer:Authority` and `ValidAudiences`). Roles are trusted only
because the host validated the token's signature — headers never supply roles.

**Create the tokens first, then start the host.** The project has a `UserSecretsId`; the first
`dotnet user-jwts create` stores the signing key in user secrets, which a host that is already
running has not loaded (it would answer `401`). If you create the first token while it runs,
restart it. `--name` sets `sub` (do not use `--claim sub=...`: that adds a second `sub`).

```
cd examples/EventSourcing/NEvo.EventSourcingExample.Documents.Api
# claims-roles: the `role` claim names the role
APPROVER_TOKEN=$(dotnet user-jwts create --name 22222222-2222-2222-2222-222222222222 --role approver -o token)
# local-roles: only `sub` matters; this subject is assigned `approver` in appsettings.Development.json
APPROVER_TOKEN=$(dotnet user-jwts create --name 22222222-2222-2222-2222-222222222222 -o token)
# a caller without the permission (either mode)
OTHER_TOKEN=$(dotnet user-jwts create --name 11111111-1111-1111-1111-111111111111 -o token)

dotnet run --launch-profile claims-roles     # or: --launch-profile local-roles
```

## What this demonstrates

| Concept | Where |
|---|---|
| Aggregate-method convention | `CreateDocument`, `ChangeDocument`, `ApproveDocument` (`Domain/Document.cs`) |
| Message-level permission requirement | `[RequirePermission<ApproveDocuments>]` on `ApproveDocument` (`UseCases/ApproveDocument.cs`) |
| `AddEventSourcing(options => {...})` | `Program.cs` |
| `MapCommandEndpoint` / `MapQueryEndpoint` | `DocumentsEndpoints.cs` |
| Plain, private domain events | `Domain/DocumentEvents.cs` |
| An integration event made from a domain event | `Integration/DocumentIntegrationEvents.cs`, `Contracts/DocumentWasApproved.cs` |
| Reload-after-write reconstructing concrete state | Query steps 2 and 4 below |

Every Document command is handled through the aggregate-method convention — no explicit
Event Sourced handler is demonstrated in this example. `EditableDocument.Approve`
receives the current user's identity as a framework-resolved additional parameter
(`ICurrentIdentity`, aggregate-method convention parameter injection) rather
than through an explicit handler — see "About the resolved `approvedBy`" below.

Aggregate-aware authorization (`IAggregateAuthorization<TCommand, TAggregate>`, e.g.
"only the creator may approve") is **not** demonstrated here: this domain has no
creator/owner concept, and message-level permission already demonstrates the
authorization integration end to end. Adding a second, resource-aware authorization
mechanism on top would mean growing the domain (a `CreatedBy` field with no other use)
just to exercise the extension point.

## Who may do what

Creating, changing and reading a document need no sign-in, **on purpose**: the example shows one protected operation,
approving, next to anonymous ones. Do not copy the anonymous endpoints into an application of your own without deciding it.

## Layout

One module, in the folders every module under `examples` has
([layout of a module](../../../docs/development/coding-conventions.md#layout-of-a-module)): `Domain/`, `UseCases/`,
`Integration/`, `Contracts/`, `Authorization/`, `DocumentsModule.cs` and `DocumentsEndpoints.cs`. `Program.cs` and
`HostAuthorization.cs` are the composition of the host.

The methods of the aggregate take the command, and `Approve` takes the identity of the caller. This is the convention of
`NEvo.Ddd.EventSourcing` and what the example shows, and the one exception to the rule that `Domain/` takes nothing from
messaging or authorization.

The host answers `GET /health` and `GET /alive`.

## Events

The events of a document (`DocumentCreated`, `DocumentChanged`, `DocumentApproved` in `Domain/DocumentEvents.cs`) are plain
records that stay in this service. They are stored in the stream and then dispatched. They do not derive from `Event`.

`Integration/DocumentIntegrationEvents.cs` says what others hear: `DocumentApproved` becomes `DocumentWasApproved` (`Contracts/`). A draft and
its changes are not announced, because others may rely on an approved document only. `AddDocuments` registers that
mapping. The example has no receiver, so step 5 shows nothing of it; `tests/NEvo.EventSourcingExample.Tests` checks it.

See [Event Sourcing](../../../docs/usage/event-sourcing.md#domain-events-and-integration-events).

## Step by step

Set an id to reuse across requests:

```
DOC_ID=$(uuidgen)   # or any GUID
```

### 1. Create (`POST /api/documents`)

```
curl -X POST http://localhost:5299/api/documents \
  -H "Content-Type: application/json" \
  -d "{\"documentId\":\"$DOC_ID\",\"data\":\"hello\"}"
```

Expect `200 {}`.

### 2. Query (`GET /api/documents/{documentId}`, `MapQueryEndpoint`)

```
curl http://localhost:5299/api/documents/$DOC_ID
```

Expect `{"documentId":"...","data":"hello","approved":false,"approvedBy":null}`
— `EditableDocument`-shaped (`approved: false`).

### 3. Change (`POST /api/documents/change`)

```
curl -X POST http://localhost:5299/api/documents/change \
  -H "Content-Type: application/json" \
  -d "{\"documentId\":\"$DOC_ID\",\"data\":\"updated\"}"
```

Querying again shows `"data":"updated"` — the aggregate reloaded from its event stream
before applying the change, not from an in-memory shortcut.

### 4. Approve without the required permission (message-level permission, denied)

First, with no token at all:

```
curl -i -X POST http://localhost:5299/api/documents/approve \
  -H "Content-Type: application/json" \
  -d "{\"documentId\":\"$DOC_ID\"}"
```

Expect `401` — `RequireAuthorization()` on the endpoint rejects an unauthenticated
request outright (see `DocumentsEndpoints.cs`). A token signed by any other key gets `401` too.

Then, authenticated but without the permission (`$OTHER_TOKEN`):

```
curl -X POST http://localhost:5299/api/documents/approve \
  -H "Content-Type: application/json" \
  -H "Authorization: Bearer $OTHER_TOKEN" \
  -d "{\"documentId\":\"$DOC_ID\"}"
```

Expect a `403` Problem response — `PermissionEnforcementMiddleware` denies the request
because `ApproveDocument`'s `[RequirePermission<ApproveDocuments>]` requirement isn't met,
returning a `PermissionDeniedException` (`UnauthorizedAccessException`-derived) that
`NEvo.Messaging.Web`'s HTTP mapping recognizes by type and maps to `403`. Sending an
`X-Roles`-style header or a `role` header does not change that: only validated token claims
(`claims-roles`) or configured assignments of `sub` (`local-roles`) grant anything.

### 5. Approve with the required permission

```
curl -X POST http://localhost:5299/api/documents/approve \
  -H "Content-Type: application/json" \
  -H "Authorization: Bearer $APPROVER_TOKEN" \
  -d "{\"documentId\":\"$DOC_ID\"}"
```

Expect `200 {}`.

### 6. Query again — reload produces `ApprovedDocument`-shaped data

```
curl http://localhost:5299/api/documents/$DOC_ID
```

Expect a response shaped like
`{"documentId":"...","data":"updated","approved":true,"approvedBy":"user:22222222-2222-2222-2222-222222222222"}`
— `approved: true`, proving the aggregate reloaded from its event stream as
`ApprovedDocument`, not the previous `EditableDocument` state, and `approvedBy` is the
key of the authenticated caller from step 5 (see below), not a fabricated value.

### 7. Query a non-existent document

```
curl -i http://localhost:5299/api/documents/$(uuidgen)
```

Expect `404` with `"detail":"Document '...' was not found."` —
`DocumentNotFoundException` derives from `ResourceNotFoundException`, which
`NEvo.Messaging.Web` maps to `404`.

### About the resolved `approvedBy`

`EditableDocument.Approve(ApproveDocument command, ICurrentIdentity currentIdentity)`
resolves `currentIdentity` per-invocation through the aggregate-method convention's
parameter-injection mechanism; `ApprovedBy` is set from
`currentIdentity.Identity.Effective.ToKey()` — the principal the host built from the
validated token's `sub` (see `Domain/Document.cs`). Declaring `ICurrentIdentity` means the decision
requires an identity: if none is available, the framework never invokes `Approve` at all,
rather than the aggregate fabricating an identity or handling the absence itself.

## Optimistic concurrency

The example uses expected-version optimistic concurrency. Concurrency conflicts are
covered by the Event Sourcing core tests (`tests/NEvo.Ddd.EventSourcing.Tests`); see the
Event Sourcing user guide (`docs/usage/event-sourcing.md`) for the full explanation.
