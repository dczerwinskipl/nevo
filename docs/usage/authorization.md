---
id: guides.authorization
type: product
title: Authorization
status: current
summary: >
  Permissions, registration, message and handler checks, authorized queries and updates, local roles and embedded IAM,
  built on the compiled concept examples.
read_when:
  - configuring authorization and permissions in NEvo
  - using [RequirePermission<T>], IAuthorizer or authorized queries
  - assigning roles locally or through embedded IAM
  - deciding where the IAM database lives and how it is migrated and monitored
---

# Authorization

## Goal

Declare permissions, enforce them on messages, direct calls and data access, and choose where access comes from (token
claims, local configuration or embedded IAM) without changing application code.

## Prerequisites

- A working command or query handler (see [Commands](commands.md) and [Queries](queries.md)).
- Packages (see [Choosing packages](choosing-packages.md)):
  [`NEvo.Authorization`](../reference/packages/NEvo.Authorization.md), and as needed
  [`NEvo.Authorization.EntityFramework`](../reference/packages/NEvo.Authorization.EntityFramework.md),
  [`NEvo.Messaging.Authorization`](../reference/packages/NEvo.Messaging.Authorization.md),
  [`NEvo.Web.Authorization`](../reference/packages/NEvo.Web.Authorization.md) and
  [`NEvo.Iam`](../reference/packages/NEvo.Iam.md).

## The examples

The code of this guide is not repeated here. It lives in
[`examples/Concepts/NEvo.Examples.Concepts`](../../examples/Concepts/NEvo.Examples.Concepts/README.md), which is compiled with
warnings as errors and run by `tests/NEvo.Examples.Concepts.Tests`.

| File | Shows |
|---|---|
| [`Invoicing/Authorization/`](../../examples/Concepts/NEvo.Examples.Concepts/Invoicing/Authorization/InvoicingBindings.cs) | The `company` scope dimension, permission definitions, scope bindings |
| [`Hosts/InvoicingHost.cs`](../../examples/Concepts/NEvo.Examples.Concepts/Hosts/InvoicingHost.cs) | `Common`, `LocalRoles`, `EmbeddedIam` and `Endpoints` |
| [`ExportReport.cs`](../../examples/Concepts/NEvo.Examples.Concepts/Invoicing/UseCases/ExportReport.cs) | An unscoped permission on a message and in a service without Messaging |
| [`GetInvoices.cs`](../../examples/Concepts/NEvo.Examples.Concepts/Invoicing/UseCases/GetInvoices.cs), [`InvoiceStatistics.cs`](../../examples/Concepts/NEvo.Examples.Concepts/Invoicing/UseCases/InvoiceStatistics.cs), [`GetInvoice.cs`](../../examples/Concepts/NEvo.Examples.Concepts/Invoicing/UseCases/GetInvoice.cs) | Paging, counting, grouping, sums, reading one resource |
| [`Invoicing/UseCases/`](../../examples/Concepts/NEvo.Examples.Concepts/Invoicing/UseCases/CreateInvoice.cs) | Create, update, move, delete, bulk delete and update, one file for each |

## Steps

### 1. Define permissions, dimensions and bindings

- A permission is a type implementing `IPermissionDefinition` with a static `Descriptor`
  (`Permission.Define(id, name).InGroup(..).ScopedBy(dimension)`). The id is stable and independent of CLR names.
- A `ScopeDimension<T>` names one axis of data scope, for example `company`. The application defines it.
- An `IScopeBindingProvider` says, per resource type, which member carries each dimension
  (`b.For<Invoice>().Dimension(..)`). A binding on a message type is checked before the handler runs. Conditions are
  added with `.Condition<TPermission>(..)` or `.PointOnlyCondition<TPermission, TCondition>()`.

### 2. Register

`AddNevoAuthorization` takes the permissions (`AddPermissionsFrom`, `AddPermission<T>`), the bindings
(`AddScopeBindings<T>`), the integrations (`AddEntityFrameworkQueries`, `AddMessageAuthorization`,
`AddHttpIdentity`) and exactly one access source: `UseLocalRoles`, `UseNevoIam` or `UseAccessProvider<T>`. See
`InvoicingHost.LocalRoles` and `InvoicingHost.EmbeddedIam`; only the access source differs.

Invalid definitions, a missing binding on a message and more than one access provider fail at startup.

For a [repeatable operation](repeatable-operations.md) (`IRepeatableMessage`), `AddMessageAuthorization` also registers
`IOperationCaller` (using `Principal.ToKey()`). Every scoped `[RequirePermission<T>]` on a repeatable message **must**
have a `For<TMessage>()` scope binding; because a replay answers from memory without invoking the handler, a missing
binding fails at handler stage 350 with an error naming the message and the permission.

### 3. Check a permission

| Where | How | Example |
|---|---|---|
| On the message or handler | `[RequirePermission<T>]`; several are combined with AND. Enforced by `AddMessageAuthorization` at [handler stage 200](../development/messaging-pipeline.md#authorization-stages) | `CreateInvoice`, `ExportReport` |
| In code, no resource | `authorizer.For<T>().EnsureGrantedAsync` | `ReportService` |
| In code, one object | `EnsureAsync(resource)` (scope and all conditions) or `IsAllowedAsync(resource)` (scope and expressible conditions) | `MoveInvoiceHandler` |
| On an HTTP endpoint | `.RequirePermission<T>()`: a presence check that complements message checks | `InvoicingEndpoints.MapInvoicing` |

There are no synchronous checks. A denial is `Left(PermissionDeniedException)` and a missing identity
`Left(IdentityUnavailableException)` (both `403` over `NEvo.Messaging.Web`). A provider failure is
`Left(AccessResolutionException)` (`500`), never an allow.

### 4. Read and change data through authorized queries

`authorizer.For<T>().Query(db.Set)` is the common path. It returns a recipe without I/O, bound to the current identity.
You shape it with typed operators (`Where`, `OrderBy`, `ThenBy`, `Skip`, `Take`, `Distinct`, `Select`, `GroupBy`,
`SelectMany`) and end it with a terminal. The permission filter is applied to the root first, then your shape.

- **Terminals:** `ToListAsync`, `FirstOrNoneAsync`, `SingleOrNoneAsync`, `CountAsync`, `LongCountAsync`, `AnyAsync`,
  `SumAsync`, `MinAsync`, `MaxAsync`, `AverageAsync`, `ExecuteDeleteAsync`, `ExecuteUpdateAsync`.
- **`Option` results.** "No row" is `None`, not a failure. `RequireSome(() => ..)` (in `NEvo.Core`) turns it into your not-found error,
  so an absent and an invisible row look the same (`GetInvoiceHandler`; derive the error from
  `ResourceNotFoundException` for a `404`).
- **`Then`** is the escape hatch for the other operators that keep membership (`SkipWhile`, `TakeWhile`, `ThenInclude`,
  and so on). Operators that could add or substitute rows (`Union`, `Join`, `IgnoreQueryFilters`, `FromSql`, ...) are
  rejected before any I/O. The full
  [shape rules](../reference/packages/NEvo.Authorization.md) are in the package reference, under "Permission model".
- **Why no `IQueryable` is returned.** It could be enumerated after a grant was revoked or after its frame ended.
  Materialized results stay usable; nothing deferred survives the call.
- **Bulk changes** run only when the executor can prove that the update cannot change a member the permission's scope or
  conditions read. Otherwise load the object with the query, check the destination with `EnsureAsync`, and save it
  (`MoveInvoiceHandler`).
- **Advanced handle.** `GetAccessAsync` returns a `PermissionAccess` for code that reuses one permission
  (`IsGrantedAsync`, `GetGrantsAsync`, `IsAllowedAsync`, `EnsureAsync`, `Query`). Each call takes a fresh snapshot.

EF Core sources need `AddEntityFrameworkQueries`; see
[supported providers](../reference/packages/NEvo.Authorization.EntityFramework.md).

### 5. The invoice scenarios

With local roles, `InvoicingHost.LocalRoles` gives an accountant read and create on invoices of companies A and B and
update in A only, with no delete.

The [booking system](example-app-walkthrough.md#users-roles-and-modes) is a larger application: its roles are scoped to
hotels, and the same handlers run with roles from token claims, from configuration and from embedded IAM.

### 6. Local roles

`UseLocalRoles` defines roles in code (`Role(id).Grants<T>()`) and assigns them:

| Source | Call |
|---|---|
| Code | `Assign(principal, role, a => a.Scope(..).Restrict<TPermission, T>(..))` |
| Configuration | `BindConfiguration(section)` |
| A claim naming a role, no scope | `AssignFromClaim("role")`; grants nothing on scoped permissions |
| A claim carrying a role and its scope | `AssignFromScopedClaim("role")` |

A restriction only narrows the scope of its assignment. Restricting a permission that the role does not grant is a
configuration mistake, and it does not just drop the restriction: **the whole assignment gives no access**. For
`AssignFromClaim` (a mistake when no role grants the permission) that is everything from that claim type; for a scoped
claim it is that claim value. `StrictGrantDiagnostics` fails startup for assignments in code or configuration and for
`AssignFromClaim`. A scoped claim value arrives with the token, so it fails no startup and gets no diagnostic. See
[restrictions on ungranted permissions](../reference/packages/NEvo.Authorization.md) in the package reference.

### 7. Embedded IAM

Replace `UseLocalRoles` with `UseNevoIam()` and add `AddNevoIam` (`InvoicingHost.EmbeddedIam`). Roles, assignments and
grants are then managed by [commands and queries](../reference/packages/NEvo.Iam.md#management-commands-and-queries),
optionally over HTTP with [`MapNevoIam`](../reference/packages/NEvo.Iam.Web.md). Handlers and messages do not change.
Sign-in and token issuance are the separate [`NEvo.Iam.Identity`](../reference/packages/NEvo.Iam.Identity.md); an
external identity provider works too.

For the security and deployment side, see
[IAM security and deployment](iam-security-and-deployment.md).

### 8. Background jobs and consumers

A job or hosted consumer has no HTTP user. Open an identity with `IExecutionIdentityScope.Begin(identity)` around the
work and dispose it afterwards. Only trusted code may do this. A nested scope has its own snapshot and restores the
previous one. A consumer of messages from another process runs under its own identity: `nevo-auth-*` headers are never
accepted.

## Constraints and failure modes

- **Snapshot freshness.** Access is resolved on first need and reused within its frame for at most
  `AccessSnapshotMaxAge` (default 5 minutes), then resolved again before the next operation. A failed refresh denies.
  A revocation can therefore take that long to apply to work already running.
- **Time of check to time of use.** Load a resource through an authorized query inside the handler transaction, and give
  the entity an optimistic concurrency token if its scope can change concurrently. Without a token, the guarantee is
  only that of the database isolation level.
- **Lazy loading.** Data reached through a navigation of an authorized row is not authorized separately. Lazy-loading
  proxies are outside the contract; use `Include` or a projection.
- **Raw SQL** and data access that bypasses the authorized query are not filtered. The opt-in
  [scoped-access guard](../reference/packages/NEvo.Messaging.Authorization.md) finds handlers that never consulted a
  scoped permission, as a development and test aid.
- **Query providers.** A source whose provider has no executor makes `Query` throw
  `AuthorizationConfigurationException`.

## IAM management (`NEvo.Iam`)

### Subjects, delegation and bootstrap

- **Subjects** are `kind:id` (`user`, `service`, `system`). One subject has any number of assignments and direct grants,
  and `user:x` and `service:x` are different principals.
- **Bootstrap** is configured by the host: `Iam:Bootstrap:AdministratorSubject` gets `iam-administrator`, and
  `Iam:Bootstrap:Grants` lists business permissions granted to it directly. `iam-administrator` holds only the IAM
  management permissions.
- **No administrator exemption.** Anti-escalation applies to everybody: you can give only what you hold. Put the
  business permissions the first administrator must delegate into the bootstrap grants.
- **No automatic grants.** A permission added later is granted to nobody. It comes from a recovery run or from normal
  delegation.
- **Replay and recovery.** A consumed `Iam:Bootstrap:Nonce` does nothing, and a restart does not undo a revocation. If
  all administrators are lost, set a new nonce and restart; that run is audited.

Details: [Bootstrap and recovery](../reference/packages/NEvo.Iam.md#bootstrap-and-recovery).

### Management access, sign-in and recovery

- **Management access needs MFA.** Outside Development a user gets the `iam.*` permissions only when the identity
  carries `amr` = `mfa`, from the first request after the grant. Business permissions, service clients and `system`
  jobs are not affected. An external identity provider must send it, and only `UseNevoIam()` can grant these
  permissions. The exact rule is in [`NEvo.Iam`](../reference/packages/NEvo.Iam.md#management-access-needs-mfa).
- **Trusted redirect URIs** are a required production setting of `NEvo.Iam.Identity`
  ([details](../reference/packages/NEvo.Iam.Identity.md#trusted-redirect-destinations)).
- **A lost second factor** is recovered with `ResetAccountMfa`, optionally `ResetAccountPassword`, then
  `IssueMfaEnrollmentCode`, in that order
  ([steps](../reference/packages/NEvo.Iam.Identity.md#recovering-a-lost-second-factor)).

### Concurrency conflicts

`AssignRole`, `UpdateRolePermissions` and `ApplyRoleTemplateProposal` can return
`Left(IamConcurrencyConflictException)`: another operation changed the same role. Nothing was saved and NEvo does not
retry. Send the command again in a new DI scope under the actor's identity (over HTTP, send the request again). It is
authorized against the current state and can now be denied. The HTTP endpoints answer this conflict with `409` and the
code `concurrency-conflict` (it was `500`, so a client that repeats every 5xx no longer repeats it). A bounded loop is in
[Management commands and queries](../reference/packages/NEvo.Iam.md#management-commands-and-queries). The guarantee
needs `READ COMMITTED` or stronger, and the conflict result is verified under `READ COMMITTED` only.

### Persistence and deployment

- **Provider.** IAM needs a relational provider. The host chooses it, the connection and the migrations.
- **Database.** The IAM database can be the business database or a separate one. Business code never uses
  `IamDbContext`, and IAM and business changes are **never atomic** with each other. Dispatch each IAM command as its
  own message.
- **Migrations** are generated by the host and applied before it starts, including the `Revision` column of
  `IamRoles` ([how](../reference/packages/NEvo.Iam.md#catalog-role-templates-system-role-and-access-provider)).
- **Inbox.** An inbox in the business database does not deduplicate IAM commands when IAM has its own database: a second
  delivery runs the command again. Business commands are not affected. See
  [Several databases in one host](inbox-outbox.md#several-databases-in-one-host).
- **Audit.** IAM audit is [NEvo.Audit](audit.md) on the store `nevo-iam` with IAM rules on top. Register the
  `nevo-audit` health check and watch it together with the counter
  `nevo.audit.failure_write_errors{store="nevo-iam"}`: a failure record that could not be written shows there.
- **Verified providers.** SQLite and SQL Server, including protocol revocation
  ([what exactly](../reference/packages/NEvo.Iam.Identity.md#verified-store-behaviour-openiddict-7101)). No other
  provider is verified.
- **Several hosts** may start together; lost attempts leave expected `Failed` audit records
  ([startup sync](../reference/packages/NEvo.Iam.md#catalog-role-templates-system-role-and-access-provider)).
- **A new management permission** reaches existing administrators only through an approved
  [system role upgrade](../reference/packages/NEvo.Iam.md#upgrading-the-system-role).

### Beyond this library

Further levels (an extensible IAM model, remote and standalone IAM) are designed only and **not built**. See
[IAM extensibility](../development/iam-extensibility.md).

## Verification

Call the endpoint as a principal with and without the grant: success, then `403`. Read a row outside the scope by id:
the same `404` as an unknown id (`GetInvoiceHandler` in the examples). The scenario tests of the
[booking system](example-app-walkthrough.md) check success, `403`, and the same `404` for changing an object by id outside the
scope and an unknown one (`tests/NEvo.Booking.Tests`).

## Next steps

[Transactional execution](transactional-execution.md), [Audit](audit.md) and
[Troubleshooting](troubleshooting.md).
