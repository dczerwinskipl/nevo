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
| 3 | HTTP principal (authenticated `HttpContext.User`) | Web.Authorization | Validated by the host's authentication scheme. The principal kind is resolved deterministically (§1a). |

`ExecutionIdentity`:
- `Actor` is required.
- `Subject` is always `None` in this delivery (D1). The type supports it for D3.
- The actor's `ClaimsPrincipal` is attached *in-memory only*, for claims-based providers.

### 1a. Principal kinds and subject keys

- **Principal key.** A principal is always the pair `(Kind, Id)`.
  - Its canonical encoding is `user:<id>`, `service:<id>` or `system:<id>`. The kind
    prefix is lowercase. The id is case-sensitive and may contain `:` after the first
    separator.
  - This encoding is used on the wire (IAM commands, queries, configuration), in logs
    and audit, and in the bootstrap setting.
  - IAM persistence stores `SubjectKind` and `SubjectId` in separate columns, with a
    unique composite index.
  - A user and a service with the same id text are **different principals**.
- **HTTP kind resolution** (`HttpIdentityOptions`), first match wins:
  1. If a `principal_kind` claim exists (the claim type is configurable), its value
     (`user` / `service`) selects the kind. The id comes from `sub`, or from `client_id`
     when `sub` is absent.
  2. Otherwise, if `client_id` is present and `sub` is either absent or equal to
     `client_id` (as RFC 9068 issuers emit for client-credentials tokens), the principal
     is `Service(client_id)`.
  3. Otherwise `sub` is present and the principal is `User(sub)`.
  4. Otherwise there is no identity.
- **`NEvo.Iam.Identity` always emits `principal_kind`.** It emits `user` for
  authorization-code and refresh tokens, and `service` for client-credentials tokens
  (where `sub` = `client_id`). Kind resolution for its tokens therefore never relies on
  rule 2.

### 2. Message processing

Pipeline nesting (stage values from `MessageProcessingStage` /
`MessageProcessingHandlerStage`):

```
message chain:  Authorization 300 → TransactionRetry 400 → Transaction 500 → Inbox 600 → strategy
  strategy → per handler:  Authorization 200 → Transaction 300 → Inbox 400 → Resilience 500 → handler
```

- Each retry attempt re-runs only stages above 400, in a child context
  (`TransactionRetryMessageProcessingMiddleware.cs:61-67`).
- Internal synchronous dispatch reuses the **same** context object
  (`InternalSyncProcessDispatchStrategy`).
- Parallel event handlers get isolated child contexts.

**Message stage 300: `AuthorizationContextMiddleware`. This is the single provider-call
point in messaging.**
- If the context already has an `AuthorizationFeature` (a nested or in-process message on
  the same or a child context), the middleware reuses it unchanged: there is no new
  identity and no new provider call.
- Otherwise it resolves the identity (sources 2–3) and stores a new feature.
- **If an identity exists, it resolves the access snapshot eagerly, here.** This call
  happens outside message retry, the message transaction and the inbox. A failure
  (`AccessResolutionException`, or cancellation) short-circuits the message with `Left`
  before any transaction or inbox state exists.
- With no identity, the feature holds `None` and no snapshot. Messages without
  requirements still run.
- **Nothing inside the message (handler enforcement, guard, `IAuthorizer` calls in
  handlers, nested messages) ever calls the provider again.** It only reads the memo.

**Inbound transport (`/dispatch`).** Before any header copy, core strips reserved keys, and
then `IInboundHeaderPolicy.Admit(strippedKeys, context)` runs:
- With no authorization installed, the default policy admits.
- With authorization installed, the policy returns `Left(DelegationRejectedException)` if
  any `nevo-auth-*` key was present. A legacy `user-context` key is stripped and logged,
  not rejected.

**Handler stage 200: `PermissionEnforcementMiddleware`, for each handler invocation and
each attempt.**
1. Start a **new per-invocation tracker** (see below).
2. Collect `[RequirePermission<T>]` from the message type and from
   `HandlerDescription.Method`. Requirements combine as AND.
3. For each requirement:
   1. Is the identity present? Otherwise `IdentityUnavailableException`.
   2. Read the memoized snapshot.
   3. Does at least one *applicable* grant exist for that `PermissionId`? Otherwise
      `PermissionDeniedException`. This is **matching by id (R-D1/AC1)**.
   4. **Message-level check:**
      - If a binding registration `For<TMessage>()` exists, run
        `EnsureAsync(message)` (async, all condition kinds, §5). This applies whether the
        permission is scoped or unscoped.
      - Startup validation guarantees that such a registration covers every declared
        dimension.
      - Without a registration for the message type, the check is presence only.
      - A fully performed message check is recorded in the tracker.

**Per-invocation tracking (guard bookkeeping).**
- The tracker is **not** part of `AuthorizationFeature`. It lives in a separate
  `HandlerAccessTracking` context feature that implements
  `INonInheritableMessageContextFeature`, so child contexts never copy it.
- The enforcement middleware **pushes** a fresh tracker (saving any previous one on the
  context), runs `next()`, and **restores** the previous tracker in `finally`. This makes
  the tracker a per-invocation stack:
  - Sequential sibling handlers on one context each get their own tracker.
  - A nested message dispatched on the same context pushes its own tracker and pops it
    before control returns to the outer handler, so nested consultations never count for
    the outer handler.
  - Retry attempts re-enter stage 200 and push a new tracker.
  - Parallel handlers have isolated contexts.
- `IAuthorizer` records `GetAccessAsync`, `Filter`, `IsAllowed` and `Ensure` usage for a
  permission into the **current top tracker** through the foundation seam (§2a). Usage
  outside any handler is not recorded.

**Scoped-access guard** (opt-in, `EnableScopedAccessGuard`): a handler middleware at order
`MessageProcessingHandlerStage.Transaction + 50` (inside the handler transaction, outside
the handler inbox).
- After a `Right`, it reads the **current invocation's** tracker. If a required permission
  is scoped and was neither message-checked nor consulted by that invocation, it returns
  `Left(ScopedAccessNotEnforcedException)`.
- That `Left` marks the active transaction rollback-only:
  - the handler transaction (`TransactionHandlerMiddleware.cs:76-80`);
  - a joined message transaction, through its owner.
- With no active transaction, the `Left` still fails the message, but nothing is rolled
  back. The guard is a dev/test tool, documented as such.

**Transactions, nesting, retry and denial outcomes:**

| Situation | Where it happens | Outcome |
|---|---|---|
| Snapshot resolution fails | Message stage 300 | `Left`. No transaction opened and no inbox row written. Redelivery re-processes. |
| Requirement denied | Handler stage 200: **inside** the message transaction and message inbox when the message boundary opened one (commands default `Required`); outside the handler transaction and inbox | `Left(PermissionDeniedException)` → the message transaction (if any) rolls back, including the message inbox registration. Not retried, because only transient failures are retried (`TransactionRetryMessageProcessingMiddleware.cs:95-106`). |
| Denial in a nested, joined message | Nested handler stage 200 | `Left` propagates to the outer handler. If the outer handler returns it, the shared transaction rolls back. |
| Transient failure → retry | Attempts re-run stages above 400 | Reuses the same snapshot (the feature is inherited by the attempt's child context). Each attempt gets fresh trackers. |
| Guard violation | Inside the handler transaction | Rollback of the active transaction(s), as above |
| Snapshot older than `AccessSnapshotMaxAge` when read | Any read inside the message | `Left(AccessResolutionException(SnapshotExpired))`, **never** re-resolved inside a transaction. Not transient, so not retried. Redelivery re-processes with a fresh snapshot. |

Verification includes the Invoice handlers with the message transaction **enabled**
(`AddTransactionalMessaging` with EF, SQLite). It asserts:
- exactly one provider call per message processing, including across a transient retry
  and a nested command;
- a denial rolls back the message transaction and its inbox row;
- the guard rolls back an unchecked sibling handler even when another sibling consulted
  the same permission.

### 2a. Foundation execution-state seam (package graph)

`NEvo.Authorization` never references messaging. `IAuthorizer` depends on a
foundation-owned seam:

- `IAuthorizationExecutionState`: the current operation's pinned identity, the shared
  `AccessSnapshotMemo`, and a `RecordAccessUse(PermissionId)` sink.
- `IAuthorizationExecutionStateProvider.Current`: chooses the state.

| Implementation | Package | Used when |
|---|---|---|
| `ScopedExecutionStateProvider` (default, `TryAddScoped`) | Authorization | No message context: an HTTP request, a background identity scope, or tests. One memo per DI scope, resolved **lazily** at the first `IAuthorizer` call. Recording is a no-op. |
| `MessageExecutionStateProvider` (replaces the default) | Messaging.Authorization | It reads `AuthorizationFeature` (identity, memo) and the top `HandlerAccessTracking` through `IMessageContextAccessor`. When there is no current message context, it falls back to the scoped provider. |

Outside messaging, the caller decides where the lazy provider call happens. The usage
guide recommends resolving access before opening a database transaction.

### 3. Snapshot lifetime (L1, DEC-09)

- `AccessSnapshotMemo` is a thread-safe, reference-type holder. It resolves once and
  shares the task among concurrent readers (parallel handlers).
- It lives in `AuthorizationFeature`. Child contexts copy the feature reference
  (`MessageContext.cs:33-38`), so retries, in-process events and nested messages share
  **only identity and memo**. Tracking is never shared (§2).
- **Within a message processing,** the memo is filled once at stage 300 and never
  refreshed. If the snapshot exceeds `AccessSnapshotMaxAge` (default 5 minutes) while the
  processing is still running, every further read fails closed with `SnapshotExpired`.
- **Outside messaging,** the memo is filled lazily once per DI scope. A read after the
  maximum age re-resolves, because no NEvo-owned transaction is involved there.
- An inbox redelivery is a new processing with a new feature.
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

- **One predicate for every path.** For permission p and resource T:

  ```
  P(x) = OR over applicable grants g of p:
             ( AND over declared dimensions d of p: g[d] = Unrestricted ? true : g[d].Values ∋ binding(T,d)(x) )
             AND ( AND over kind-2 conditions of (p, T): c(x, ctx) )
  no applicable grants → false
  ```

  For an **unscoped** p, the dimension part is empty (true). `P(x)` is then
  `anyGrant AND kind-2 conditions`, so **conditions still apply per resource**.
- **`Filter(IQueryable<T>)`** applies `Where(P)`. It throws
  `AuthorizationConfigurationException` in two cases:
  - a declared dimension has no binding for T;
  - kind-3 conditions exist for (p, T).

  The result is always restricted or empty, never unrestricted, unless explicit
  `Unrestricted` grants exist and no conditions narrow them.
- **`IsAllowed(T)`** evaluates the compiled `P`. It throws when kind-3 conditions exist
  for (p, T), because they need async. Null member values are never contained, which
  matches SQL `IN` with NULL.
- **`EnsureAsync(T)`** evaluates `P`, then every kind-3 condition for (p, T). Any false
  result gives `Left(PermissionDeniedException)`.
- **Message-level checks always use `EnsureAsync`** (§2). Kind-3 conditions on message
  types are therefore supported, and a false kind-2 or kind-3 condition denies both on the
  message path and through `Filter`/`Ensure`.
- **Verification:** for kind-2 and kind-3 conditions on scoped and unscoped permissions, a
  false condition denies on the message path, through `EnsureAsync`, and (kind-2) yields
  no rows through `Filter`.
- **Read by id:** `access.Filter(db.Invoices).SingleOrDefaultAsync(x => x.Id == id)`. A
  missing row and an inaccessible row are indistinguishable. In both cases the handler
  returns `Left(new XxxNotFoundException(...))`, where the exception derives from the BCL
  `KeyNotFoundException`. It maps to **404** (§6), so there is no existence leak (N6
  default). Only an explicit authorization failure (a missing grant, or a failed
  destination `Ensure`) yields 403.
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
- `NEvo.Messaging.Web` maps the result on every endpoint (command, query and `/dispatch`).
  It matches on BCL base types only, so it has no authorization reference:

  | `Left` type | Status |
  |---|---|
  | `UnauthorizedAccessException` (including `PermissionDeniedException`, `IdentityUnavailableException`, `DelegationRejectedException`) | 403 |
  | `KeyNotFoundException` (including application not-found exceptions; an absent row and an inaccessible row look alike) | 404 |
  | anything else | 500 |

  This is a behaviour change. An application `KeyNotFoundException` that was not meant as
  "not found" now becomes 404. This is documented in the `NEvo.Messaging.Web` package
  doc.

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
- **Subjects in IAM.** Every assignment, direct grant, audit entry, bootstrap record and
  lookup uses the principal key `(SubjectKind, SubjectId)` (§1a). Commands and queries take
  a typed `SubjectRef(kind, id)`. Configuration uses the canonical `kind:id` string.
  `IamAccessProvider` looks up by both columns. Verification: `user:x` and `service:x`
  receive independent assignments and snapshots.
- **Assignment writes.** Each write is validated against the catalog: the permission
  exists; dimensions are declared (DEC-04); restrictions are subsets of the assignment
  scope (DEC-03).
- **Anti-escalation.** The actor needs `iam.access.manage`, and **can only grant what they
  hold**. Every resulting effective grant must be covered by one of the actor's own
  effective grants (per dimension, a subset or `Unrestricted`). Role edits use the same
  rule for every existing assignee.
- **Bootstrap: durable, one-time, safe across concurrent hosts.**
  - **State.** The table `iam.BootstrapRuns` has primary key `Nonce`, plus `CompletedAt`,
    `Subject` and `AuditEntryId`. A completed run is a row. The current role assignments
    are **not** consulted.
  - **Trigger.** On startup, the hosted bootstrap service reads two settings:
    - `Iam:Bootstrap:AdministratorSubject` (a `kind:id` value);
    - `Iam:Bootstrap:Nonce` (default `initial`).

    If both are set and no `BootstrapRuns` row with that nonce exists, the service runs
    **one transaction**: insert the `BootstrapRuns(nonce)` row, assign the system role
    `iam-administrator` to the subject, and write the audit entry.
  - **Concurrency.** Two hosts racing both try to insert the same primary key. The loser
    gets a unique-key violation, rolls back its whole transaction (no assignment, no
    audit), and treats bootstrap as completed. Exactly one assignment and one audit entry
    exist.
  - **Restart after revocation.** If an administrator revokes the bootstrapped
    assignment, a restart finds the `initial` row and does nothing. The administrator is
    **not** restored. A warning is logged while the setting remains configured.
  - **Recovery** (all administrators lost). The operator sets a **new**
    `Iam:Bootstrap:Nonce` value (and the subject) and restarts. Exactly one new run
    happens and is audited as recovery. Reusing a nonce has no effect. Recovery requires
    configuration access to the host, which is the trust anchor.
  - Bootstrap never creates users or passwords.
  - **Verification:**
    - first start assigns;
    - revoke, then restart, does not re-assign;
    - a new nonce re-assigns once;
    - two hosts started concurrently against one database (SQLite file, two service
      providers) produce exactly one assignment and one audit entry.
- **Identity** (`NEvo.Iam.Identity`):
  - Enabled flows: authorization code with mandatory PKCE, client credentials, and refresh
    token. Password and implicit flows are not enabled.
  - Signing and encryption keys:
    - **outside Development:** configured certificates are required, otherwise startup
      fails;
    - **in Development:** development certificates.
  - Access tokens carry `sub`, `principal_kind` (`user` or `service`), `name` (users only),
    `client_id`, `scope`, `aud`, `iss` and `exp`, and **no** roles or permissions. For
    client credentials, `sub` = `client_id` and `principal_kind` = `service` (§1a).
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
| Provider failure or unavailable, subject unsupported | `Left(AccessResolutionException)` at message stage 300, before any transaction (not memoized, never allow) | 500 |
| Snapshot older than `AccessSnapshotMaxAge` during a message | `Left(AccessResolutionException(SnapshotExpired))`, not retried | 500 |
| Absent row, or row inaccessible through `Filter` | Application `Left(KeyNotFoundException-derived)` | 404 |
| Inbound `nevo-auth-*` header with authorization installed | `Left(DelegationRejectedException)` before processing | 403 |
| Missing binding, `Filter` on a point-only permission, unregistered permission used | **throws** `AuthorizationConfigurationException` (programmer error, per coding conventions) | 500 |
| Registry duplicates or invalid ids, an attribute referencing an unregistered permission, local-RBAC diagnostics in strict mode | Startup failure (options validation on start) | n/a |
| Guard violation | `Left(ScopedAccessNotEnforcedException)`, which rolls back the handler transaction and a joined message transaction | 500 |
| Cancellation | `OperationCanceledException` propagates unwrapped as `Left` (consistent with `TransactionExceptions.cs:12`) and is not memoized | n/a |

**Transactions.**
- **In messaging,** identity and snapshot resolution happen once, at message stage 300,
  **outside** message retry, the message transaction and the message inbox. No provider
  call happens inside a NEvo transaction (§2).
- Requirement enforcement (handler stage 200) runs **outside** the handler transaction and
  inbox, but **inside** the message transaction and inbox when the message boundary opened
  one.
  - A denial returns `Left`, which rolls back the message transaction including its inbox
    registration. A later redelivery with a granted identity can therefore still process
    the message.
  - A denial is not transient, so it is not retried.
- The full nesting, retry and denial table is in §2.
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
| IAM management | AC8: anti-escalation, audit, distinct `user:x` / `service:x` subjects |
| Bootstrap | AC8: first start, restart after revocation (no re-assign), new-nonce recovery, concurrent hosts (one assignment, one audit) |
| Messaging.Web | AC9: 403 and 404 mapping on `/dispatch`, command and query endpoints (absent row and inaccessible row both give 404) |
| Pipeline placement | One provider call per processing with the message transaction enabled, across retry and nested commands. A denial rolls back the message transaction and inbox. |
| Conditions | A false kind-2 or kind-3 condition denies on the message path, on `EnsureAsync`, and (kind-2) on `Filter`, for scoped and unscoped permissions |
| HTTP kind resolution | §1a rules, including RFC 9068 client-credentials tokens |
| Identity setup | AC10: flows enabled and disabled, key requirement outside Development, token claim content |
| Package-reference check | AC11: test or CI script over csproj references |
| Guard | Rollback on a missing access call. An unchecked sibling handler is rolled back even when another sibling, a nested message or a previous retry attempt consulted the same permission. |
| Cancellation and provider failure | AC3 |
