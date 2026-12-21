# Solution options

Scope reminder (overview, owner decisions 2026-12-21): this delivery builds levels 1–3
(the framework foundation plus embedded IAM). Levels 4–6 are designed only. Compatibility
with the current authorization API is not required. The two security defects (R-D1,
R-D2) are fixed first, and that fix does not depend on which model is chosen.

The document has two layers:

1. **Primary model** (M1–M3). This is the core mechanism by which the framework
   represents access and enforces it. It is the architecture-gate decision.
2. **Sub-decisions** (open questions B1–B7 from the overview). These are independent axes
   evaluated *under* the recommended primary model. Each one has its own options and
   recommendation, so the owner can accept or override them individually.

Evidence markers: **[fact]** means observed in the repository or a referenced package.
**[hyp]** means an inference to verify during api-and-design.

## Existing solutions & framework constraints

### What NEvo already provides

- **Message-context features are the only state that crosses NEvo's internal DI scopes.**
  - **[fact]** `TransactionRetryMessageProcessingMiddleware.cs:61`,
    `TransactionMessageProcessingMiddleware.cs:125` and `TransactionHandlerMiddleware.cs:128`
    each call `context.ServiceProvider.CreateAsyncScope()`. Scoped DI state created at the
    `Authorization` stage (300 / handler 200) is therefore **not** the same instance inside
    the transaction or handler scope.
  - **[fact]** `IMessageContext.GetFeature<T>() where T : new()` features are copied into
    child contexts (`MessageContext.cs:36`) unless they implement
    `INonInheritableMessageContextFeature`.
  - Consequence: whichever model is chosen, the per-operation access state must live as a
    context feature (or be re-derived from one). It cannot be plain scoped DI. The existing
    `CurrentUser` adapter (`CurrentUser.cs`) already follows this pattern, reading the
    feature through `IMessageContextAccessor`.
- **[fact]** Headers are the only data that crosses processes and storage.
  `EntityFrameworkMessageOutbox.cs:86` serializes `message.Headers`. `MapMessagesEndpoints`
  copies the envelope headers in (`RoutesExtensions.cs:30-35`). Features are not serialized.
  So identity propagation is a header-trust problem (B4).
- **[fact]** Event sourcing resolves decision-method parameters from the scope's
  `IServiceProvider` (`DecisionMethodParameterResolver.cs:25`). Any new
  "authorization context" service can be injected there the same way `ICurrentUser` is.
- **[fact]** `IPermissionMapper<T>` mixes role expansion and scope typing
  (`IPermissionProvider.cs`). `IDataScopeMessageValidator` is the only scope-check
  mechanism and covers message payloads only. Nothing exists for resources or
  collections.

### .NET BCL and language

- **Predicate composition needs no library.** `System.Linq.Expressions` (`Expression.OrElse` /
  `AndAlso` plus a parameter-rebinding `ExpressionVisitor`) can turn grants into an
  `Expression<Func<T,bool>>`. `Filter(IQueryable<T>)` therefore needs **no EF dependency**
  in the core package. **[fact]** for the BCL APIs. **[hyp]** that EF Core translates the
  composed `Contains`/`OrElse` trees with nested navigations; verify with SQLite tests.
- **Generic attributes are available.** The repo builds `net10.0`, with C# 11+ as the
  default language version. `[RequirePermission<TPermission>]` compiles. **[fact]**
- **Attribute arguments must be compile-time constants.** A `static readonly`
  descriptor object cannot be an attribute argument. **[fact]**
- **C# cannot partially infer generic arguments.** `GetAccessAsync<ReadInvoices>()` cannot
  return `Access<InvoiceScope>` unless `TScope` is a second explicit type argument or is
  inferred from a *value* argument (a descriptor). **[fact]**
- **`ClaimsPrincipal` is the BCL identity carrier**, and the existing web adapters already
  consume it (`UserClaimsProvider.cs`).

### NuGet packages already referenced (`Directory.Packages.props`)

- **`Microsoft.AspNetCore.Authorization` 10.0.16.** Today only the examples reference it
  (ServiceA, Documents). It provides `IAuthorizationService`, requirements and handlers,
  resource-based authorization, a dynamic `IAuthorizationPolicyProvider`, and
  `IAuthorizationRequirementData` (custom attribute → requirements).
  - **[fact]** It makes **point decisions over a `ClaimsPrincipal`** only and has no
    collection-filter concept.
  - **[hyp]** It is usable without the ASP.NET shared framework, as a standalone package.
- **`Microsoft.EntityFrameworkCore` 10.0.16.**
  - Global query filters (`HasQueryFilter`) and `SaveChangesInterceptor`. **[fact]**
  - EF 10 *named* query filters (more than one per entity, selectively disabled).
    **[hyp]**: verify.
  - Filters apply to LINQ queries (including `ExecuteUpdate`/`ExecuteDelete`), but not to
    `ExecuteSqlRaw`, and interceptors do not see bulk operations. **[hyp]**: verify.
- **`Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.16 and OpenIddict 5.6.0.**
  Today they are referenced only from `examples/…Identity.Api`.
  - `IdentityRole` and role claims could store *unscoped* permission claims, but cannot
    express scoped assignments, direct grants or provenance. They are useful for accounts
    only (consistent with the overview constraint).
  - **[hyp]** OpenIddict's current major is newer than 5.x. The supported version must be
    verified before `src` takes the dependency.

### Products considered and not adopted as dependencies

- **ABP permission management.** It requires the ABP module system, which conflicts with
  NEvo's opt-in, minimal-dependency principle. It is used as DX inspiration only
  (definition providers, central catalog).
- **Casbin.NET.** A policy engine with point decisions. It adds a model-file DSL, and
  collection filtering is not native.
- **OpenFGA, Cedar, OPA.** External decision engines. Partial evaluation for filtering
  exists only in some of them (OPA). They are candidates for *adapters* at level 4+ and
  should not become the core.

**Conclusion.** No referenced package delivers *permission-scoped collection filtering
plus message-pipeline enforcement plus a typed, provider-independent access object*.
ASP.NET Core Authorization solves HTTP-edge point decisions well. Every model below
reuses it at the HTTP edge and does not reinvent endpoint policies. The new NEvo value
lies in the registry, the grant model, typed access with point/filter equivalence, and
trusted messaging context.

## Candidate models

### M1: Policy-centric, built on ASP.NET Core Authorization

`IAuthorizationService` is the framework's single evaluator.

- NEvo adds a permission registry, a `PermissionRequirement`, a dynamic policy provider
  (`"perm:invoices.read"`), and a messaging middleware. The middleware builds a
  `ClaimsPrincipal` from the context and calls `AuthorizeAsync`.
- Access sources are `IClaimsTransformation` implementations (claims and local RBAC) or
  `IAuthorizationHandler`s (IAM lookup).
- Scoped checks are resource-based handlers, one per resource type.
- Collection filtering is a separate NEvo add-on with its own scope binder, because the
  evaluator has no filter concept.

```csharp
// non-binding sketch
await authz.AuthorizeAsync(user, invoice, InvoiceOps.Update);   // point: handler per resource
var q = filters.Apply(db.Invoices, user, "invoices.update");    // separate filter mechanism
```

### M2: Grant-centric access snapshot (NEvo-owned model)

The trusted execution context resolves effective grants through `IAccessProvider`.
- An access source (claims, local RBAC, embedded IAM, and later remote) returns a
  normalized **access snapshot**: a subject plus grants, where each grant is
  `(permissionId, scope constraints)`. Roles never reach the framework; providers expand
  them.
- A typed per-permission access object derived from the snapshot offers `IsAllowed(target)`
  and `Filter(IQueryable<T>)`. Both are generated from **one scope binding** (an
  expression, compiled for point checks).
- Message and handler middleware enforce permission presence plus early message-scope
  checks. Resource checks are explicit in code.
- Custom conditions (an approval limit, ownership) run as local, typed policies on top of a
  grant.
- An ASP.NET Core Authorization adapter in `NEvo.Web.Authorization` maps endpoint policies
  to the same snapshot.

```csharp
// non-binding sketch
var access = await authorization.GetAccessAsync(InvoicePermissions.Update, ct);
var invoice = await access.Filter(db.Invoices).SingleOrDefaultAsync(x => x.Id == id, ct);
await authorization.EnsureAsync(InvoicePermissions.Update, new InvoiceTarget(cmd.NewCompanyId), ct);
```

### M3: Decision point with partial evaluation (resource/action, Cedar/OPA-like)

The core contract is `Authorize(subject, action, resource) → Allow/Deny`, plus
`GetFilter<TResource>(subject, action) → residual predicate`.
- Providers keep their grants internal. IAM is a decision service.
- A filter needs either (a) the provider to know the CLR resource types, or (b) a
  language-neutral residual AST that NEvo translates into expressions.
- It is the most general model, since policy and relationship engines plug in natively.

```csharp
// non-binding sketch
var decision = await pdp.AuthorizeAsync(subject, "invoices.update", Resource.From(invoice), ct);
var predicate = await pdp.GetFilterAsync<Invoice>(subject, "invoices.read", ct); // residual
```

### Rejected before comparison

**Token-embedded grants (all permissions and scopes in the JWT).** This is what
`ClaimRoleProvider` effectively does today with JSON role claims. It contradicts R-I5
(no unbounded permission graph in tokens), leaves stale grants until expiry, and grows
the token. It is kept only as an *access source* for small apps under M1/M2, not as a
model.

## Acceptance criteria coverage

✔ = natural fit · ◐ = achievable with extra mechanism or cost · ✘ = poor fit or conflict

| AC | M1 Policy (ASP.NET) | M2 Grant snapshot | M3 PDP + partial eval |
|---|---|---|---|
| AC1 permission-name confusion | ✔ the requirement carries the id | ✔ grant lookup is keyed by the id | ✔ |
| AC2 header spoofing | ◐ model-independent (B4) | ◐ model-independent (B4) | ◐ model-independent (B4) |
| AC3 fail closed (provider down, unsupported filter) | ◐ handlers fail closed, but the filter add-on is separate | ✔ a snapshot failure is a `Left`, and a missing binding fails at startup | ◐ every provider must implement a fail-closed filter |
| AC4 empty/explicit-all/correlated dims | ◐ semantics split between handlers and the filter add-on | ✔ one grant algebra, used for point and filter | ◐ per provider |
| AC5 Invoice point/collection equivalence | ✘ two mechanisms (handler vs filter) can diverge | ✔ one binding generates both | ◐ equivalence depends on each provider's residual translator |
| AC6 same handlers under claims/RBAC/IAM | ✔ | ✔ | ✔ |
| AC7 registry/catalog | ◐ registry is extra (policy names are not definitions) | ✔ registry is core | ◐ |
| AC8 IAM management authz/audit | ✔ | ✔ IAM authorizes itself with a local provider | ✔ |
| AC9 403 mapping | ✔ | ✔ | ✔ |
| AC10 identity setup | model-independent | model-independent | model-independent |
| AC11 level-1 app with no infra / boundaries | ◐ core takes a dependency on `Microsoft.AspNetCore.Authorization` and a `ClaimsPrincipal` | ✔ core is BCL plus LanguageExt only | ✔ core is abstractions only |
| AC12 levels 4–6 designable | ◐ remote point decisions are fine, remote filtering is not | ✔ the remote provider returns the same snapshot contract (R-X1); a decision engine fits as an optional capability (E3) | ✔ native |

## Differentiating trade-offs (cost, quality, coupling, DX)

| Dimension | M1 Policy (ASP.NET) | M2 Grant snapshot | M3 PDP + partial eval |
|---|---|---|---|
| **Collection filtering** (R-F8, the hardest requirement) | Bolted on. It does not share semantics with the handlers. | Native: grants → expression | Native in theory. In practice each provider needs residual translation (high cost). |
| **Implementation cost (levels 1–3)** | Low for point checks, medium for the filter add-on | Medium: grant algebra, binding, and expression builder | High: residual AST, translator, and a PDP inside IAM |
| **Package coupling / opt-in** | `NEvo.Authorization` (or Messaging.Authorization) takes `Microsoft.AspNetCore.Authorization`, an ASP.NET-branded dependency in non-web services **[hyp: acceptable size, but a conceptual leak]** | Core stays BCL-only. The ASP.NET adapter is isolated in `NEvo.Web.Authorization`. | Core is BCL-only, but providers carry heavy logic |
| **Data/contract coupling with IAM** | IAM handlers need resource-type knowledge, or IAM just becomes a claims source | IAM returns language-neutral grants (ids plus scope values) and never sees business CLR types | Option (a) couples IAM to domain types, which violates the IAM ownership constraint. Option (b) is costly. |
| **DX** | Familiar to ASP.NET developers. Checks use policy *strings*, and scoped checks need one handler class per resource. | One typed access object per operation. Point and filter calls look alike. It is new vocabulary to learn. | The generic `action/resource` shape is the least typed and needs the most ceremony |
| **Async/sync boundary** | `AuthorizeAsync` per check (N async calls per operation) | Resolve once (async) per operation. Checks and filters are sync and pure, so no network call happens inside `IQueryable` composition. | Async per decision and per filter |
| **Temporal coupling** | A per-check provider call, unless cached | One snapshot per operation. Re-resolved per message processing, never serialized (B4). | A per-decision PDP call |
| **Dynamic and relationship policies** | Good (arbitrary handlers) | Limited to grant plus local conditions. A decision-engine capability is a level 4+ extension (E3). | Best |
| **Reversibility** | Hard to add filter equivalence later | M2 can host an M1 adapter (HTTP edge) and an M3-style decision capability later | Hard to simplify later |

**Agent-introduced concerns (all models):**
- Because of the DI-scope finding above, the snapshot or principal must be a message-context
  feature. `GetFeature<T>() where T : new()` forces a mutable holder class, not an
  immutable record. **[fact]**
- An ASP.NET adapter must stay in `NEvo.Web.Authorization`. Putting it in
  `NEvo.Messaging.Authorization` would create a messaging → web conceptual dependency.
- M2 introduces NEvo-specific vocabulary (grant, snapshot, binding) that must be documented
  in `docs/development/` and the usage guides.
- Point checks compiled from expressions may diverge from SQL semantics (null handling,
  case sensitivity, collation). **[hyp]** This needs a test matrix that runs both paths
  against the same data.

## Sub-decisions under the recommended model (M2)

### B1: Permission representation

| Option | Single source? | Attribute use | Typed access call | Cost |
|---|---|---|---|---|
| A1 string constants plus a definition provider (ABP-like) | ✘ scope kinds live in the provider, separate from usage | ✔ `[RequirePermission("invoices.read")]` | ✘ untyped scope | Low |
| A2 typed descriptors (`static readonly Permission<TScope>`) | ✔ | ◐ needs a string attribute (descriptors cannot be attribute args) | ✔ `GetAccessAsync(InvoicePermissions.Read)` infers `TScope` | Low |
| A3 permission as type (`class ReadInvoices : Permission<InvoiceScope>`) | ✔ | ✔ `[RequirePermission<ReadInvoices>]` | ◐ `GetAccessAsync<ReadInvoices>()` cannot infer `TScope` (two type args or an untyped result) | Medium (many types) |
| **A4 hybrid: permission type exposing a static descriptor** | ✔ | ✔ `[RequirePermission<ReadInvoices>]` | ✔ `GetAccessAsync(ReadInvoices.Descriptor)` or a `static abstract` member pattern **[hyp: verify ergonomics]** | Medium |

All options keep the stable wire id independent of the CLR name. The registry validates
duplicates and unknown ids at startup.

**Recommendation: A4.** If the owner prefers fewer types, A2 with string attributes
validated at startup against the registry is the low-cost fallback.

### B2: Grant and scope algebra

- B-a: scope on the role assignment only. Simple, but too coarse for "read A,B; create A".
- B-b: scope per permission grant only. Granular, but heavy to administer.
- **B-c: hybrid (recommended).** A role assignment carries a scope restriction that
  applies to every permission in the role. Direct grants carry per-permission scope. The
  **provider normalizes** everything to effective grants, so the framework never sees
  roles.

Semantics to fix in the architecture:
- AND within a grant, OR across grants (R-S5).
- A dimension the permission does not declare is ignored for that permission.
- Empty or absent scope means no access (R-S4). "All values" is an explicit `Unrestricted`
  marker per dimension.
- **No explicit deny in this delivery.** Additive grants only. Filters then never need
  negation, and deny can be added later with deny-overrides.

### B3: Enforcement against forgotten filters

- **C1 explicit: `access.Filter(...)` / `EnsureAsync` in handlers (recommended core).**
  Operation-aware: update uses update access, not read. Omissions are caught by tests and
  by an optional **dev/test guard** that fails a handler whose message requires a
  *scoped* permission when the access object was never consulted **[hyp: feasible via the
  context feature]**.
- C2 automatic: EF global query filters bound to ambient access, plus a
  `SaveChangesInterceptor`. A global filter **cannot know the operation** (read vs update
  vs delete), so it can only enforce a read baseline. It is also blind to `ExecuteSqlRaw`.
  **It is the right tool for tenant isolation** (operation-independent, level 5).
  Designed, not built.
- C3 permission-aware repository or `IAuthorizedSet<T>` as the only data access. Strongest
  guarantee, but it imposes a data-access pattern on consumers, which NEvo avoids.

Recommendation: C1 plus the optional guard. Plan C2 for tenant isolation at level 5.
Neither needs an EF dependency in the core.

### B4: Trusted context across hops (in-process, outbox, transport)

- D1: never propagate the end user. Background and cross-service messages run as a
  service or system actor. Simple, but it loses the "on behalf of" subject.
- **D2 (recommended for levels 1–3):** propagate the **subject reference only** (subject
  id, actor, and later tenant) in reserved `nevo-auth-*` headers. **Never propagate
  grants.** Reserved headers are trusted only in these cases:
  - in-process children;
  - the service's own outbox, written by trusted code;
  - inbound transport calls whose caller is authenticated as an allow-listed service
    (client credentials).

  Otherwise the transport adapter strips the reserved headers. Grants are **re-resolved**
  once per message processing, at the `Authorization` stage, outside retry.
- D3: a signed context token (JWS or OAuth token exchange, RFC 8693) with a short TTL and a
  defined audience. Strongest across trust domains. Heavy for level 3. **Designed for
  level 4.**

D2 changes message-processing behaviour, which needs owner approval.

### B5: Grants vs decisions

**E3 (recommended):** grants are primary, with local typed conditions. A provider
capability flag reserves room for a *decision-only* provider at level 4+. For such a
provider, filter requests fail closed (R-S1) unless the provider also offers filters.
E1 (grants only) is simpler but closes the door to engines. E2 (decisions only) is M3.

### B6: Package boundaries

Foundation (no new packages needed):
- `NEvo.Authorization`: definitions, registry, grants, access, bindings, provider
  abstraction, local RBAC. BCL plus LanguageExt only.
- `NEvo.Messaging.Authorization`: middleware, context feature, trusted propagation.
- `NEvo.Web.Authorization`: claims access source, inbound header trust, ASP.NET Core
  policy adapter.

IAM options:

| Option | Packages | Assessment |
|---|---|---|
| F1 per logical module | `NEvo.Iam.Catalog`, `.Roles`, `.Access`, `.Identity`, `.OpenIddict`, `.Web`, `.EntityFramework` | Misleading independence (Roles needs Catalog, Access needs both). High maintenance. |
| **F2 by real dependency (recommended)** | `NEvo.Iam` (catalog, roles, assignments, local provider, EF persistence through `NEvo.EntityFramework` and CQRS), `NEvo.Iam.Web` (management endpoints, ASP.NET), `NEvo.Iam.Identity` (ASP.NET Core Identity plus OpenIddict server) | Matches the "app using Entra needs only access management" scenario: `NEvo.Iam` + `.Web`, without OpenIddict. |
| F3 single `NEvo.Iam` | Everything | Forces OpenIddict and Identity onto every IAM user. |

Owner approvals needed:
- the new project references `NEvo.Iam` → `NEvo.Authorization`, `NEvo.Messaging.Cqrs` and
  `NEvo.EntityFramework`;
- moving `OpenIddict.*` and `Microsoft.AspNetCore.Identity.EntityFrameworkCore` into
  `src`, with an OpenIddict version upgrade to be verified.

### B7: Role archetype ownership

- G1 managed (read-only in IAM, updated on redeploy). Any update is a deploy-time
  escalation unless it is gated, which conflicts with R-S7 by default.
- **G2 templates (recommended):** an archetype is copied into an editable role on first
  provisioning and never auto-updated. Newer archetype versions appear as a
  *proposed change* that an administrator applies, with an audit record.
- G3 both, with a per-archetype flag. More complex. Can be added later on top of G2.

## Evidence & open risks

- **[hyp]** EF translation of composed grant predicates (nested navigation,
  `Contains` over large value sets, `Unrestricted` short-circuits). Mitigation: SQLite
  test matrix. Fail at startup if a binding is not expression-translatable.
- **[hyp]** The static-descriptor ergonomics of A4 (`static abstract` interface members and
  generic attributes). Mitigation: compile the representative examples in api-and-design.
- **[hyp]** EF 10 named query filters, for the level-5 tenant design only.
- **[hyp]** The supported OpenIddict major version and its migration from 5.6.0.
- **Risk:** large `Contains` lists (many company ids). Plan a value-count limit or a
  join-based filter for level 4.
- **Risk:** the snapshot is taken outside retry and transaction. A grant revoked mid-retry
  stays effective for that message. Accepted and documented (bounded by one message
  processing).
- **Risk (TOCTOU) for scope-changing updates.** Load through `Filter` inside the handler
  transaction, and rely on the entity's optimistic concurrency. The architecture must
  state the guarantee.
- Documentation impact:
  - `docs/development/{architecture-overview,package-boundaries,message-context,extension-points}.md`
  - `docs/usage/authorization.md`
  - `docs/reference/packages/NEvo.{Authorization,Messaging.Authorization,Web.Authorization}.md`
  - new `NEvo.Iam*` package docs
  - `docs/project/known-issues.md`
  - an ADR for the authorization model

## Direction questions for owner

1. **Primary model:** M2 grant-centric snapshot (recommended), M1 ASP.NET policy-centric,
   or M3 PDP?
2. **Permission representation:** A4 hybrid type plus descriptor (recommended) or A2
   descriptors with validated string attributes (fewer types)?
3. **Explicit deny:** excluded from this delivery (recommended), or required now?
4. **Forgotten-filter enforcement:** explicit plus the dev/test guard (recommended), or
   automatic EF read filters now?
5. **Cross-service end user in level 3:** D2 subject-reference propagation from trusted
   sources (recommended), or D1 service-actor only?
6. **IAM packaging:** F2 `NEvo.Iam` / `.Web` / `.Identity` (recommended), and approval to
   move OpenIddict and Identity into `src` with a version upgrade?
7. **Role archetypes:** G2 templates with proposed-change updates (recommended), or
   managed roles?

## Recommendation

**Adopt M2, the grant-centric access snapshot**, with sub-decisions A4, B-c (additive, no
deny), C1 plus the guard, D2, E3, F2 and G2.

Decision basis:
- It is the only model where **point checks and collection filters derive from one
  binding** (AC5, R-F7, R-F8, R-F10).
- Its core stays dependency-free (AC11).
- It keeps IAM ignorant of business CLR types, since IAM returns language-neutral grants
  (R-X1, the IAM ownership constraint).
- It fits the DI-scope reality: one async resolution per message, carried as a context
  feature.
- It is the most reversible, because it can host ASP.NET policies at the HTTP edge and a
  decision-engine capability later.

Rejection rationale:
- **M1** is rejected as the core because ASP.NET Core Authorization has no filter
  semantics. Filters would be a second, divergent mechanism, and the core would take an
  ASP.NET dependency. It is *retained as an adapter* for endpoints.
- **M3** is rejected for levels 1–3. Partial evaluation either couples IAM to domain types
  or needs a costly residual language, for generality (relationship and policy engines)
  that is out of scope until level 4+. It is accommodated later through E3.
