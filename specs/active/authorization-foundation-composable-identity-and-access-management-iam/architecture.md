# Architecture

This document covers the approved model only (decisions.md DEC-01…DEC-14). Code identifiers
are fixed in `api-draft.md`. This document defines structure, flow, invariants and
semantics.

## Chosen structure

**Grant-centric access snapshot (M2).** The logical layers, from the edge inwards:

```
Edge (HTTP request / message ingress / background job)
  1. Establish trusted identity        ExecutionIdentity = Actor (+ optional Subject)
                                        sources: HTTP principal | message feature (in-process) | explicit job scope
  2. Resolve access (lazy, memoized)   IAccessProvider → AccessSnapshot (normalized grants)
  3. Requirement enforcement           [RequirePermission<T>] on message + handler method (AND)
  4. Resource/collection enforcement   PermissionAccess.Filter / IsAllowed / Ensure (one binding)
```

**Core concepts** (all in `NEvo.Authorization`):

- **Permission definition.** A type implementing `IPermissionDefinition`, whose static
  descriptor holds:
  - `PermissionId`: a stable lowercase dotted string, for example `invoices.read`;
  - a display name and an optional group;
  - its declared **scope dimensions** (`ScopeDimension<T>`, for example
    `company : Guid`).

  The CLR name is irrelevant on the wire.
- **Permission registry.** An in-memory registry of the definitions registered for the
  running application. It is filled by explicit registration or by scanning *explicitly
  named* assemblies, and validated at startup.
- **Grant.** `(PermissionId, constraints: dimension → Values{…} | Unrestricted)`, with
  optional provenance. It is language-neutral (string values).
- **Access snapshot.** The identity, the effective grants (already normalized: no roles,
  no overrides), the resolution time and the provider revision.
- **Grant normalizer.** A pure function that implements DEC-03/04/05. Inputs are roles,
  assignments with scope and narrowing restrictions, and direct grants. Output is a list
  of effective grants plus diagnostics. Local RBAC and `NEvo.Iam` both use it, so both
  have identical semantics.
- **Scope bindings.** A map from `(resource or message CLR type, dimension)` to a member
  expression `T → value`. Optionally they add per-permission **conditions**, which come in
  three kinds:
  1. scope membership, generated from the bindings;
  2. expressible conditions: `Expression<Func<T, ConditionContext, bool>>`, where the
     context values are inlined as constants before composition;
  3. point-only conditions: async and non-translatable. `Filter` throws for such
     permissions.
- **Permission access.** The per-permission view of the snapshot. It builds one predicate
  per `(permission, T)`:

  ```
  OR over effective grants g of p:
      AND over declared dimensions d of p:
          g[d] = Unrestricted → true
          g[d] = Values(V)    → V.Contains(binding(T,d)(x))
      AND conditions of kind 2 for (p, T)
  no grants → false
  ```

  `Filter` applies this as `IQueryable.Where`. `IsAllowed` evaluates the compiled form,
  cached per `(p, T)`. `EnsureAsync` evaluates it plus any kind-3 conditions.

**IAM (levels 1–3 built, 4–6 designed).** IAM is a set of NEvo-built modules, composed into
the host:

| Logical module | Package | Responsibility |
|---|---|---|
| Permission catalog | `NEvo.Iam` | Durable view of registry definitions per source (application/module). Synchronized in-process at startup. |
| Role management | `NEvo.Iam` | System roles, templated roles (G2) and administrator roles. Template proposals. |
| Access management | `NEvo.Iam` | Assignments (subject → role, scope, narrowing restrictions), direct grants, validation against the catalog. |
| Local access provider | `NEvo.Iam` | `IAccessProvider` with `Grants \| SubjectResolution`, using the shared normalizer. |
| Audit | `NEvo.Iam` | An append-only audit record of every access, role, catalog and bootstrap change, written in the same transaction. Not optional. |
| Bootstrap | `NEvo.Iam` | Assigns the first administrator to a configured subject once. No credentials are created. |
| Management API | `NEvo.Iam.Web` | Minimal-API endpoints over IAM CQRS commands and queries. |
| Identity + OAuth/OIDC | `NEvo.Iam.Identity` | ASP.NET Core Identity accounts and an OpenIddict server (authorization code + PKCE, client credentials, refresh). Tokens carry identity and protocol claims only. |

IAM authorizes its own management operations with NEvo authorization through its *local*
provider. Its own permissions are `iam.catalog.read`, `iam.roles.read`,
`iam.roles.manage`, `iam.access.read`, `iam.access.manage` and `iam.audit.read`. They are
unscoped at level 3.

## Package boundaries & dependencies

```
NEvo.Core
 ├─ NEvo.Authorization                 (refs: NEvo.Core)            BCL incl. System.Security.Claims; no ASP.NET, no EF
 │    ├─ NEvo.Messaging.Authorization  (refs: NEvo.Authorization, NEvo.Messaging)
 │    ├─ NEvo.Web.Authorization        (refs: NEvo.Authorization; FrameworkReference Microsoft.AspNetCore.App)
 │    └─ NEvo.Iam                      (refs: NEvo.Authorization, NEvo.Messaging.Cqrs, NEvo.EntityFramework)   NEW
 │         ├─ NEvo.Iam.Web             (refs: NEvo.Iam, NEvo.Messaging.Web, NEvo.Web.Authorization)           NEW
 │         └─ NEvo.Iam.Identity        (refs: NEvo.Iam, NEvo.Web.Authorization; OpenIddict.AspNetCore,
 │                                      OpenIddict.EntityFrameworkCore, Microsoft.AspNetCore.Identity.EntityFrameworkCore)  NEW
 ├─ NEvo.Messaging                     reserved-header stripping + IInboundHeaderPolicy (new, neutral)
 │    ├─ NEvo.Messaging.Web            calls stripping + inbound policy; 403 on /dispatch (no auth reference)
 │    └─ NEvo.Messaging.EntityFramework strips reserved keys on persist and restore (no auth reference)
```

Rules checked against `development.package-boundaries`:
- **Downward only.** No package references `NEvo.Iam*` except `NEvo.Iam*` itself.
- **Opt-in.** `NEvo.Authorization` takes no new external package. AC11 holds: ASP.NET
  appears only in `NEvo.Web.Authorization`, `NEvo.Iam.Web` and `NEvo.Iam.Identity`.
- **No new edges among existing packages.** `NEvo.Messaging.Web` and
  `NEvo.Messaging.EntityFramework` do not reference authorization. `NEvo.Web.Authorization`
  does not reference messaging.
- **Composition is done by the application.** `NEvo.Messaging.Authorization` registers its
  `IInboundHeaderPolicy`, and `NEvo.Web.Authorization` registers the HTTP identity source.
- **Package docs and the dependency graph** in `docs/development/package-boundaries.md` are
  updated, with three new nodes.

## Runtime flow & invariants

### 1. Identity establishment

`IExecutionIdentityAccessor` asks the registered `IExecutionIdentitySource`s **in priority
order** and takes the first `Some`:

| Priority | Source | Package | Trust basis |
|---|---|---|---|
| 1 | Message authorization feature (already established for this processing or its parent) | Messaging.Authorization | Set only by NEvo middleware from sources 2–3. Inherited by child contexts. **Never read from headers.** |
| 2 | Explicit identity scope (`IExecutionIdentityScope.Begin(identity)`) | Authorization | Trusted code only (jobs, hosted consumers, tests). AsyncLocal, disposed at the end. |
| 3 | HTTP principal (authenticated `HttpContext.User`) | Web.Authorization | Validated by the host's authentication scheme. `sub` gives a `User` principal. A token without `sub` but with `client_id` gives a `Service` principal. Claim types are configurable. |

`ExecutionIdentity`:
- `Actor` is required.
- `Subject` is always `None` in this delivery (D1). The type supports it for D3.
- The actor's `ClaimsPrincipal` is attached *in-memory only*, for claims-based providers.

### 2. Message processing

- **Message stage `Authorization` (300):** `AuthorizationContextMiddleware`.
  - If the context already has an `AuthorizationFeature` (in-process child), it keeps it.
  - Otherwise it resolves the identity through sources 2–3 and stores a new feature: the
    identity plus an empty snapshot memo.
  - If no identity exists, the feature holds `None`. Enforcement denies later only if a
    requirement exists, so anonymous messages without requirements still run.
- **Inbound transport (`/dispatch`):** before any header copy, core strips reserved keys.
  Then `IInboundHeaderPolicy.Admit(strippedKeys, context)` runs:
  - With no authorization installed, the default policy admits.
  - With authorization installed, the policy returns `Left(DelegationRejectedException)`
    if any `nevo-auth-*` key was present. A legacy `user-context` key is stripped and
    logged, not rejected.
- **Handler stage `Authorization` (200):** `PermissionEnforcementMiddleware`.
  - It collects `[RequirePermission<T>]` from the message type and from
    `HandlerDescription.Method`. Requirements combine as AND, and multiple attributes are
    allowed.
  - For each requirement:
    1. Is the identity present? Otherwise `IdentityUnavailableException`.
    2. Resolve or reuse the snapshot.
    3. Does at least one *applicable* grant exist for that `PermissionId`? Otherwise
       `PermissionDeniedException`. This is **matching by id (R-D1/AC1)**.
    4. If the message type has bindings for every declared dimension of the permission,
       evaluate `IsAllowed(message)`. Otherwise this is a presence check only.
  - The middleware records which requirements were fully scope-checked.
- **Scoped-access guard** (opt-in, `EnableScopedAccessGuard`): a handler middleware
  registered **inside** the handler transaction (order between `Transaction` (300) and
  `Inbox` (400)).
  - After a `Right` result, the guard checks each requirement whose permission is scoped
    and that was not fully checked against the message. If the handler never called
    `GetAccessAsync`/`Filter`/`IsAllowed`/`Ensure` for that permission, the guard returns
    `Left(ScopedAccessNotEnforcedException)`.
  - That `Left` marks the transaction rollback-only (`TransactionHandlerMiddleware.cs:76-80`).
- **Handler code** uses `IAuthorizer`, which is scoped. `IAuthorizer` reads the feature
  through `IMessageContextAccessor`, or the per-DI-scope memo outside messaging.

### 3. Snapshot lifetime (L1, DEC-09)

- The memo is a reference-type holder inside the feature. Child contexts copy the feature
  reference (`MessageContext.cs:33-38`), so retries, in-process events and internal
  dispatch share one snapshot.
- Re-resolution happens when `now − ResolvedAt > AccessSnapshotMaxAge` (default 5
  minutes).
- An inbox redelivery is a new processing with a new feature, so it re-resolves.
- Outside messaging, the memo is per DI scope (for example one HTTP request).
- A failed or cancelled resolution is **not** memoized.

### 4. Provider contract and normalization

- Exactly one `IAccessProvider` is active. Built-in providers:

  | Provider | Package | Capabilities | Source of roles and grants |
  |---|---|---|---|
  | `LocalRoleAccessProvider` | Authorization | `Grants`. `SubjectResolution` only when every assignment is keyed by principal id. | Roles defined in code or configuration. Assignments keyed by principal id and/or by claim value (for example `role`). |
  | `IamAccessProvider` | Iam | `Grants \| SubjectResolution` | IAM store |

- Resolution steps:
  1. Validate the request: if `Subject` is present and differs from the actor, the
     provider must have `SubjectResolution`. Otherwise
     `Left(AccessResolutionException: SubjectResolutionNotSupported)`.
  2. The provider produces raw roles, assignments and direct grants.
  3. `GrantNormalizer` produces effective grants plus diagnostics. Diagnostics are logged,
     and invalid elements contribute nothing.
  4. The snapshot keeps only grants whose `PermissionId` is in the registry, because
     unknown ids are irrelevant to this application.

- **Normalizer semantics** (DEC-03/04/05):
  - A role contributes its permission set.
  - An assignment `(role, scope S, restrictions R[p])` produces, for each p in the role:
    `constraints = S ∩ R[p]` when `R[p]` exists, else `S`.
    - `R[p]` must be a subset of `S` on each dimension. Otherwise the whole assignment is
      invalid and contributes nothing.
    - `Unrestricted ∩ X = X`.
  - A direct grant `(p, constraints)` is taken as is.
  - The grant set is an additive union. Duplicates are kept separate, and set unions are
    not merged across grants, so correlated dimensions are preserved (R-S5).
  - For each grant and its permission p:
    - A constrained dimension that p does not declare makes the grant **inapplicable** to
      p (DEC-04).
    - A dimension p declares that is missing from the grant means **no access** through
      that grant.
    - An empty `Values{}` means no access.

### 5. Enforcement semantics

- **`Filter(IQueryable<T>)`:**
  - The permission is unscoped: `Where(true)` if any applicable grant exists, else
    `Where(false)`.
  - The permission is scoped: the predicate from §Chosen structure.
  - A binding for `(T, d)` is missing for a declared dimension d: throws
    `AuthorizationConfigurationException`. This is a programmer error, never an
    unrestricted query.
  - The permission has kind-3 conditions for T: throws.
  - **The result is always restricted or empty, never unrestricted** unless an explicit
    `Unrestricted` grant exists.
- **`IsAllowed(T)` / `EnsureAsync(T)`:**
  - Both use the same expression, compiled.
  - Null member values are never contained. This matches SQL `IN` semantics for NULL.
  - `EnsureAsync` additionally runs kind-3 conditions and returns
    `Left(PermissionDeniedException)` on failure.
- **Read by id:** `access.Filter(db.Invoices).SingleOrDefaultAsync(x => x.Id == id)`. A
  missing or inaccessible row is indistinguishable to the caller. The recommended endpoint
  result is **404**, so no existence leak (N6 default).
- **Create:** `Ensure` on a target built from **trusted** data. A related entity is loaded
  through `Filter` of its own permission.
- **Update:** load through `Filter` of the update permission, then `Ensure` on the
  destination when scope-bearing fields change. Both happen inside the handler
  transaction.
- **Delete:** load through `Filter` of the delete permission.
- **Bulk operations** (`ExecuteUpdate`/`ExecuteDelete`) must be composed on a filtered
  query. Raw SQL is outside authorization and is documented as such.

### 6. HTTP edge

- The `NEvo.Web.Authorization` adapter registers an `IAuthorizationPolicyProvider` for
  policies named `nevo:perm:<id>`, plus a requirement handler that calls `IAuthorizer`
  (presence check).
- The endpoint helper `RequirePermission<T>()` sets that policy. Endpoint-level checks
  complement message-level checks and do not replace them.
- `NEvo.Messaging.Web` maps `UnauthorizedAccessException` to **403** on every endpoint,
  including `/dispatch`. Every other `Left` maps to 500.

### 7. IAM flows (level 3)

- **Catalog sync.** A hosted service runs at startup, in embedded mode.
  - It takes the registry descriptors and upserts by `(source, PermissionId)`. The
    descriptor hash serves as the version.
  - Changes are audited.
  - A permission absent from the current registry for **its own source** is marked
    `Missing`, never deleted.
  - Other sources are untouched.
  - Sync is idempotent.
  - **Nothing is granted automatically** (R-S7).
- **Templates (G2).**
  - The application registers role templates.
  - Sync creates an editable role from a template only if no role has that template id.
  - If the template hash changes, sync creates a `RoleTemplateProposal`, which is audited.
    An administrator applies or dismisses it.
- **Persistence.** IAM uses a dedicated `IamDbContext` (schema `iam`), with the provider
  configured by the host (`UseDbContext`). NEvo.Iam ships entity configurations only. The
  host generates and applies migrations, for example with `AddMigrationWorker<IamDbContext>()`,
  per the package-boundaries rule that production EF packages leave the provider to the
  application. Writes use NEvo.EntityFramework transaction coordination on this context.
- **Assignment writes.** Each write is validated against the catalog: the permission
  exists; dimensions are declared (DEC-04); restrictions are subsets of the assignment
  scope (DEC-03).
- **Anti-escalation.** The actor needs `iam.access.manage`, and **can only grant what they
  hold**. Every resulting effective grant must be covered by one of the actor's own
  effective grants (per dimension, a subset or `Unrestricted`). Role edits use the same
  rule for every existing assignee.
- **Bootstrap.**
  - It runs if `Iam:Bootstrap:AdministratorSubject` is configured *and* no assignment of
    the system role `iam-administrator` exists.
  - It then assigns that role to the subject once and audits the assignment.
  - It never creates users or passwords.
  - Subsequent starts ignore the setting and log a warning while the setting remains.
- **Identity** (`NEvo.Iam.Identity`):
  - Enabled flows: authorization code with mandatory PKCE, client credentials, and refresh
    token. Password and implicit flows are not enabled.
  - Signing and encryption keys:
    - **outside Development:** configured certificates are required, otherwise startup
      fails;
    - **in Development:** development certificates.
  - Access tokens carry `sub`, `name`, `client_id`, `scope`, `aud`, `iss` and `exp`, and
    **no** roles or permissions.
  - The interactive login UI is provided by the host. The reference example ships a
    minimal one.

### 8. Designed only (levels 4–6, R-X1–R-X3)

- **Remote access provider (level 4).** `RemoteIamAccessProvider : IAccessProvider` calls
  IAM over HTTP as an authenticated service. The effective-access **wire contract v1
  draft** (language-neutral, with no CLR names) is:

  ```json
  { "schemaVersion": 1, "subject": {"kind": "user", "id": "user-123"},
    "application": "erp", "revision": "42", "resolvedAt": "2026-12-21T10:00:00Z",
    "grants": [ { "permission": "invoices.read",
                  "constraints": { "company": {"values": ["A","B"]} } },
                { "permission": "invoices.export",
                  "constraints": { "company": {"unrestricted": true} } } ] }
  ```

  - The cache key is `issuer + subject + tenant + application + revision`.
  - An expired or missing cache entry triggers resolution. A resolution failure returns
    `Left`, never allow.
  - The freshness bound is configurable.
- **D3 delegation.** A signed delegation token issued by IAM (or OAuth token exchange)
  carries `Subject` in an `nevo-auth-delegation` header, with an audience and TTL. It
  would populate `ExecutionIdentity.Subject` only after verification, and needs an
  outbound header policy, which is added then.
- **Tenancy (level 5).** `ExecutionIdentity` gains `Tenant`, established from validated
  membership. Snapshots, caches and audit are keyed by tenant. Isolation is enforced by EF
  named query filters (C2) independently of grants. A cross-tenant operation needs an
  explicit administrative context.
- **Standalone IAM.** A thin host composes the same `NEvo.Iam*` modules. Manifest
  provisioning (registry export → authenticated catalog import) replaces in-process sync.
  Federation links `(issuer, subject)` external identities, never by email.

## Failure & transaction semantics

| Situation | Result | HTTP via Messaging.Web |
|---|---|---|
| No identity, requirement present | `Left(IdentityUnavailableException)` (an `UnauthorizedAccessException`) | 403 (401 comes from the endpoint's own `RequireAuthorization`) |
| No applicable grant, or the scope check fails | `Left(PermissionDeniedException)` with the `PermissionId` only (no resource data) | 403 |
| Provider failure or unavailable, subject unsupported | `Left(AccessResolutionException)` (not memoized, never allow) | 500 |
| Inbound `nevo-auth-*` header with authorization installed | `Left(DelegationRejectedException)` before processing | 403 |
| Missing binding, `Filter` on a point-only permission, unregistered permission used | **throws** `AuthorizationConfigurationException` (programmer error, per coding conventions) | 500 |
| Registry duplicates or invalid ids, an attribute referencing an unregistered permission, local-RBAC diagnostics in strict mode | Startup failure (options validation on start) | n/a |
| Guard violation | `Left(ScopedAccessNotEnforcedException)`, which rolls back the handler transaction | 500 |
| Cancellation | `OperationCanceledException` propagates unwrapped as `Left` (consistent with `TransactionExceptions.cs:12`) and is not memoized | n/a |

**Transactions.**
- Identity and snapshot resolution happen **outside** message retry and transaction
  (stage 300), so provider calls are not inside a DB transaction.
- Requirement enforcement (handler stage 200) happens **before** the handler transaction
  and inbox. A denied message never opens a transaction and never records inbox state, so
  a later redelivery with a granted identity can still process it.
- Resource checks run inside the handler transaction. **TOCTOU guarantee:** the resource
  is loaded through `Filter` within the transaction, and the entity's optimistic
  concurrency token (when configured) detects concurrent scope changes at save time.
  Without a concurrency token the guarantee is the database isolation level. This is
  documented.
- IAM writes and their audit records commit atomically in `IamDbContext`. There is no
  atomicity with business contexts.

## Documentation & verification impact

**Documentation** (part of delivery):

| Document | Change |
|---|---|
| `docs/development/architecture-overview.md` | Module map: authorization maturity, the three `NEvo.Iam*` packages |
| `docs/development/package-boundaries.md` | New graph and nodes. OpenIddict and Identity are allowed only in `NEvo.Iam.Identity`. |
| `docs/development/message-context.md`, `messaging-pipeline.md` | `AuthorizationFeature`, reserved headers, stripping, the inbound policy, stage placement |
| `docs/development/extension-points.md` | `IAccessProvider`, `IExecutionIdentitySource`, `IInboundHeaderPolicy`, scope bindings and conditions |
| `docs/usage/authorization.md` | Rewritten: definitions, registration, message, handler and direct checks, the Invoice scenarios, local roles, IAM |
| `docs/usage/choosing-packages.md`, `example-app-walkthrough.md` | Rewritten for the new example |
| `docs/reference/packages/NEvo.{Authorization,Messaging.Authorization,Web.Authorization,Messaging,Messaging.Web,Messaging.EntityFramework}.md` | Updated |
| new `docs/reference/packages/NEvo.Iam.md`, `NEvo.Iam.Web.md`, `NEvo.Iam.Identity.md` | New |
| `docs/project/known-issues.md` | Remove "PermissionName not checked", "validator-type check disabled" and "500 not 403". Update the ServiceB entry. |
| `docs/decisions/ADR-0002-authorization-model.md` | New: DEC-01, DEC-03, DEC-08 |

**Verification** (`dotnet build`, `dotnet test`):

| Test group | Covers |
|---|---|
| Defect regression | AC1. AC2 via R1, R2, R3, R4, R5 and R8. R6–R7 are not applicable under D1. |
| Normalizer property and table tests | AC4: correlated dimensions, narrowing, undeclared and missing dimensions, empty sets, `Unrestricted` |
| Dual-path test matrix (SQLite) | AC5: the same data through `Filter` (EF) and `IsAllowed` (compiled), including nulls and nested navigation |
| Invoice reference scenario | AC5, AC6: the same handlers under claims roles, subject-keyed local roles and embedded IAM |
| Startup validation | AC7 |
| Catalog sync | AC7: idempotency, `Missing`, no auto-grant |
| IAM management | AC8: anti-escalation, bootstrap, audit |
| Messaging.Web | AC9: 403 on `/dispatch`, command and query endpoints |
| Identity setup | AC10: flows enabled and disabled, key requirement outside Development, token claim content |
| Package-reference check | AC11: test or CI script over csproj references |
| Guard | Rollback on a missing access call |
| Cancellation and provider failure | AC3 |
