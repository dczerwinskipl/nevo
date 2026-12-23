# Nevo Authorization and IAM — Design Context and Decision Record

**Status:** Design input for solution planning, not an approved solution or implementation specification.

## 1. Purpose and instructions for the solution agent

Design a coherent authorization foundation for Nevo and a composable IAM application built on that foundation. The foundation must support small applications without unnecessary infrastructure and allow a full SaaS platform to evolve on top of it. The .NET developer experience is a primary design driver; interoperability with non-.NET services is required at protocol and contract boundaries, but implementing clients for other languages is out of scope.

This document records the reasoning, alternatives, preferences and unresolved questions from the design discussion. Do not treat illustrative APIs, module names, storage choices or diagrams as mandatory implementation instructions. Validate the existing repository, identify conflicts with its conventions, and propose a solution with explicit trade-offs. Distinguish requirements from preferred directions and open decisions. Do not silently turn a preference into a requirement. Where a simpler solution meets the goals, explain why. Preserve security invariants even if this requires revising the examples.

## 2. Product intent and constraints

- Nevo is a framework providing capabilities, not a mandatory application architecture or authorization model.
- Simple applications must not need IAM, Redis, a broker, tenant management, quotas or billing merely to authorize a request.
- A larger application should be able to adopt centralized access management without rewriting its business authorization logic.
- The framework should support building a complete SaaS platform eventually, including tenant isolation, delegated administration, provisioning, entitlements, quotas and billing. These are evolution targets, not first-release requirements.
- IAM should be built using Nevo itself, serving as a real consumer of its messaging, persistence, transaction and authorization capabilities.
- Prefer .NET-native identity infrastructure: the existing OpenIddict direction plus ASP.NET Core Identity. Do not implement OAuth/OIDC or cryptographic primitives ourselves. Entra ID, Keycloak and other providers are external integration options, not mandatory infrastructure.
- IAM must not depend on business-module assemblies, domain entities or live business endpoints for ordinary access resolution and role administration.
- Stable, language-neutral contracts must cross process boundaries; CLR types remain a local developer convenience.
- Keep existing framework conventions where they remain useful; avoid preserving unsafe behavior for compatibility alone.

## 3. Existing Nevo context — evidence to revalidate

Earlier repository inspection identified the following at commit `3636ac9daaeb81098bfe7e6b57672d9d87f43ba8`. This is a historical inspection baseline, not a fresh audit of current main. Inspect current source, tests and documentation before planning changes.

| Existing concept | Observed behavior / implication |
|---|---|
| `NEvo.Authorization` | Typed `AuthDataScope`, `Role<T>`, `Permission<T>`, role and permission providers and permission mappers. |
| `IPermissionProvider<T>` | Accepts roles and produces permissions; currently couples permission resolution to role mapping. |
| `NEvo.Web.Authorization` | Claims-based user/role adapters; existing role claim representation. |
| `NEvo.Messaging.Authorization` | User context middleware and handler authorization middleware. |
| `ICurrentUser` | Identity-oriented abstraction; useful boundary to preserve. |
| `UserContext` | Carries roles and access-related information into message execution. |
| `AllowPermissionAttribute` | Existing message/handler method authorization declaration. Verify composition and pipeline placement. |
| `ValidatePermissionMiddleware` | Earlier source/docs explicitly identified missing permission-name matching; a scope match alone must never authorize a different permission. Treat as a security issue to verify and address. |
| `UserContextMiddleware` | Earlier inspection indicated context may be restored from headers. Audit provenance, trust boundaries and spoofing protection. |
| Example App | Existing Identity API using OpenIddict and ASP.NET Core Identity; Service A and Documents examples demonstrate role-to-permission mapping and typed scope validation. |
| Query filtering | No dedicated `PermissionFilter` was found in the earlier search; inspect current persistence capabilities rather than assuming absence. |

Relevant starting points: `src/NEvo.Authorization`, `src/NEvo.Web.Authorization`, `src/NEvo.Messaging.Authorization`, `examples/ExampleApp`, `docs/usage/authorization.md`, `docs/development/message-context.md`, `docs/development/extension-points.md`, `docs/project/known-issues.md`.

The existing mapper is important: it attempts to bridge externally represented access and a domain-friendly typed model. Preserve that intent, but reassess whether role-to-permission mapping and scope-to-domain mapping should remain the same mechanism. SpecFlow's explicit execution contexts and project/workspace boundaries are conceptual inspiration, not a tenant implementation to copy.

## 4. Logical responsibilities

These are logical boundaries, not a package or microservice list.

| Responsibility | Purpose |
|---|---|
| Authentication / identity | Establish who is acting, validate credentials/tokens, manage accounts and sessions. |
| Execution context | Establish trusted subject, actor, tenant and relevant operation context. |
| Permission definition | Describe operations supported by an application or module. |
| Access management | Manage roles, grants, assignments, memberships and restrictions. |
| Access resolution | Obtain effective access for the current subject and context. |
| Authorization | Evaluate whether an operation or resource is allowed. |
| Data enforcement | Restrict reads and writes to authorized resources. |
| Tenant isolation | Enforce the tenant boundary independently of ordinary permission grants. |
| Federation / provisioning | Connect external identities and manage their lifecycle. |

Authentication and access resolution are distinct steps, but need not be distinct network calls or physical services. Access may be resolved lazily. Identity alone does not establish tenant membership or business access.

## 5. Authorization model: alternatives and preferred direction

We considered permission-centric (ABP-like), policy-centric (ASP.NET Core-like), resource/action-centric (AWS/Cedar-like), and relationship-centric (OpenFGA-like) approaches. ABP's developer-facing permission definitions and central administration are attractive. Resource-aware evaluation is necessary for scoped data access. Policies are useful for custom conditions. Relationship-based engines may be supported later through adapters rather than recreated inside Nevo.

Preferred direction: a permission-centric developer experience with resource-aware enforcement and extensible policies. Do not assume a particular evaluator interface or a universal subject/action/resource/context object has already been approved. The framework should not mandate RBAC; IAM may provide RBAC as its standard management model.

### Vocabulary and semantics

- Permission definition: stable identifier and metadata describing an operation, e.g. `invoices.read`.
- Grant: authorization to perform a permission, potentially restricted by scope or conditions.
- Role: named grouping of permissions or grants; a management convenience, not a prerequisite for authorization.
- Assignment: association of a subject or group with a role or grant, potentially in a tenant or other scope.
- Scope: restriction on applicable resources; not the same as OAuth scope.
- Tenant: isolation boundary and execution context, not merely another ordinary permission scope.
- Effective access: access derived from all applicable assignments, direct grants and policies.

Alternatives for scoped RBAC: scope only on role assignment (simple but coarse); scope per permission (granular but harder to administer); hybrid (role assignment restrictions plus permission-specific restrictions and direct grants). The hybrid direction was preferred but its composition semantics remain open. Within one assignment, restrictions should not accidentally broaden one another. Across grants, additive union is a candidate default, not an approved universal rule. Explicit deny, inheritance, delegation, wildcard semantics, empty versus unrestricted scope, conflict resolution and condition evaluation require deliberate design. Default deny and tenant isolation are non-negotiable safety properties.

## 6. Developer experience — design from the consumer backwards

The desired outcome is that business handlers express the operation they need and use a typed access context without knowing whether grants came from claims, configuration, a database, IAM or a projection.

Consider three definition styles: string constants (simple and interoperable but weak typing), typed permission objects (strong typing and convenient direct use), and permission types (attractive for generic attributes and typed scopes). Compare ergonomics, discovery, compiler constraints and compatibility with existing Nevo patterns. Attributes, definition providers and manifest-first definitions are also possible authoring mechanisms. A single authoritative definition should avoid duplicated hand-maintained metadata.

Illustrative only (not existing or approved API):

```csharp
[RequirePermission<ReadInvoices>]
public record GetInvoices : IQuery;

var access = await authorization.GetAccessAsync<ReadInvoices>();
return await access.Filter(db.Invoices).ToListAsync(ct);
```

A typed access object is attractive because access can be resolved once and reused for filtering, point checks and scope inspection. Compare it with explicit context arguments and scoped DI. Do not hide user resolution in IQueryable extensions via a service locator or HttpContext. The authorization context should be explicitly available to handlers and ordinary services. Resolve async access before composing a synchronous query expression. Check actual C# generic inference constraints; examples are pseudocode.

### Required consumer scenarios

Use a common Invoice module to demonstrate all scenarios, ideally without changing business handlers between access providers.

| Scenario | Expected behavior |
|---|---|
| Message-level authorization | Reject an operation when its required permission is absent. |
| Handler-level authorization | Support handler-specific requirements and define composition with message requirements. |
| Direct code | Allow checks outside messaging, using a trusted execution/authorization context. |
| List/query | Apply permission-specific resource restrictions before materialization, pagination and aggregation. |
| Read by ID | Restrict the lookup itself or enforce equivalent resource checks without leaking existence. |
| Create | Check the proposed target scope before persistence. |
| Update | Check update permission on the existing resource; also validate the destination if scope-bearing fields change. |
| Delete | Enforce delete access, not merely read access. |
| Custom rule | Support conditions such as approval limits or ownership that cannot be expressed as a simple scope. |
| Tenant isolation | Apply independently to all applicable reads and writes, including background processing. |

Example: an accountant in tenant T1 can read companies A and B, create/update in A, approve in B, and cannot delete. Another tenant's grants must not influence T1. Demonstrate point and collection checks with equivalent semantics. If a provider cannot produce a safe query filter, fail explicitly rather than returning an unrestricted query. Consider bulk writes, raw SQL, tracking, bypass APIs and time-of-check/time-of-use issues.

### The mapper / glue question

Separate role-to-permission mapping (needed for local RBAC or external role mapping, not inherently needed in business modules when IAM supplies effective grants) from scope-to-resource binding (still needed to translate a generic scope into domain fields or predicates). A declarative binding may cover common cases, e.g. CompanyId on a scope mapped to an invoice's company; custom code remains necessary for richer rules. Evaluate whether one binding can safely support both point checks and query translation. Do not force arbitrary domain rules into IAM or a generic expression language.

## 7. Tenant model and evolution

Support tenantless applications, single-organization applications with business scopes, multi-tenant SaaS and enterprise hierarchies. Tenant isolation is independent of ordinary authorization: a broad grant must not silently cross tenants. Cross-tenant administration requires explicit trusted context and dedicated authorization.

Tenant context potentially affects persistence, messaging, cache keys, jobs, auditing, configuration and later quotas. Do not make all these capabilities mandatory. A dedicated tenant context was preferred over representing tenants solely as permission scopes; a generalized isolation context was considered but may over-abstract. Decide whether existing Nevo context mechanisms can support this cleanly. Domain scopes such as company, project, warehouse and customer remain application-defined. An external identity provider's tenant is not necessarily a Nevo application tenant.

## 8. Authentication and access distribution

Logical execution: authenticate -> establish trusted execution context -> resolve access (possibly lazily) -> authorize message/handler -> enforce resource/data restrictions. Review existing pipeline ordering, including transactions, retries, inbox and context propagation. Internal messages and background jobs need explicit trusted subject/actor semantics; do not blindly trust serialized identity headers or replay stale access indefinitely.

JWTs should primarily carry identity and protocol claims, not an unbounded permission graph. Validate issuer, audience, signature, expiry and relevant token/client constraints. OAuth scopes describe delegated API access; domain permissions and data scopes are separate. Tenant claims may be useful for tenant-bound tokens; request-selected tenants must be validated.

| Access source | Benefits | Costs / risks |
|---|---|---|
| Claims/local configuration | Simple, no remote access call; suitable for small apps | Token growth, stale grants, limited dynamic management |
| Remote IAM | Central current access, straightforward contract | Latency and availability dependency |
| Remote IAM + cache | Reduced calls, practical centralized deployment | Revocation lag, invalidation and outage policy |
| Local distributed projection | No normal per-request IAM dependency, scalable | Eventual consistency, bootstrap, ordering, replay and rebuild |
| External decision engine | Specialized policy/relationship capabilities | Point decisions alone may not support collection filtering |

Preferred first candidates: local/claims access and remote access with optional caching. Distributed projections are an evolution path, not mandatory first-release infrastructure. Compare effective-grant retrieval versus central allow/deny decisions; grants are attractive for typed filtering, but may be insufficient for dynamic relationship/condition policies. Consider a hybrid without forcing every provider into unsupported semantics.

Illustrative language-neutral access response: subject ID, tenant ID, application/module identifier, access revision, and grants containing stable permission IDs and scope values. No CLR type names. Minimize returned data to the consuming application's needs. Define service authentication, delegation, audience, tenant validation, cache partitioning, expiry, invalidation and failure behavior. A cache miss or unavailable provider must not become an allow decision. Explicitly define revocation freshness and the security/availability trade-off for cached access.

## 9. Permission discovery and ownership

Separate local Permission Registry (framework capability) from central Permission Catalog (IAM capability). The registry knows definitions supported by the running module; the catalog is a durable administrative view of registered definitions. IAM owns role definitions, assignments and effective access, not the meaning of business operations.

| Information | Owner |
|---|---|
| Permission IDs and operation metadata | Business module |
| Cross-module default role archetypes | Application composition / product configuration |
| Managed and custom roles, assignments | IAM |
| Scope semantics and domain data | Relevant business module |
| Tenant membership | IAM or explicitly designated tenant authority |

Local discovery alternatives: explicit registration, controlled assembly scanning, attributes, definition providers, source generation. Prefer predictable registration and discovery; avoid uncontrolled scanning of all loaded assemblies. Central discovery alternatives:

| Option | Assessment |
|---|---|
| In-process registry import | Natural for embedded IAM |
| Deployment manifest | Deterministic, no live module dependency; preferred production candidate |
| Authenticated self-registration | Convenient install-and-work experience; requires ownership and lifecycle controls |
| Events | Useful for distributed systems, adds broker and consistency concerns |
| IAM polling business endpoints | Creates availability coupling; not preferred |
| Shared database | Simple in one deployment but couples independently deployed services; not default |
| Manual entry | Useful escape hatch, risks drift |

Manifest illustration (not a selected schema or format):

```yaml
module: invoices
permissions:
  - id: invoices.read
    name: Read invoices
    scopes: [company]
  - id: invoices.create
    name: Create invoices
    scopes: [company]
```

Prefer one source of truth, potentially exporting from typed definitions. Evaluate JSON/YAML, CLI or deployment integration only during solution design. Define namespace ownership, authenticated registration, idempotency, versioning, collisions, rolling deployments, rename/deprecation/removal and rollback. Never auto-grant newly discovered permissions. A module being offline must not delete its catalog entries. IAM must remain usable when business modules are offline.

### Roles and scope discovery

Distinguish IAM system roles, application-provided role archetypes (e.g. Account Manager containing invoices.read and customers.read), and administrator-created roles. Decide whether application roles are managed, editable templates or both; define update semantics so a deployment cannot unexpectedly escalate existing assignments.

IAM needs enough scope metadata to administer assignments but should not copy entire domain models. A company or project identifier may need a display name and selectable values. Compare static values, generic authenticated lookup contracts, imported metadata and projections. Live lookup may be acceptable for choosing new values but must not be required for ordinary authorization or managing existing assignments. Define tenant-aware lookup authorization, stale/deleted values and validation. Scope discovery remains unresolved and should not become an accidental circular runtime dependency.

## 10. IAM composition and deployment

Preferred direction: reusable IAM modules and a standalone host composed from those same modules, not two implementations. Logical responsibilities include Identity Management, OAuth/OIDC, Permission Catalog, Role Management, Access Management, Application/Client Management, optional Tenant Management, Federation, Provisioning and Audit. Module does not imply NuGet package or microservice. Package boundaries should follow real dependencies and consumer needs.

Illustrative composition:

```csharp
builder.Services.AddNevoIam(options =>
{
    options.AddIdentity();
    options.AddOpenIddict();
    options.AddPermissionCatalog();
    options.AddRoleManagement();
    options.AddAccessManagement();
});
// Optional tenant/federation capabilities
app.MapNevoIam();
```

The standalone server could be a thin ASP.NET Core host and a ready-to-run container image. Embedded IAM uses local registry synchronization and in-process access resolution; standalone IAM uses remote contracts. An application using an external IdP may only need access management, not our OAuth server. Verify feasibility of independent composition, host authentication schemes, endpoint routing, persistence and migrations rather than assuming registration alone is sufficient.

Framework must not depend on IAM; IAM depends on framework. IAM authorizes its own management operations through a local provider, not HTTP calls to itself. Define secure initial administrator bootstrap and recovery, avoiding default credentials and self-escalation.

### Storage and infrastructure

Do not create a separate Permission Catalog Service by default. Local definitions can live in memory; central catalog, roles and assignments should use durable IAM persistence. Redis/key-value storage is more compelling for effective-access caching or optional projections than for a small catalog. No Redis or broker should be required for a simple application. Evaluate storage and consistency using existing Nevo persistence capabilities; no particular database or key-value abstraction is mandated.

## 11. Identity and external federation

Use existing OpenIddict direction for OAuth/OIDC and ASP.NET Core Identity for account security. Verify supported versions and current Example App implementation. Keep domain roles independent from ASP.NET IdentityRole if its semantics cannot express scoped access. Avoid implementing protocol/security primitives ourselves.

Identity federation is not the same as user synchronization. Preferred model: Nevo IAM can broker OIDC login to Entra ID, Keycloak or another IdP, link a verified external identity to a stable local subject, and issue its own application token. Direct trust of external tokens with local access resolution is another deployment option to evaluate. Do not require full directory synchronization.

Separate local User, External Identity and Tenant Membership. Link external identities using verified issuer and subject (or a provider-specific stable identifier with documented semantics), never automatic email matching. External tenant and application tenant may have many-to-many mappings. Tenant-specific federation configuration must be trusted and validated.

| Provisioning model | Behavior / trade-off |
|---|---|
| Manual / invitation | Preconfigure users and access; secure invitation redemption and identity linking required |
| Just-in-time (JIT) | Create local profile on first permitted login; no implicit business access |
| External group/role mapping | Map stable external group/role IDs to local roles; define source ownership, refresh, removal and overage handling |
| SCIM 2.0 | Standard enterprise user/group lifecycle provisioning; later extension candidate |
| Provider-specific directory sync | May solve special needs, but avoid mandatory Microsoft Graph or vendor coupling |

JIT plus local access management and standard OIDC federation are preferred initial candidates; invitations, group mapping and SCIM sequencing is not approved. External deactivation does not automatically revoke local sessions or tokens. Define session lifetime, refresh checks, deprovisioning, local account disablement, cache invalidation and acceptable revocation latency. Group mapping must not preserve stale grants indefinitely. Entra Conditional Access/MFA at upstream login does not by itself guarantee ongoing local session compliance.

## 12. Security and operational requirements

- Use supported dependencies and standard OAuth/OIDC flows; prefer authorization code with PKCE and appropriate confidential-client/service flows. Do not retain password grant as a production default.
- Validate tokens and trust boundaries; manage durable signing/encryption keys, rotation, certificates and secrets. Define browser session/cookie/CSRF protections and account recovery/MFA baseline appropriate to risk.
- Prevent tenant escape, permission-name confusion, spoofed context, confused-deputy behavior, privilege escalation and insecure direct object access.
- Authorize management operations, including role changes and delegation; audit changes to access, identity and configuration without exposing credentials or unnecessary personal data.
- Establish dependency vulnerability monitoring, NuGet audit, secret scanning and relevant security tests. Consider SBOM and release hygiene in production readiness planning.
- Define failure modes, observability and revocation guarantees. Do not claim immediate revocation from JWT expiry, caching or asynchronous events alone.

## 13. Evolution and validation scenarios

The following are capability levels, not mandatory delivery slices:

1. Simple tenantless app: local definitions and access source, no IAM infrastructure.
2. Scoped application: typed permissions, resource checks and collection filtering.
3. Embedded IAM: local role/assignment management and registry integration.
4. Distributed IAM: standalone host, module catalog provisioning and remote access with optional cache.
5. SaaS: tenant isolation, memberships, per-tenant federation and optional distributed projections.
6. Future platform: delegated administration, entitlements, quotas, provisioning, metering and billing.

Validate the same Invoice use cases against at least local permissions, local RBAC, centralized scoped RBAC and a multi-tenant scenario. Include unauthorized list/read/create/update/delete, missing permission with matching scope, cross-tenant access, destination-scope changes, message context spoofing, provider failure, stale access, catalog version changes and IAM bootstrap. Demonstrate a non-.NET consumer can understand the protocol contracts without importing framework assemblies. Tests should be proportional to risk, with runnable reference examples rather than speculative infrastructure.

## 14. Decision ledger

| Topic | Status |
|---|---|
| Framework provides capabilities; IAM optional | Established direction |
| Full SaaS evolution without burdening small apps | Established requirement |
| .NET developer experience, language-neutral boundaries | Established requirement |
| OpenIddict + ASP.NET Core Identity; external IdPs optional | Preferred technology direction |
| Authentication separate from access resolution | Established conceptual direction |
| Typed domain-facing access context and filtering | Preferred direction |
| Tenant isolation separate from ordinary permissions | Preferred safety model; detailed semantics open |
| Local registry vs IAM catalog | Preferred direction |
| No separate catalog service or mandatory Redis | Preferred default |
| Embedded modules and standalone composed host | Preferred direction |
| IAM owns assignments; modules own definitions | Established ownership direction |
| Hybrid scoped RBAC, direct grants and composition | Candidate; semantics open |
| Discovery/provisioning protocol and schema | Open |
| Scope discovery and lifecycle | Open |
| Access grants vs decisions and external engine support | Open |
| Cache, projection and revocation guarantees | Open |
| Federation/provisioning delivery scope | Open |
| Package boundaries, persistence and migration strategy | Open |

## 15. Expected solution-planning output

Before implementation, produce a repository-grounded assessment and a coherent proposed solution. Explain how current Nevo concepts are retained, changed or retired; identify security defects separately from feature gaps. Present alternative models where decisions remain open, with consequences for simple apps, distributed systems and SaaS. Provide realistic developer-facing examples for message, handler, direct code and persistence access. Define ownership, trust boundaries, lifecycle and failure semantics, integration contracts, deployment composition and compatibility/migration approach. Propose a proportionate delivery scope and validation plan. Flag decisions requiring owner confirmation rather than silently selecting them.

This record intentionally does not prescribe final interfaces, package names, schemas, endpoints, database technology, implementation slices or a fixed release backlog. The earlier inspection was partial and historical; no runtime validation or fresh repository audit was performed while preparing this document. The solution agent must verify the baseline and challenge these proposals where evidence warrants it.
