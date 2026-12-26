---
id: spec.authorization-foundation-composable-identity-and-access-management-iam
type: change
title: "Authorization Foundation & Composable Identity and Access Management (IAM)"
status: draft
change: authorization-foundation-composable-identity-and-access-management-iam
---

# Authorization Foundation & Composable Identity and Access Management (IAM)

## Context

NEvo's authorization surface today is three pre-alpha packages: `NEvo.Authorization`,
`NEvo.Web.Authorization` and `NEvo.Messaging.Authorization`. They are roughly 650 lines of
code in total (impact scan below). They model typed `Role<T>`/`Permission<T>` with an
`AuthDataScope`. Permissions come from roles through hand-written `IPermissionMapper<T>`
classes. `[AllowPermission(name, validatorType)]` is checked in the messaging pipeline.
There is no permission registry, no resource or collection enforcement, no tenant concept
and no reusable IAM. The only identity server is the `NEvo.ExampleApp.Identity.Api`
example (OpenIddict 5.6.0 + ASP.NET Core Identity, password flow, ephemeral keys,
hardcoded roles).

Two owner-supplied design inputs belong to this Specification:

- `nevo-iam-design-context.md`: design context and decision ledger. It covers product
  intent, vocabulary, alternatives, preferred directions and open topics.
- `nevo-iam-developer-experience.md`: developer-experience workbook. It has candidate
  consumer APIs and the Invoice scenarios.

Both are **design input, not approved contracts**. Their "Established" items are carried
into the requirements below. Their "Preferred" items are draft requirements or directions
for the solution step. Their "Open" items are listed as open questions.

## Goal

Redesign NEvo's authorization foundation. On top of it, build a composable IAM that
serves applications from small standalone services to multi-tenant SaaS and
single-company organization structures. NEvo.Iam is an extensible framework with a built-in
RBAC implementation, not a closed implementation of one access model. Authentication,
access management, access resolution and enforcement stay separate concerns. Business
code depends only on a typed, provider-independent authorization model.

The whole IAM evolution path (levels 1–6 in the design context §13) is designed at the
architecture level. **This Specification delivers implementation for levels 1–3**
(owner decision, 2026-12-21):

1. Simple tenantless app: local definitions and a local access source, with no IAM
   infrastructure.
2. Scoped app: typed permissions, message/handler/direct checks, resource point checks
   and collection (query) filtering.
3. Embedded IAM: reusable IAM modules for permission catalog, role management and access
   management, with ASP.NET Core Identity + OpenIddict integration. They are composed
   into a host in-process and resolve access locally.

Levels 4–6 (standalone host, remote access with cache, tenancy/SaaS, federation,
provisioning, platform features) must be *designed for* in the architecture. Their
extension points and contracts must not be precluded. They are delivered by later
Specifications.

## Non-goals

- Building level 4–6 capabilities. This covers the standalone IAM host and container
  image, the remote access provider and cache, distributed projections, tenant
  management, per-tenant federation, external IdP brokering (Entra ID, Keycloak), SCIM,
  group mapping, delegated administration, quotas, entitlements and billing. These are
  architecture-level only (see Goal).
- Client SDKs for non-.NET languages. Only language-neutral contracts are in scope.
- Implementing OAuth/OIDC protocol or cryptographic primitives ourselves.
- A built-in relationship (OpenFGA-like) or policy-language (Cedar/OPA-like) engine.
  At most, an extension point that does not preclude adapters later.
- A management UI. Management APIs are in scope as part of embedded IAM. A UI is not
  committed (see open question N7).
- Backward compatibility with the current authorization API (owner decision: there are
  no external consumers, so break freely, with no shims and no deprecation period).
- Fixing non-authorization known issues (event store stub, orchestration persistence,
  `NEvo.Web` GET body, and so on).

## Constraints

- **Opt-in modularity** (architecture overview). A simple app must not need IAM, a
  database for access, Redis, a broker, tenancy, quotas or billing to authorize a
  request. The framework never depends on IAM. IAM depends on the framework.
- **Package boundaries**. Dependencies flow downward only. `NEvo.Core` stays
  independent. Core authorization stays independent of EF and ASP.NET Core. Persistence
  and web integration are optional adapters.
- **IAM lives in this repository as new `src` packages** (owner decision; working name
  `NEvo.Iam.*`). The exact package split and names are decided in the solution and
  decisions steps. Adding external NuGet dependencies to `src` (OpenIddict, ASP.NET Core
  Identity EF stores) is a dependency change that needs explicit owner approval at the
  decisions step.
- **Owner approval boundaries** (`.nevo/agent-instructions.md`) apply to public API
  shape, dependency direction, transaction semantics, message-processing behaviour and
  new packages.
- **Conventions**. Use `Either<Exception, T>` functional errors, async-first with
  `CancellationToken`, .NET 10, and central package management (`Directory.Packages.props`).
- **Use .NET-native identity infrastructure**. Use OpenIddict + ASP.NET Core Identity.
  OpenIddict is upgraded from 5.6.0 to the latest stable major (DEC-13). `IdentityRole` must not
  be the domain role model.
- **Built on NEvo**. IAM uses NEvo messaging, persistence, transactions and
  authorization itself. IAM authorizes its own management operations through a local
  provider, never by calling its own HTTP API.
- Illustrative APIs in the design inputs are not binding. The solution must compile
  representative examples and explain any material deviation from the workbook.

## Requirements

Status: **Confirmed** means stated as established in the design inputs or confirmed by
the owner in this step. **Draft** means a preferred direction that the solution step
must validate.

### Security invariants (Confirmed, non-negotiable)

- R-S1 **Default deny.** No grant means denied. An unavailable provider, a cache miss,
  malformed data or an unsupported filter never becomes "allow" or an unrestricted query.
- R-S2 **No permission-name confusion.** A scope match never authorizes a different
  permission. Enforcement always matches the permission identifier.
- R-S3 **Trusted context provenance.** No untrusted input can manufacture identity,
  roles, grants or tenant. This covers message headers, envelope DTOs and
  request-selected tenant. Internal and background messages carry explicit, trusted
  subject/actor semantics. Stale access must not be replayed indefinitely from
  serialized context.
- R-S4 **No implicit wildcard.** An absent, empty or malformed scope never means
  "everything". Unrestricted access, if supported, is an explicit grant form.
- R-S5 **Correlated scope dimensions.** Within one grant the dimensions are ANDed. Across
  grants they are ORed. `(A,X) ∪ (B,Y)` never grants `(A,Y)`.
- R-S6 **Tenant isolation is independent of ordinary grants** (architecture-level for
  this delivery). A broad grant never crosses a tenant boundary. The level 1–3 design
  must leave room for this without needing a dummy tenant in tenantless apps.
- R-S7 Newly discovered or catalogued permissions are **never auto-granted**. Updating a
  role archetype must not silently escalate existing assignments. An upgrade of the
  `iam-administrator` system role needs the host operator's approval of that exact version
  (DEC-26).
- R-S8 Secure IAM bootstrap: no default credentials, a controlled first-administrator
  process, and no self-escalation through management operations.
- R-S9 Standard flows only. Authorization code + PKCE and client credentials. Password
  grant is not a production default. Use durable signing/encryption keys outside
  development.

### Security defect fixes (Confirmed, first slice of this Specification)

Owner decision: fix both confirmed defects as the **first Task**, before the redesign
lands, with regression tests.

- R-D1 `ValidatePermissionMiddleware` must require the user's permission name to equal
  `AllowPermissionAttribute.PermissionName` before it consults the scope validator.
- R-D2 `UserContextMiddleware` must not restore user context from the client-controllable
  `user-context` header. Today it is read *before* the providers, and
  `MapMessagesEndpoints` `/dispatch` copies every envelope header into the context.
- Update `docs/project/known-issues.md` and `docs/usage/authorization.md` accordingly.

### Framework foundation: levels 1–2 (Confirmed scope; API shape Draft)

- R-F1 **Permission definitions.** Stable, language-neutral string identifiers with
  metadata (display name, group, declared scope kinds). Unscoped permissions are as easy
  to declare as scoped ones. One authoritative declaration source, with no hand-kept
  duplicate metadata. The representation (constants, typed descriptors, permission
  types or a hybrid) is chosen at the solution step.
- R-F2 **Local permission registry.** Explicit registration and/or controlled
  (opt-in, assembly-bounded) discovery. Never scan every loaded assembly. Duplicate IDs
  and incompatible scope declarations fail at startup.
- R-F3 **Separation of concerns.** Authentication, trusted execution context, access
  resolution and enforcement are separate abstractions. Access resolution is pluggable:
  at minimum claims/local configuration and local RBAC (role → permission mapping) in
  this delivery. The abstraction must admit a remote provider later without changing
  business code (R-X1).
- R-F4 **Role-to-permission mapping is separate from scope-to-resource binding.** Mapping
  is only needed where roles are expanded locally. Binding stays available to business
  modules. The current dual-purpose `IPermissionMapper<T>` is replaced or split, not
  required per permission.
- R-F5 **Message and handler authorization.** Declare required permissions on messages
  and handler methods. Message-level and handler-level requirements compose as AND, and
  any OR semantics are explicit (architecture.md §2: attributes are AND-only, and any OR is written
  explicitly in handler code). A presence check is not a substitute for a resource
  check on scoped operations. Placement relative to retry, transaction, inbox and event
  sourcing is defined.
- R-F6 **Direct-code authorization.** Checks are available outside messaging through an
  explicitly available, correctly scoped authorization context (DI). They do not use
  global state, a service locator or `HttpContext` inside query composition.
- R-F7 **Typed access object (Draft).** Resolve access once (async) and reuse it for point
  checks, collection filtering and scope inspection, with equivalent semantics for point
  and collection checks.
- R-F8 **Collection filtering.** Restrictions apply before materialization, pagination,
  counts and aggregation, and translate into provider queries. A provider or binding
  that cannot produce a safe filter fails explicitly (R-S1). Core stays EF-independent.
  EF integration is an optional adapter.
- R-F9 **Resource operations.** Read-by-id restricts the lookup itself and does not leak
  existence. Create checks the proposed target scope. Update checks the existing
  resource and the destination when scope-bearing fields change. Delete requires delete
  access, not read access. Custom rules (approval limit, ownership) are supported
  without encoding domain invariants in IAM.
- R-F10 **Declarative scope binding (Draft).** Common cases (for example `CompanyId`) are
  declared once and produce both a point check and a query predicate. Custom
  code remains possible for richer rules.
- R-F11 **Denial surfaces correctly over HTTP.** A permission denial maps to 403 on every
  `NEvo.Messaging.Web` endpoint, including `/dispatch`, which today returns 500 for every
  `Left`. Whether an inaccessible resource returns 404 or 403 is defined.
- R-F12 **The identity abstraction stays identity-only** (`ICurrentIdentity` replaces
  `ICurrentUser`, DEC-12). The identity abstraction stays separate
  from authorization state. Its exact shape may change (compatibility is not required),
  but event-sourcing decision-method parameter injection must keep a supported way to
  obtain the current identity.

### Embedded IAM: level 3 (Confirmed scope; module boundaries Draft)

- R-I1 **Permission Catalog.** A durable IAM view of registered definitions, synchronized
  in-process from the local registry when embedded. Idempotent and versioned. An offline
  or removed module never deletes catalog entries. Rename, deprecation and removal
  semantics are defined.
- R-I2 **Role management.** IAM system roles, application-provided role archetypes and
  administrator-created roles, with defined update semantics (R-S7). Roles are optional
  bundles. Authorization never requires roles.
- R-I3 **Access management.** Assignments of subject → role or direct grant, with scope
  restrictions. Effective access is normalized, with provenance. The composition
  semantics are open (B2). Concurrent changes to a role and to its assignments cannot
  bypass anti-escalation: a conflict fails closed (DEC-25).
- R-I4 **Local access provider.** Embedded IAM resolves effective access in-process
  through the same provider abstraction as R-F3. Business handlers are unchanged between
  the local-RBAC and embedded-IAM configurations.
- R-I5 **Identity integration.** Reusable ASP.NET Core Identity + OpenIddict composition
  (accounts, token issuance with standard flows, R-S9). JWTs carry identity and protocol
  claims, not an unbounded permission graph. OAuth scope is not a data scope.
- R-I6 **Composable registration.** One host composes IAM modules (for example
  `AddNevoIam(...)`/`MapNevoIam()`, illustrative only). Modules declare real
  dependencies and do not pretend to be independently registrable. Security-critical
  pieces (audit of access changes, account protections) cannot be accidentally omitted.
- R-I7 **Management authorization and audit.** IAM management operations are authorized
  with NEvo authorization. Changes to access, identity and configuration are audited
  without exposing credentials.
- R-I8 **Persistence.** Uses existing NEvo persistence and transaction capabilities, with
  migrations for the IAM store. `IamDbContext` uses a provider chosen by the host, and the
  host generates the migrations; no provider-specific migrations ship (package-boundaries
  rule). No Redis or broker is required.
- R-I9 **Reference example.** ExampleApp is reworked so that the same Invoice-style module
  (or equivalent) runs unchanged under local permissions, local RBAC and embedded IAM.
  The current Identity/ServiceA/Documents examples are migrated or replaced.

### Architecture-level requirements for levels 4–6 (Confirmed: design only)

- R-X1 The design shows how a remote access provider (with optional cache) plugs in
  without business-code changes. It defines a language-neutral effective-access contract
  draft (no CLR type names) and the cache-key, failure and revocation trade-offs.
- R-X2 It shows how a generic trusted execution context, extended by tenancy, organization
  or application packages, integrates with identity establishment, persistence, messaging,
  jobs and cache keys, independently of ordinary grants (R-S6, DEC-24).
- R-X3 It covers standalone IAM as a composition of the same modules (no second
  implementation), manifest-based catalog provisioning, and the federation and
  provisioning direction (verified issuer+subject linking, never email matching).
- R-X4 **Extension requirements for later Specifications** (owner decision f077bc80). This
  delivery documents them and does not prevent them; it does not build them. Extensions
  must be composable, not mutually exclusive:
  - generic authorization dimensions, with no assumptions about tenants, companies,
    departments or projects;
  - extensible assignment sources: membership, organizational position, external systems;
  - extensible effective access computation, including hierarchical and inherited access,
    with anti-escalation on the complete resulting effective access;
  - extensible management policies: which principals, roles, scopes and assignments an
    administrator may inspect or modify;
  - several access sources composed without replacing the IAM implementation;
  - extension points for more IAM modules, persistence contributions and management
    capabilities;
  - a role identity and partitioning model for tenant-specific and other independently
    managed role namespaces;
  - scalable representations of large scope sets and hierarchical access.

  Execution identity, trusted execution context, assignment source, permission scope and
  isolation boundary stay distinct concepts. A small application must not pay for them.

## Open questions

### Blocking questions: decided

All blocking questions were decided by the owner on 2026-12-21. See `decisions.md`.

| Question | Decision |
|---|---|
| B1 Permission representation | DEC-02 |
| B2 Grant and scope algebra | DEC-03, DEC-04, DEC-05 |
| B3 Forgotten-filter enforcement | DEC-07 |
| B4 Trusted context across hops | DEC-08, DEC-09 |
| B5 Grants vs decisions | DEC-06 |
| B6 Package boundaries and dependencies | DEC-10, DEC-13 |
| B7 Role archetypes | DEC-11 |

### Non-blocking: implementation detail or later Specification

- N1 Catalog export format (YAML/JSON) and CLI. Manifest provisioning is a level-4 concern.
- N2 Scope value discovery (display names, selectable values) for administration.
  Embedded IAM may start with static or configured values.
- N3 Cache backend, revocation freshness bounds and the outage policy for remote access
  (level 4).
- N4 Federation and provisioning sequencing: JIT, invitations, group mapping, SCIM
  (level 5+).
- N5 Tenant context abstraction details: dedicated vs a generalized isolation context.
  **Decided** (DEC-24): a generic trusted execution context, with tenancy as an extension
  (architecture.md §8a, design only).
- N6 404 vs 403 for inaccessible resources. **Decided default** (architecture.md §5): a
  filtered lookup that finds nothing returns a `ResourceNotFoundException`-derived `Left`,
  which maps to 404 (architecture.md §6). Other errors, including `KeyNotFoundException`,
  stay 500. A `PermissionDeniedException` maps to 403.
- N7 Whether a minimal management UI ships with the reference example.
- N8 Source generation for permission discovery (a later enhancement).

## Affected Areas

Impact scan at `ecb2b261`. All three authorization packages are pre-alpha. The owner
approved breaking them without compatibility measures.

| Area | Current behaviour / finding | Impact |
|---|---|---|
| `src/NEvo.Authorization` | `AuthDataScope`, `Role<T>`, `Permission<T>(Name, DataScope)`, `IPermissionProvider<T>` (roles → permissions), `IPermissionMapper<T>`, `IRoleProvider<T>`, `IUserProvider<TUser,TId>`, `User<T>`. `PermissionExtensions.Wildcard = "*"` makes a `"*"` scope value match anything. | Redesigned or replaced (R-F1–F4). The string wildcard conflicts with R-S4. |
| `src/NEvo.Messaging.Authorization` | `ValidatePermissionMiddleware` never compares `PermissionName` (**defect R-D1**). It creates validators via `ActivatorUtilities` per check. The validator-type check is commented out. `UserContextMiddleware` deserializes the `user-context` header *before* providers, with no trust check (**defect R-D2**). `UserContext` holds roles and `[JsonIgnore]` permissions. | Defect fixes first, then redesign (R-F5, B4). |
| `src/NEvo.Web.Authorization` | `ClaimRoleProvider<T>` deserializes each `role` claim as JSON `Role<T>` (scopes in the token, which leads to token growth). `AddClaimsAuthorization` does not register `IHttpContextAccessor`. | Becomes the claims/local access source (R-F3). The JWT content policy is set by R-I5. |
| `src/NEvo.Messaging.Web` | `/dispatch` copies all envelope headers into the context and maps every `Left` to 500. Command/query endpoints map `UnauthorizedAccessException` to 403. | Header trust (R-S3, R-D2) and 403 mapping (R-F11). The message-processing behaviour change needs owner approval. |
| `src/NEvo.Messaging` stages | Message `Authorization`=300 runs outside `TransactionRetry`/`Transaction`/`Inbox`. Handler `Authorization`=200 runs before the handler transaction and inbox. | Placement must be re-validated for access resolution and resource checks (R-F5, B4). |
| Outbox / inbox | Outbox envelopes persist headers (JSON round-trip). Background and redelivered messages have no `HttpContext`, so providers return no user. | Background identity and stale-grant replay (R-S3, B4). |
| `src/NEvo.Ddd.EventSourcing` | No project reference to authorization. It resolves `ICurrentUser<TId,TUser>` reflectively as a decision-method parameter (`AggregateDeciderExtractor`). Tests reference `NEvo.Messaging.Authorization`. | R-F12. Tests are updated. |
| `src/NEvo.EntityFramework` | No query-filter or tenant support found. | An optional EF adapter for R-F8, plus IAM persistence (R-I8). |
| New `src/NEvo.Iam.*` | Does not exist. | New packages and external dependencies (B6), which need owner approval. |
| `examples/ExampleApp` | Identity.Api: OpenIddict 5.6.0, `AllowPasswordFlow`, ephemeral keys, `IdentityModelEventSource.ShowPII = true`, hardcoded roles. ServiceA: `SayHelloPermissionMapper` emits `Permission<SayDataScope>` from `RoleDataScope`. Documents: approver mapper. ServiceB `/dispatch` is unauthenticated. | Reworked or replaced by the reference example (R-I9, R-S9). |
| Tests | `tests/NEvo.Messaging.Authorization.Tests` (ValidatePermission, CurrentUser, stage ordering), `tests/NEvo.Web.Authorization.Tests`, `tests/NEvo.Ddd.EventSourcing.Tests` (permission composition characterization). | Rewritten with the new model. Defect regression tests are added. |
| Docs | `docs/usage/authorization.md`, `docs/reference/packages/NEvo.{Authorization,Messaging.Authorization,Web.Authorization}.md`, `docs/development/{message-context,extension-points,package-boundaries}.md`, `docs/project/known-issues.md`, `docs/usage/{choosing-packages,example-app-walkthrough}.md`. | Updated, with new IAM docs added. No migration guide is required (no consumers). |

**Breaking-change risks** (accepted by the owner, listed so they are deliberate):
- Every public type in the three authorization packages may change or disappear.
- Header-based user context restoration is removed. Any cross-service flow that relied
  on it needs the B4 mechanism.
- The status code changes from 500 to 403 on `/dispatch`. The new `ResourceNotFoundException` (an
  intentional not-found result) maps to 404 on every `NEvo.Messaging.Web` endpoint.
- `ICurrentUser<TId,TUser>` may change shape, which affects event-sourcing parameter
  injection and its tests.

**Architectural concerns to flag for the solution step** (not designed here):
- Authorization currently runs before retry and transaction. Resource checks inside
  handlers run inside the transaction, so time-of-check/time-of-use for scope-changing
  updates needs a defined guarantee.
- Moving OpenIddict and Identity into `src` adds heavy external dependencies. They must
  stay isolated from the foundation packages (opt-in modularity).

## Acceptance Criteria & Verification

Status: Confirmed unless marked Draft. Verification uses automated tests (`dotnet build`,
`dotnet test`) plus a runnable reference example.

- AC1 (R-D1) A user holding permission `X` with a matching scope is **denied** an
  operation requiring `Y`. A regression test exists.
- AC2 (R-D2, R-S3) A `user-context` (or any other) header supplied by a client through
  `/dispatch` or a message envelope cannot establish identity, roles or grants. A
  regression test exists.
- AC3 (R-S1) Unavailable provider, missing grants and unsupported filter each yield a
  denial or an explicit failure, never allow or unrestricted rows. Tests cover each.
- AC4 (R-S4, R-S5) Tests cover empty and absent scope (no access), explicit unrestricted
  grants (if supported), and the correlated-dimension case `(A,X) ∪ (B,Y)` ⇏ `(A,Y)`.
- AC5 (R-F5–F9) The Invoice scenario (accountant: read A,B; create/update A; approve B;
  no delete) is verified for message-level, handler-level and direct checks, filtered
  list (before paging and count), read-by-id without existence leak, create target
  check, update with a destination-scope change, delete and a custom approval-limit
  rule. Point and collection checks agree.
- AC6 (R-F3, R-I4) The same business handlers run unchanged under (a) claims/local
  permissions, (b) local RBAC and (c) embedded IAM. Only composition differs.
- AC7 (R-F2, R-I1, R-S7) Duplicate permission IDs fail at startup. Catalog sync is
  idempotent, never deletes entries for an absent module and never auto-grants. Hosts that
  start together all start, and each change is made and audited once (DEC-27).
- AC8 (R-I2, R-I3, R-I7, R-S8) Role and assignment management is authorized and audited.
  The bootstrap creates no default credentials, and an administrator cannot escalate
  beyond their own authority. That includes the ways around it: a client can send users only
  to redirect URIs the host trusts (DEC-32), and resetting an account to take it over is
  limited to accounts with no more access than the administrator's (DEC-33). Outside
  Development a user has management access only with MFA, from the moment it is granted (DEC-31).
- AC9 (R-F11) A permission denial returns 403 on command, query and `/dispatch`
  endpoints.
- AC10 (R-I5, R-S9) The reference identity setup uses authorization code + PKCE and/or
  client credentials, with non-ephemeral keys outside development. Tokens contain no
  permission graph.
- AC11 (Constraints) Package-boundary checks hold: foundation packages do not reference
  EF, ASP.NET Core (except web adapters) or `NEvo.Iam.*`. A level-1 app runs with no IAM,
  database-for-access, Redis or broker.
- AC12 (R-X1–X4) The architecture document covers levels 4–6: the remote access contract
  draft (language-neutral), the trusted execution context with tenant isolation as an
  extension, the extension direction (R-X4) and standalone composition. The
  owner approves it at the decisions step.
- AC13 Documentation and known-issues are updated. The two resolved known-issue entries
  are removed or marked resolved.
