# Solution options

Scope reminder (overview, owner decisions 2026-12-21): this delivery builds levels 1–3
(the framework foundation plus embedded IAM). Levels 4–6 are designed only. Compatibility
with the current authorization API is not required. The two security defects (R-D1, R-D2)
are fixed first, and that fix does not depend on which model is chosen.

The document has two layers:

1. **Primary model** (M1–M3). This is the core mechanism by which the framework
   represents access and enforces it. It is the architecture-gate decision.
2. **Sub-decisions** (open questions B1–B7 from the overview). These are independent axes
   evaluated *under* the recommended primary model. Each one has its own options and
   recommendation. Choices that change security semantics are listed as owner questions,
   not assumed.

Evidence markers: **[fact]** means observed in the repository or a referenced package.
**[hyp]** means an inference to verify during api-and-design.

Revision 2 addresses the options-review feedback:
- M1 is re-evaluated with a shared binding, and the models are re-ranked on real
  dependencies.
- The dependency claims are corrected.
- Scope equivalence is separated from local conditions.
- The grant algebra is expanded (per-permission restrictions within roles, missing
  dimensions, inheritance).
- Context propagation is compared per provider, with actor and subject kept separate.
- The trust hook and its package composition are made explicit.
- The retry snapshot lifetime is now an owner decision.

Revision 3 addresses the second options-review feedback on B4:
- Trust is no longer inferred from row location or service authentication alone.
- An explicit trust precondition is added: designated senders, sanitized writers and
  publishers, a dedicated delegation channel, and core stripping by default instead of
  pass-through.
- Unverifiable delegation is handled explicitly: rejected inbound, stripped at our own
  egress.
- Mixed-deployment and legacy-row regression scenarios are added.
- The rollout cost of D2 is shown next to D1 and D3.
- The B4 recommendation now changes: D1 cross-process for this delivery.

## Existing solutions & framework constraints

### What NEvo already provides

- **Message-context features are the only state that crosses NEvo's internal DI scopes.**
  - **[fact]** `TransactionRetryMessageProcessingMiddleware.cs:61`,
    `TransactionMessageProcessingMiddleware.cs:125` and `TransactionHandlerMiddleware.cs:128`
    each call `context.ServiceProvider.CreateAsyncScope()`. Scoped DI state created at the
    `Authorization` stage (message 300 / handler 200) is therefore not the instance seen
    inside the transaction or handler scope.
  - **[fact]** `GetFeature<T>() where T : new()` features are copied into child contexts
    unless they implement `INonInheritableMessageContextFeature`
    (`MessageContext.cs:31-41`).
  - Consequence: per-operation access state must be a context feature, or be re-derived
    from one. The existing `CurrentUser` adapter already reads its feature through
    `IMessageContextAccessor`.
- **Headers are the only cross-process and cross-storage carrier, and today they are copied
  without any trust decision.** **[fact]**
  - *Ingress:* `RoutesExtensions.cs:30-35` (`MapMessagesEndpoints` `/dispatch`) copies every
    envelope header into the context.
  - *In-process:* `MessageContext.CreateChildContext` (`MessageContext.cs:33`) copies all
    headers and inheritable features.
  - *Egress through the outbox:* `OutboxMessagePublishStrategy` wraps
    `messageContext.Headers`, so **every** current header, including any a client injected
    at ingress, is persisted by `EntityFrameworkMessageOutbox.cs:86`. A forged header can
    therefore be *laundered* through the service's own outbox.
  - *Egress through REST:* `RestExternalMessageDispatchStrategy.cs:15,23` uses
    `messageContextProvider.CreateHeaders()` (a per-scope cached dictionary), **not**
    `messageContext.Headers`. The two egress paths propagate different header sets, which
    is an inconsistency the design must resolve.
  - No outbox *publisher* exists yet (known-issues: "Background publisher deferred"). The
    consumer of outbox rows today is whatever transport the application supplies.
- **Package references.** **[fact]**
  - `NEvo.Authorization.csproj` references `NEvo.Core`, which brings LanguageExt.
  - `NEvo.Web.Authorization` references `NEvo.Authorization` only, plus the ASP.NET
    framework.
  - `NEvo.Messaging.Web` references `NEvo.Core`, `NEvo.Messaging`, `NEvo.Messaging.Cqrs`
    and `NEvo.Web`, with **no** authorization reference.
  - `NEvo.Messaging.Authorization` references `NEvo.Authorization` and `NEvo.Messaging`.
- **Access sources today.** **[fact]** `ClaimRoleProvider.GetRoles()` and
  `ClaimUserProvider` read the **current** `HttpContext` principal through
  `UserClaimsProvider`. They cannot answer for an arbitrary subject id. Outside an HTTP
  request (an outbox or background worker) they return nothing.
- **[fact]** Event sourcing resolves decision-method parameters from the scope's
  `IServiceProvider` (`DecisionMethodParameterResolver.cs:25`). A new access service can be
  injected the same way `ICurrentUser` is.
- **[fact]** `IPermissionMapper<T>` mixes role expansion and scope typing.
  `IDataScopeMessageValidator` checks message payloads only. Nothing exists for resources
  or collections.

### .NET BCL and language

- `System.Linq.Expressions` (`OrElse`/`AndAlso` plus a parameter-rebinding
  `ExpressionVisitor`) can build an `Expression<Func<T,bool>>` from grants.
  `Filter(IQueryable<T>)` needs no EF reference. **[fact]** for the BCL APIs.
  **[hyp]** that EF Core translates the composed trees, including nested navigations.
- Generic attributes compile on `net10.0` (C# 11+). Attribute arguments must be constants,
  so a `static readonly` descriptor cannot be an attribute argument. C# cannot partially
  infer generic arguments. **[fact]**
- `ClaimsPrincipal` is the BCL identity carrier, already used by the web adapters.
  **[fact]**

### NuGet packages already referenced (`Directory.Packages.props`)

- **`Microsoft.AspNetCore.Authorization` 10.0.16.** Only the examples reference it.
  - It provides `IAuthorizationService`, requirements and handlers, resource-based
    authorization, a dynamic `IAuthorizationPolicyProvider`, and
    `IAuthorizationRequirementData`. The evaluator returns allow/deny over a
    `ClaimsPrincipal` and has **no collection-filter output**. **[fact]**
  - Its own dependencies (`Microsoft.AspNetCore.Metadata` and `Microsoft.Extensions.*`)
    are small. **[hyp]** It is consumable without the ASP.NET shared framework.
  - It is still an *ASP.NET Core* package. The overview's AC11 forbids ASP.NET Core in
    foundation packages other than web adapters.
- **`Microsoft.EntityFrameworkCore` 10.0.16.**
  - `HasQueryFilter` and `SaveChangesInterceptor`. **[fact]**
  - Named filters in EF 10. **[hyp]**
  - Filters reach LINQ bulk operations but not `ExecuteSqlRaw`. **[hyp]**
- **ASP.NET Core Identity EF 10.0.16 and OpenIddict 5.6.0** are referenced only by the
  example. `IdentityRole` and role claims cannot express scoped assignments. **[hyp]**
  OpenIddict 5.x is not the current major version.

### Products considered and not adopted as dependencies

ABP (module-system lock-in), Casbin.NET (point decisions, DSL), OpenFGA, Cedar and OPA
(external engines; only some have partial evaluation). These are DX inspiration or
level-4+ adapters.

**Conclusion.** No referenced package delivers permission-scoped collection filtering plus
message-pipeline enforcement plus a typed, provider-independent access object. ASP.NET
Core Authorization covers HTTP-edge point decisions. Every model below uses it at the
HTTP edge.

## Candidate models

All three share one prerequisite: some component must hold, per operation, *which
permission grants with which scope values* apply. The models differ in **who evaluates
those grants, through which contract, and in which package**.

### M1: Policy-centric core on ASP.NET Core Authorization, with a shared binding

`IAuthorizationService` is the framework evaluator for every check, in HTTP, messaging and
direct code.
- The permission registry generates policies (`"perm:invoices.update"`).
- A `PermissionRequirement` handler reads the current grants (a claims transformation, or
  a provider that populates a principal or feature) and evaluates them with the **same
  scope binding** used for collections. Handler code and filter code therefore share one
  predicate per `(permission, resource type)`.
- Collection filtering cannot go through `AuthorizeAsync` (it returns a bool). It reads
  the same grants and the same binding directly.

```csharp
// non-binding sketch
await authz.AuthorizeAsync(principal, invoice, "perm:invoices.update");     // point: binding-backed handler
var q = permissionFilter.Apply(db.Invoices, grants, InvoicePermissions.Update); // collection: same binding
```

**Overlap with M2.** With a shared binding, M1 and M2 have **the same grant model and scope
semantics**. M1 is M2's grants plus a second evaluation entry point (`AuthorizeAsync` over
a `ClaimsPrincipal`) for point checks. The real differences are:
- **Package placement.** For messaging and direct code to use the evaluator,
  `NEvo.Messaging.Authorization` (or `NEvo.Authorization`) must reference
  `Microsoft.AspNetCore.Authorization`. **This violates AC11 as written.** M1 is viable
  only if the owner relaxes AC11.
- **Carrier.** Outbox and background processing must synthesize a `ClaimsPrincipal` for an
  actor or delegated subject, and grants must be attached to it or looked up beside it.
- **DX.** Policy strings or requirements for point checks, and a separate filter API for
  collections, versus one typed access object.
- **Cost.** Lower for point checks (the evaluator is reused). The same for filters and the
  grant pipeline, which M1 still needs.

I/O is not a differentiator. `AuthorizeAsync` is async, but a claims transformation or a
per-operation cache means no repeated provider calls. Both M1 and M2 resolve grants once
per operation.

### M2: Grant-centric access snapshot (NEvo-owned evaluator)

An NEvo provider contract resolves a normalized **access snapshot** for the trusted
execution context: the actor, the optional subject, and grants of the form
`(permissionId, scope constraints)`.
- Roles never reach the framework, because providers normalize them away.
- A typed per-permission access object offers `IsAllowed(target)` and
  `Filter(IQueryable<T>)`, both generated from **one scope binding**.
- Message and handler middleware enforce permission presence plus early message-scope
  checks.
- `NEvo.Web.Authorization` ships an **ASP.NET Core Authorization adapter** (policy provider
  plus requirement handler) that evaluates endpoint policies against the same snapshot.
  ASP.NET is used where AC11 allows it.

```csharp
// non-binding sketch
var access = await authorization.GetAccessAsync(InvoicePermissions.Update, ct);
var invoice = await access.Filter(db.Invoices).SingleOrDefaultAsync(x => x.Id == id, ct);
await authorization.EnsureAsync(InvoicePermissions.Update, new InvoiceTarget(cmd.NewCompanyId), ct);
```

### M3: Decision point with partial evaluation (resource/action, Cedar/OPA-like)

The core contract is `Authorize(subject, action, resource)` plus
`GetFilter<TResource>(subject, action)`, which returns a residual predicate. Providers keep
grants private. A filter requires either (a) the provider to know CLR resource types,
which couples IAM to business assemblies, or (b) a language-neutral residual AST that NEvo
translates.

### Rejected before comparison

**Token-embedded grants.** This is what `ClaimRoleProvider` does today with JSON role
claims. It contradicts R-I5, leaves stale grants until expiry, and grows the token. It
remains a possible *access source* for tiny apps.

### Scope equivalence vs local conditions (applies to every model)

Scope-binding equivalence covers only **grant scope values ↔ resource fields**. Other
rules fall into three kinds:

1. **Grant scope.** For example `companyIds ∋ invoice.CompanyId`. A single binding
   produces both the point check and the query predicate.
2. **Expressible local conditions.** These are predicates over the resource, the subject
   and grant parameters, for example ownership (`invoice.OwnerId == subject`) or "status
   is Draft". They are authored as expressions and **combined into the same predicate**
   (AND within the grant), so they constrain collections too.
3. **Point-only conditions.** These are not translatable to a query, for example an
   approval limit computed by a domain service, or a call to an external system. A
   permission that carries one is marked point-only:
   - `Filter(...)` for that permission **fails closed** with an explicit error. It never
     returns the unconditioned scope filter.
   - The handler must use point checks on each loaded item. A domain invariant (such as an
     amount limit enforced in the aggregate) remains the domain's responsibility, outside
     authorization.

This classification is model-independent. Under M1 the conditions sit inside requirement
handlers and are equally split. Under M3 they sit inside the provider.

## Acceptance criteria coverage

✔ = natural fit · ◐ = achievable with extra mechanism or cost · ✘ = conflicts with an AC as written

| AC | M1 policy core + shared binding | M2 grant snapshot + ASP.NET adapter | M3 PDP + partial eval |
|---|---|---|---|
| AC1 permission-name confusion | ✔ | ✔ | ✔ |
| AC2 header spoofing | ◐ B4 (model-independent) | ◐ B4 (model-independent) | ◐ B4 (model-independent) |
| AC3 fail closed | ✔ | ✔ | ◐ every provider must fail closed on filters |
| AC4 scope algebra | ✔ shared binding | ✔ | ◐ per provider |
| AC5 point/collection equivalence, conditions | ✔ shared binding plus condition kinds | ✔ the same | ◐ depends on each provider's translator |
| AC6 same handlers across sources | ✔ | ✔ | ✔ |
| AC7 registry/catalog | ✔ registry generates policies | ✔ | ◐ |
| AC8 IAM management authz/audit | ✔ | ✔ | ✔ |
| AC9 403 | ✔ | ✔ | ✔ |
| **AC11 no ASP.NET in foundation except web adapters** | **✘ the messaging/core evaluator references `Microsoft.AspNetCore.Authorization`** | ✔ ASP.NET only in `NEvo.Web.Authorization` | ✔ |
| AC12 levels 4–6 designable | ✔ | ✔ the remote provider returns the same snapshot contract | ✔ native |

## Differentiating trade-offs (cost, quality, coupling, DX)

Only dimensions that separate the models are shown.

| Dimension | M1 | M2 | M3 |
|---|---|---|---|
| **Foundation dependencies** | `NEvo.Core` plus `Microsoft.AspNetCore.Authorization` in the messaging/core package (conflicts with AC11) | `NEvo.Core` (LanguageExt) only. ASP.NET stays in `NEvo.Web.Authorization`. | `NEvo.Core` only |
| **Evaluation paths** | Two: `AuthorizeAsync` for points, direct for filters, sharing a binding | One NEvo evaluator. ASP.NET endpoints delegate to it. | One per provider |
| **Background/outbox carrier** | Must synthesize a `ClaimsPrincipal` for actor or subject | Snapshot over an explicit actor/subject context | Explicit subject in the request |
| **Implementation cost (L1–3)** | Medium: grants, binding and filter, plus the policy-provider glue | Medium: grants, binding and filter, plus the endpoint adapter | High: residual AST and translator, plus a PDP in IAM |
| **IAM ↔ business coupling** | None (grants are language-neutral) | None | (a) couples IAM to CLR types, (b) is costly |
| **DX** | Familiar `[Authorize(Policy=…)]` and `AuthorizeAsync`. Collections use a different API. | One typed access object for point and filter. New vocabulary to learn. | Generic and least typed |
| **Dynamic/relationship policies** | Good (arbitrary handlers, but point-only) | Grants plus conditions. A decision capability later (E3). | Best |
| **Reversibility** | M1 → M2 means moving the evaluator out of ASP.NET, a medium change | M2 → adding M1-style endpoint policies is already in the adapter. M3 capability later (E3). | Hard to simplify |

**Ranking on actual dependencies and costs:**
1. **M2** meets every AC as written, at the same core cost as M1.
2. **M1** is functionally equivalent once it uses a shared binding. It ranks second only
   because it breaks AC11 unless the owner relaxes it. If AC11 is relaxed, M1 and M2 are
   close, and the choice becomes DX (policy strings vs a typed access object).
3. **M3** is the most general but the most expensive, with an IAM-coupling risk.

**Agent-introduced concerns:**
- **Context feature shape.** `GetFeature<T>() where T : new()` forces a mutable holder for
  the snapshot. **[fact]**
- **Adapter placement.** The ASP.NET adapter must stay in `NEvo.Web.Authorization`.
- **New vocabulary.** "Grant", "snapshot", "binding" and "point-only condition" need
  documentation.
- **Point vs SQL semantic drift.** A compiled expression and the SQL it translates to may
  treat nulls, case and collation differently. **[hyp]** This needs a dual-path test
  matrix.
- **New hook in `NEvo.Messaging`.** B4 introduces a header-trust hook in `NEvo.Messaging`.
  It changes message-processing behaviour, which needs owner approval.

## Sub-decisions under the recommended model (M2)

### B1: Permission representation

| Option | Single source? | Attribute | Typed access call | Cost |
|---|---|---|---|---|
| A1 string constants plus a definition provider (ABP-like) | ✘ | ✔ `[RequirePermission("invoices.read")]` | ✘ | Low |
| A2 typed descriptors (`static readonly Permission<TScope>`) | ✔ | ◐ string attribute validated against the registry at startup | ✔ `GetAccessAsync(InvoicePermissions.Read)` | Low |
| A3 permission as type | ✔ | ✔ `[RequirePermission<ReadInvoices>]` | ◐ `TScope` is not inferable | Medium |
| **A4 type exposing a static descriptor** | ✔ | ✔ generic attribute | ✔ `GetAccessAsync(ReadInvoices.Descriptor)` **[hyp: verify ergonomics]** | Medium |

**Recommendation: A4.** Fallback: A2. The wire id is always independent of CLR names.
Duplicate or unknown ids fail at startup.

### B2: Grant and scope algebra

Example from the workbook: Anna reads A and B, creates and updates A, approves B, and
cannot delete.

| Option | How Anna is modelled | Semantics | Risk |
|---|---|---|---|
| **B-a: assignment restriction only, applied to every permission in the role** | `Accountant@{A,B}` would expand create to B. Modelling her requires splitting into separate roles. | effective(p) = assignment scope | Over-grant when a role bundles permissions that need different scopes |
| **B-b: split model** (no per-permission restriction inside roles; use separate assignments and/or direct grants) | `Reader@{A,B}` + `Editor@{A}` + `Approver@{B}`, or `Reader@{A,B}` plus direct grants | Union of independent grants | Simple algebra. More administrative objects, and roles get finer-grained. |
| **B-c: intersection before union** (an assignment may carry per-permission restrictions that can only *narrow*) | `Accountant@{A,B}` with overrides `create,update → {A}` and `approve → {B}` | effective(p, assignment) = assignment scope ∩ per-permission restriction (the override must be a subset; otherwise the assignment is invalid, never broadened). Then OR across assignments and direct grants. | A richer algebra for IAM to validate. The framework still sees only normalized grants. |

Further semantics the owner must confirm:

- **Correlated dimensions:** AND within a grant, OR across grants (R-S5). This holds in
  every option.
- **A dimension the permission declares but the grant omits:** no access for that
  permission unless the grant carries an explicit `Unrestricted` marker (R-S4).
- **A dimension present in the grant but not declared by the permission** (for example, a
  role assignment scoped `{company A, department X}` that includes `customers.read`, which
  declares only `company`). There are two choices:
  - *(i) fail closed:* the grant does not apply to that permission, and IAM warns at
    assignment time.
  - *(ii) ignore the dimension for that permission.*

  (ii) is convenient, but it silently drops a restriction the administrator wrote.
  **Recommendation: (i).**
- **Explicit deny:** excluded from this delivery, so grants are additive only and filters
  never need negation. It can be added later as deny-overrides.
- **Inheritance:**
  - *Role inheritance* (composite roles) is not in this delivery. If added later, it is
    flattened during provider normalization and invisible to the framework.
  - *Scope hierarchy* (tenant → company → department) is not part of the algebra.
    Dimensions are flat value sets, and hierarchy is resolved by the provider (expansion)
    or by a binding (for example, department → company join).
- **Provider capabilities (B5):** the algebra is evaluated by the provider during
  normalization. A provider that cannot produce normalized grants for a permission (a
  decision-only engine) declares that, and `Filter` fails closed (E3).

**Recommendation: B-c with (i)**, no deny and no inheritance, because it represents the
workbook's Anna case with one role. **B-b is the lower-risk alternative.** Both are owner
choices (see direction questions).

### B3: Enforcement against forgotten filters

- **C1 explicit (recommended):** `access.Filter(...)` and `EnsureAsync` in handlers. This
  is operation-aware.
  - An optional dev/test guard can fail a handler whose message requires a scoped
    permission when its access object was never consulted. **[hyp: feasible via the
    context feature]**
- **C2 automatic EF global filters plus an interceptor.** These cannot know the operation
  (read, update or delete), so they enforce only a baseline, and they are blind to
  `ExecuteSqlRaw` **[hyp]**. They are the right tool for **tenant isolation** at level 5.
  Designed only.
- **C3 a mandatory permission-aware repository.** This imposes a data-access pattern,
  which NEvo avoids.

### B4: Trusted context across hops: actor, subject and provider capability

**Vocabulary (new, required by R-S3):**
- **Actor:** the authenticated party executing the operation now. This is a user in an
  HTTP request, a service client (client credentials), or the worker or system identity
  for outbox and background processing.
- **Subject:** the party on whose behalf the actor acts. It is optional and equals the
  actor when no delegation happens.

Access is always resolved for an explicit `(actor, subject?)` pair. The two are never
merged.

**Options:**
- **D1: actor only.** No subject is propagated. Background and cross-service work is
  authorized with the actor's own grants (service or worker grants). The originating user
  may be recorded *for audit only*, marked as non-authoritative.
- **D2: subject reference from trusted sources.** A reserved subject reference
  (`nevo-auth-*` headers: subject id, and later tenant) is propagated. Grants are **never**
  propagated. The receiver re-resolves the **subject's** grants, and only if the trust
  precondition below holds (a designated sender, a sanitized write channel, core
  stripping) and the provider supports subject resolution. The variant that meets this
  precondition is called **D2-designated** below.
- **D3: a signed delegation token.** JWS or OAuth token exchange (RFC 8693) with a short
  TTL and a defined audience. Designed for level 4.

**Per-provider comparison (the decisive factor):**

| Provider | Can resolve an arbitrary subject id? | D1 behaviour | D2 behaviour |
|---|---|---|---|
| Claims (`ClaimRoleProvider`-style; reads the current principal) | **No.** It only sees the current actor's claims. In a worker there is no principal; in a client-credentials receiver it sees *service* claims. | Uses actor (service) claims. Correct. | **Must fail closed** when a subject differs from the actor. Combining the service's claims with a forwarded user id would misattribute grants. |
| Local RBAC from configuration, keyed by role claims | No (same as claims) | Actor | Fail closed |
| Local RBAC keyed by subject id (configuration maps subject → roles) | Yes | Actor | Resolves the subject |
| Embedded IAM local provider | Yes | Actor | Resolves the subject |
| Remote IAM (level 4) | Only with delegation (D3) | Actor | Through D3 |

Rules common to D1 and D2:
- A provider declares a `SupportsSubjectResolution` capability (or equivalent).
- When the context carries a subject ≠ actor and the provider lacks the capability, access
  resolution returns `Left`. This is **fail closed**, with no fallback to the actor's
  grants.
- Audit always records both actor and subject.

**Why "the row is in our database" and "the caller is an authenticated service" are not
trust preconditions.** **[fact]**
- `RoutesExtensions.cs:30-35` copies client headers into the context.
- `OutboxMessagePublishStrategy.PublishAsync` forwards `messageContext.Headers`.
- `EntityFrameworkMessageOutbox.cs:86` persists those headers, and `:63-71` restores them
  verbatim into `MessageEnvelopeDto`.

Therefore any of the following writers produces a stored row whose headers may hold a
*client-supplied* subject:
- a pre-upgrade row;
- a deployment without the authorization hooks (pass-through);
- a relay that only forwards.

The application-supplied outbox publisher then sends that row while authenticated as an
allow-listed service, which makes the forged subject look authoritative downstream.
Service authentication proves *who sent* the row. It does **not** prove that the writer
validated delegation. Location alone and authentication alone are both insufficient.

**Trust precondition for accepting a delegated subject (any D2 variant).** A receiver may
treat a subject as delegated only if **all** of the following hold:

1. **The sender is designated.** The sending service is explicitly configured on the
   receiver as a *delegation sender*. This allow-list is separate from, and narrower than,
   the "authenticated service" allow-list. Designation is an operator assertion that the
   sender's ingress, writers **and** publishers all run the sanitizing hooks below.
   **Pass-through relays and forward-only gateways are never designated.**
2. **The value was written by a sanitizer.** The delegated subject did not travel through
   the generic header bag. It came from a structurally separate channel that only the
   authorization egress hook can populate:
   - *Outbox:* a dedicated outbox field (for example a `Delegation` column) written from the
     trusted context feature. Pre-upgrade rows have no such field, so they carry no
     delegation.
   - *Direct REST dispatch:* the reserved header is emitted from the trusted feature at the
     moment of sending.
3. **Core strips reserved headers by default.** In `NEvo.Messaging` the default is **not**
   pass-through. Core *always* removes reserved `nevo-auth-*` keys:
   - from inbound envelopes before they are copied (`RoutesExtensions.cs:30-35`);
   - from the generic header bag before it is persisted (`:86`);
   - from restored rows before publishing (`:63-71`).

   Only an installed authorization hook may re-add them, and only from the trusted
   feature or the dedicated field. This means:
   - a deployment without the authorization packages can never relay delegation;
   - a legacy row can never be replayed with delegation.
4. **The receiver can actually resolve the subject.** The provider has the subject
   capability (see the provider table above). Otherwise resolution fails closed.

**Handling of unverifiable delegation:**
- *Inbound*, reserved headers from a sender that is not designated: the message is
  **rejected** (`Left`, auditable) rather than downgraded to actor grants. A silent
  downgrade would hide misconfiguration and could act with unintended service grants.
- *Own egress:* reserved keys in the generic bag or in legacy rows are **stripped**. They
  are untrusted by construction, and the row is sent actor-only.

**The three ingress/in-process/egress points with these rules:**
1. **Ingress** (`RoutesExtensions.cs:30-35`): core strips reserved keys. The authorization
   inbound hook admits delegation only when preconditions 1 and 4 hold, and stores it as a
   trusted **context feature**. Later code never reads it from a raw header.
2. **In-process** (`MessageContext.CreateChildContext`, `MessageContext.cs:33-38`): the
   trusted feature is inherited. Raw headers are never re-trusted.
3. **Egress:**
   - The outbox (`OutboxMessagePublishStrategy` → `EntityFrameworkMessageOutbox.cs:86`)
     persists delegation only in the dedicated field.
   - The restore/publish path (`:63-71`) re-emits the reserved header only from that field,
     after core stripping.
   - `RestExternalMessageDispatchStrategy` emits from the trusted feature.

   Both egress paths then produce the same reserved headers.

**Variants and rollout cost (shown next to D1):**

| Variant | Trust basis | Rollout cost | Residual risk |
|---|---|---|---|
| **D1: actor only, cross-process** | No delegation crosses processes. Core strips reserved keys everywhere. | Low. Only the core stripping change (a behaviour change in `NEvo.Messaging`). No schema change, no designation configuration. | The on-behalf-of user is lost across services. Downstream acts with service grants, and the user appears in audit as non-authoritative. |
| **D2-designated** | Preconditions 1–4: designated senders, sanitized writers and publishers, a dedicated outbox field, core stripping | **High.** Outbox schema change and migration (a persistence-ownership change). Every sender must be upgraded *before* receivers designate it. Per-receiver designation configuration. Ordering constraints across a mixed deployment (until a sender is designated, its messages are rejected if they carry delegation, or processed actor-only if they do not). | A compromised designated sender can assert any subject. Trust is transitive through designation. |
| **D3: signed delegation** (JWS or token exchange, level 4) | Cryptographic: a sanitizer-held key, audience and TTL. Unsigned or legacy values are rejected. | High: key management and rotation, an issuer (IAM). No outbox schema change, because the signed token travels as a header and forging it is useless. | Key compromise. TTL versus outbox delay (a stored row may outlive its token). |

**Regression scenarios required for any variant that accepts delegation (and for D1's
stripping):**

| # | Scenario | Expected result |
|---|---|---|
| R1 | A client posts `nevo-auth-subject` via `/dispatch` to a service **without** the authorization packages | Stripped at ingress. Not persisted to the outbox, not published. |
| R2 | The same, to a service with authorization, from a caller that is not designated | Rejected (`Left`), audited |
| R3 | A **pre-upgrade outbox row** whose generic headers contain `nevo-auth-subject` and with no dedicated field | Published actor-only. The reserved key is stripped and the receiver sees no delegation. |
| R4 | **Mixed deployment:** a sender running the old NEvo version (raw header forwarding) calls an upgraded receiver | Rejected (sender not designated) |
| R5 | A pass-through relay forwards a message carrying delegation from a designated origin | Rejected: the relay is the authenticated sender and is not designated |
| R6 | A designated sender, with delegation from the trusted feature, reaches a receiver with embedded IAM | The subject is resolved, and audit shows actor plus subject |
| R7 | The same as R6, but the receiver is claims-only | Fails closed |
| R8 | Egress parity | Outbox and REST dispatch emit identical reserved headers for the same context |

**Package composition, with no mandatory cross-references:**

```
NEvo.Messaging                core: reserved-key stripping at ingress, persist and publish
                               (default, always on), plus neutral inbound-admission /
                               outbound-propagation hook interfaces; transports call them
  ├─ NEvo.Messaging.Web       calls stripping plus the hooks in MapMessagesEndpoints and
  │                           RestExternalMessageDispatchStrategy (no auth reference)
  ├─ NEvo.Messaging.EntityFramework  dedicated delegation field (D2-designated only)
  └─ NEvo.Messaging.Authorization  implements the hooks: designation check, trusted
                                   actor/subject feature; uses NEvo.Authorization
NEvo.Authorization            caller-identity / designation abstraction, plus the
                               provider capability
  └─ NEvo.Web.Authorization   implements that abstraction from the HttpContext principal
```

No new project references are needed. Without `NEvo.Messaging.Authorization` the
behaviour is **strip**, never pass-through. Making `NEvo.Messaging.Web` reference
`NEvo.Messaging.Authorization` was rejected because it violates opt-in modularity.

**Retry snapshot lifetime (owner decision):**
- **L1: one snapshot per message processing.** Resolved at message stage 300, outside
  `TransactionRetry`, and reused across retry attempts. A grant revoked mid-processing
  stays effective until that processing ends. Inbox redelivery means a new processing,
  which re-resolves.
- **L2: re-resolve per retry attempt.** Either resolution moves inside retry, or the
  snapshot is invalidated at the start of each attempt. Fresher, at the cost of one
  provider call per attempt.
- **L3: per handler.** Finest-grained. It multiplies calls for events with many handlers.

Recommendation: **L1, with an upper bound** on its age (the retry budget). L2 is
available if the owner prioritizes freshness.

**Recommendation for B4 (levels 1–3):**
- **In-process:** the actor/subject travels as the trusted context feature (no headers).
  This covers embedded IAM and modular monoliths.
- **Cross-process: D1**, with core stripping of reserved keys always on and regression
  scenarios R1–R5 and R8.
- **D3** is designed for level 4 as the delegation mechanism.
- **D2-designated is the alternative** if the owner needs cross-service on-behalf-of
  authorization in this delivery, and accepts its rollout cost (outbox schema change,
  sender-first upgrade ordering, designation configuration) and its transitive-trust risk.
- In every variant, a subject that cannot be resolved fails closed.

The core stripping behaviour and the hooks change message-processing behaviour, and
D2-designated additionally changes persistence. Both need owner approval.

### B5: Grants vs decisions

**E3 (recommended):** grants are primary, with condition kinds 1–3 above. A provider
declares its capabilities:
- grants;
- subject resolution;
- *decision-only* (level 4+).

Requests a provider cannot serve fail closed. E1 (grants only, no capability model) cannot
express the fail-closed rules above. E2 (decisions only) is M3.

### B6: Package boundaries

Foundation (no new projects):
- `NEvo.Authorization`: definitions, registry, grants, access, bindings, the provider
  abstraction with capabilities, the caller-trust abstraction, and local RBAC.
- `NEvo.Messaging.Authorization`: middleware, the actor/subject feature, and the header
  hooks.
- `NEvo.Web.Authorization`: the claims source, the caller-trust implementation, and the
  ASP.NET policy adapter.
- `NEvo.Messaging`: the neutral header hooks.
- `NEvo.Messaging.Web`: calls the hooks.

IAM:

| Option | Packages | Assessment |
|---|---|---|
| F1 per logical module | `NEvo.Iam.Catalog`, `.Roles`, `.Access`, `.Identity`, `.OpenIddict`, `.Web`, `.EntityFramework` | Misleading independence. High maintenance. |
| **F2 by real dependency (recommended)** | `NEvo.Iam` (catalog, roles, assignments, local provider, EF persistence through `NEvo.EntityFramework` and CQRS), `NEvo.Iam.Web` (management endpoints), `NEvo.Iam.Identity` (ASP.NET Core Identity plus OpenIddict) | An app using an external IdP takes `NEvo.Iam` + `.Web` without OpenIddict |
| F3 single `NEvo.Iam` | Everything | Forces OpenIddict and Identity onto every user |

Owner approvals needed:
- new projects and their references;
- `OpenIddict.*` and Identity EF moved into `src`, with an OpenIddict version upgrade
  **[hyp]**;
- the new `NEvo.Messaging` hook interfaces.

### B7: Role archetype ownership

- G1 managed (updated on redeploy). Any update is a deploy-time escalation unless gated.
- **G2 templates (recommended):** an archetype is copied on first provisioning and never
  auto-updated. Newer versions appear as an audited *proposed change*.
- G3 a per-archetype flag. Can be added later.

## Evidence & open risks

- **[hyp]** EF translation of composed grant and condition predicates. Mitigation: a
  SQLite dual-path test matrix. A binding that is not translatable fails at startup.
- **[hyp]** A4 ergonomics. Mitigation: compile representative examples in api-and-design.
- **[hyp]** The supported OpenIddict major version and its migration from 5.6.0.
- **[fact → design item]** The two egress paths propagate different header sets
  (`OutboxMessagePublishStrategy` uses `messageContext.Headers`, while
  `RestExternalMessageDispatchStrategy` uses `CreateHeaders()`). The B4 outbound hook
  unifies them.
- **Risk:** large `Contains` value lists. Plan a value-count limit or a join filter for
  level 4.
- **Risk (TOCTOU) for scope-changing updates.** Load through `Filter` inside the handler
  transaction and rely on optimistic concurrency. The architecture must state the
  guarantee.
- **Risk:** core stripping of reserved `nevo-auth-*` keys changes `NEvo.Messaging` behaviour
  for every deployment, including those without authorization. Any application already
  using a header with that prefix would lose it. **[hyp]** No such usage exists in the
  repository.
- **Risk (D2-designated only):** an outbox schema migration, sender-first upgrade ordering,
  and transitive trust in designated senders.
- **Documentation impact:**
  - `docs/development/{architecture-overview,package-boundaries,message-context,extension-points,messaging-pipeline}.md`
  - `docs/usage/authorization.md`
  - the `NEvo.{Authorization,Messaging.Authorization,Web.Authorization,Messaging,Messaging.Web}`
    package references
  - new `NEvo.Iam*` docs
  - `docs/project/known-issues.md`
  - an ADR for the authorization model

## Direction questions for owner

1. **Primary model:** M2 (recommended), or M1 with AC11 relaxed to allow
   `Microsoft.AspNetCore.Authorization` in the messaging/core authorization packages?
2. **Permission representation:** A4 (recommended) or A2?
3. **Grant algebra:** B-c, intersection before union with per-permission narrowing
   (recommended), or B-b, the split model?
4. **Undeclared dimension in a grant:** (i) fail closed (recommended) or (ii) ignore?
5. **Explicit deny and inheritance:** both excluded from this delivery (recommended)?
6. **Provider capabilities (E3):** approve the capability model and fail-closed rules
   (recommended)?
7. **Forgotten filters:** C1 plus the dev/test guard (recommended), or C2 read filters now?
8. **Cross-hop context:** the choices are:
   - D1 cross-process plus in-process trusted feature, with D3 designed for level 4
     (recommended);
   - D2-designated now, accepting the outbox schema change, sender-first rollout,
     designation configuration and transitive-trust risk.

   Also: approve core stripping of reserved `nevo-auth-*` keys (on by default, never
   pass-through), the neutral header hooks in `NEvo.Messaging`, and rejection (not
   downgrade) of inbound delegation from senders that are not designated.
9. **Retry snapshot lifetime:** L1 bounded (recommended), L2 or L3?
10. **IAM packaging:** F2 (recommended), and approval to move OpenIddict and Identity into
    `src` with a version upgrade?
11. **Role archetypes:** G2 templates (recommended) or G1 managed?

## Recommendation

**Adopt M2, the grant-centric access snapshot**, with:
- **A4** permission representation;
- **B-c (i)** grant algebra, additive, with no deny and no inheritance;
- **C1** explicit filtering plus the dev/test guard;
- **in-process trusted actor/subject feature, D1 across processes** (core stripping; regression R1–R5 and R8; R6–R7 apply only if delegation is later selected), with D3 designed for level 4;
- **L1** bounded snapshot lifetime;
- **E3** provider capabilities;
- **F2** packaging;
- **G2** role templates.

Decision basis:
- It is the only model that meets **every AC as written** (AC11 in particular) at a core
  cost equal to M1.
- One evaluator serves messaging, direct code and, through the adapter, HTTP endpoints.
- One binding plus condition kinds 1–3 gives point/collection equivalence or an explicit
  fail-closed result.
- IAM stays ignorant of business CLR types.
- The actor/subject snapshot matches the context-feature reality of NEvo's DI scopes.

Rejection rationale:
- **M1** shares M2's grants and binding, so it is not weaker on scope semantics. It is
  ranked second because its evaluator would put `Microsoft.AspNetCore.Authorization` into
  the non-web foundation (conflicting with AC11), and its point and collection APIs are
  separate. If the owner relaxes AC11, M1 becomes a DX-preference alternative. Its
  endpoint-policy part is kept in M2 as the `NEvo.Web.Authorization` adapter.
- **M3** is rejected for levels 1–3. Partial evaluation either couples IAM to domain types
  or needs a residual language, for generality that is out of scope until level 4+. It is
  accommodated later through the E3 decision-only capability.
