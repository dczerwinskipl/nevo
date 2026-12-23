# Nevo Authorization & IAM — Developer Experience Design Workbook

**Status:** Companion to `nevo-iam-design-context.md`. Design evidence and candidate APIs, not an approved implementation contract. All snippets are illustrative C# or wire-format pseudocode unless explicitly identified as existing code. The solution agent must reconcile them with current Nevo conventions, compile representative examples, and explain deviations. Do not silently discard the examples or implement every alternative.

## 1. Design from the consumer backwards

The owner explicitly wants to start with the experience of the developer using Nevo, before settling internal interfaces, package boundaries or storage. The same invoice module should work in a small internal application, a modular monolith, a distributed ERP and a multi-tenant SaaS. Changing the access source should primarily change composition, not business handlers. Non-.NET consumers must be possible through language-neutral contracts; implementing their SDKs is out of scope.

Use these scenarios to compare candidate designs:

| Scenario | Identity | Access | Data boundary |
|---|---|---|---|
| Small internal app | Local or external | Static permissions or roles | None required |
| Single organization ERP | Local or external | Roles and company scopes | Company is a business scope |
| SaaS ERP | IAM or federated identity | Tenant-specific roles and grants | Tenant isolation plus company scope |
| Distributed enterprise | External IdP / IAM | Remote cached grants or local projections | Tenant and domain boundaries |

Do not force Redis, a broker, IAM, tenancy, quotas or billing into the first scenario.

## 2. Existing Nevo and the mapper question

Historical inspection at `3636ac9daaeb81098bfe7e6b57672d9d87f43ba8` identified `AuthDataScope`, `Role<T>`, `Permission<T>`, `IPermissionMapper<T>`, `IPermissionProvider<T>`, `ICurrentUser`, `UserContext`, `UserContextMiddleware`, and `AllowPermissionAttribute`. The provider currently takes roles and returns permissions:

```csharp
public interface IPermissionProvider<T> where T : AuthDataScope
{
    IEnumerable<IPermission> GetPermissions(IEnumerable<Role<T>> roles);
}
```

The existing ExampleApp SayHello example maps an admin role with a role scope to a typed permission and validates the message company against that scope. The Documents example has an approver mapper. This is useful evidence of the original intent: bridge external access data to a domain-friendly object. Verify the current repository before planning. Earlier inspection found a missing permission-name check in `ValidatePermissionMiddleware` and potentially unsafe context restoration from headers; both require explicit verification and security treatment.

The mapper actually covers two different concerns:

1. Role-to-permission expansion. Necessary for local RBAC or external role mapping, but unnecessary in each business service when IAM already supplies effective granular grants.
2. Scope-to-domain binding. Still necessary when a grant contains company identifiers and the domain obtains company through an invoice, customer, command or related entity. Prefer declarative typed binding for ordinary cases; retain custom code for complex cases.

Do not require every permission to have a bespoke mapper. Do not remove the extension point merely because IAM can expand roles.

## 3. Permission declaration alternatives

### A. ABP-like stable names and definition providers

```csharp
public static class InvoicePermissions
{
    public const string Read = "invoices.read";
    public const string Create = "invoices.create";
    public const string Update = "invoices.update";
    public const string Delete = "invoices.delete";
    public const string Approve = "invoices.approve";
}

public sealed class InvoicePermissionDefinitionProvider : IPermissionDefinitionProvider
{
    public void Define(IPermissionDefinitionContext context)
    {
        var group = context.AddGroup("invoices", "Invoices");
        group.AddPermission(InvoicePermissions.Read, "Read invoices");
        group.AddPermission(InvoicePermissions.Create, "Create invoices");
        group.AddPermission(InvoicePermissions.Delete, "Delete invoices");
    }
}
```

Advantages: familiar developer experience, simple wire identifiers, easy attributes. Drawback: scope type and metadata can drift from string usage unless validated.

### B. Typed permission descriptors

```csharp
public sealed record InvoiceScope(IReadOnlyCollection<Guid> CompanyIds);
public static class InvoicePermissions
{
    public static readonly Permission<InvoiceScope> Read = new("invoices.read");
    public static readonly Permission<InvoiceScope> Create = new("invoices.create");
    public static readonly Permission<InvoiceScope> Update = new("invoices.update");
    public static readonly Permission<InvoiceScope> Delete = new("invoices.delete");
}

await authorization.EnsureAsync(InvoicePermissions.Create, target);
```

Good direct-code ergonomics. Static objects cannot be passed directly as ordinary C# attribute arguments. Evaluate how message declarations reference descriptors without duplicating definitions.

### C. Permission as a type

```csharp
[Permission("invoices.read")]
public sealed class ReadInvoices : Permission<InvoiceScope> { }

[Permission("invoices.create")]
public sealed class CreateInvoices : Permission<InvoiceScope> { }

[RequirePermission<ReadInvoices>]
public record GetInvoices : IQuery;
```

Attractive for type-safe messaging and generic APIs. Costs: more types, discovery, stable identifiers must remain independent of CLR names. Generic attributes require compatible C# versions. The agent should compare A/B/C, including a hybrid provider and typed descriptors, rather than automatically choose C. Permissions without scopes must be equally easy to declare.

## 4. Registration and discovery experience

Candidate explicit registration and controlled assembly scanning:

```csharp
builder.Services.AddNevoAuthorization(options =>
{
    options.AddPermissionDefinitionProvider<InvoicePermissionDefinitionProvider>();
    // Alternative: discover providers/types in explicitly selected assemblies.
    options.AddPermissionsFromAssembly(typeof(InvoiceModule).Assembly);
});
```

Consider explicit registration, controlled scanning, attribute discovery and later source generation. Avoid indiscriminate scanning of every loaded assembly. Validate duplicate identifiers and incompatible scope definitions. Prefer a single declaration source for runtime and catalog export. ABP-style definition providers are a useful inspiration, not a dependency decision.

A local registry is available without IAM. It can expose metadata to an exporter, for example:

```sh
dotnet Invoice.Api.dll permissions export --format yaml
nevo-iam provision ./manifests/
```

These are candidate CLI experiences, not existing commands. Export should ideally not need a running HTTP server or database. Compare manifest-first and code-first approaches; avoid manually maintaining both.

## 5. Access context: where does WithPermission get the user?

The owner explicitly questioned implicit user context in query extensions. An IQueryable must not discover the current user through global state, a service locator or HttpContext. The execution context must be established at the boundary and made available explicitly or through correctly scoped DI.

```text
HTTP / message / background job
  -> authenticate and establish trusted identity
  -> resolve execution context (including tenant when enabled)
  -> resolve access (possibly lazy)
  -> message / handler authorization
  -> resource and collection authorization in business code
```

Candidate A, explicit context argument:

```csharp
return await db.Invoices
    .WithPermission<ReadInvoices>(authorization)
    .ToListAsync(ct);
```

Candidate B, authorization as entry point:

```csharp
return await authorization.Filter<ReadInvoices>(db.Invoices).ToListAsync(ct);
```

Candidate C, resolve a typed access object (particularly promising):

```csharp
var access = await authorization.GetAccessAsync<ReadInvoices>(ct);
return await access.Filter(db.Invoices).ToListAsync(ct);
// Other possible operations: access.IsAllowed(invoice), access.Scopes
```

Candidate D, descriptor-based call:

```csharp
var access = await authorization.GetAccessAsync(InvoicePermissions.Read, ct);
return await access.Filter(db.Invoices).ToListAsync(ct);
```

The first two generic examples are conceptual: C# does not allow partial explicit generic argument lists if a resource type must also be inferred. The typed access object or descriptor approach may solve this. Do not implement synchronous network access inside IQueryable composition. Resolve asynchronous access before constructing the expression. Compare active authorization context with passive UserContext plus a separate service. Scoped DI should support direct services outside messaging; verify actual handler injection conventions before selecting signatures.

## 6. Message and handler authorization

```csharp
[RequirePermission<ReadInvoices>]
public record GetInvoices : IQuery;

[RequirePermission<CreateInvoices>]
public record CreateInvoice(Guid CompanyId, decimal Amount) : ICommand;
```

A handler may impose additional requirements, conceptually:

```csharp
[RequirePermission<ApproveInvoices>]
public async Task Handle(ApproveInvoice command, CancellationToken ct)
{
    // Resource checks still needed.
}
```

Compare current `AllowPermissionAttribute` and candidate generic/non-generic declarations. Earlier Nevo supports message and handler method declarations with AND composition; verify current behavior. A permission presence check is not sufficient for scoped operations. A command containing the target scope can be validated early; an operation whose scope is only known after loading a resource needs a resource check. Define AND/OR explicitly; never allow a grant for another permission merely because its scope matches. Consider pipeline ordering relative to inbox, retry, transaction and event sourcing. No untrusted message header may manufacture identity or grants.

## 7. Worked example: simple organization and scoped SaaS

Assume Anna has read access to companies A and B, create/update access to A, approval access to B, and no delete access. In SaaS this is within tenant T1; membership in T2 does not grant access while operating in T1. In a simple application the same permissions may be unscoped. The following snippets intentionally focus on consumer behavior, not exact Nevo result types.

### List and single-resource reads

```csharp
var access = await authorization.GetAccessAsync<ReadInvoices>(ct);
var query = access.Filter(db.Invoices);
return await query.Where(x => x.Status == InvoiceStatus.Open)
    .OrderBy(x => x.Number).Skip(offset).Take(limit).ToListAsync(ct);
```

```csharp
var invoice = await access.Filter(db.Invoices)
    .SingleOrDefaultAsync(x => x.Id == id, ct);
```

Filter before pagination, counts, aggregation and materialization. No grants means no rows (or explicit denial according to endpoint policy). Decide whether missing/inaccessible resource returns 404 or 403 without leaking existence. Do not load all records and filter in memory by default.

### Create

```csharp
var target = new InvoiceTarget(command.CompanyId);
await authorization.EnsureAsync<CreateInvoices>(target, ct);
var invoice = Invoice.Create(command.CompanyId, command.Amount);
db.Invoices.Add(invoice);
```

Validate authoritative scope values, not merely user-supplied tenant identifiers. A user with read permission cannot create. If a target is derived from a related customer, resolve it from trusted data.

### Update

```csharp
var access = await authorization.GetAccessAsync<UpdateInvoices>(ct);
var invoice = await access.Filter(db.Invoices)
    .SingleOrDefaultAsync(x => x.Id == command.Id, ct);
// Handle inaccessible/missing resource.
await authorization.EnsureAsync<UpdateInvoices>(
    new InvoiceTarget(command.NewCompanyId), ct);
invoice.ChangeCompany(command.NewCompanyId);
```

Check the existing resource and destination when changing ownership/scope. Define transaction/concurrency guarantees so the checked scope cannot change unnoticed before persistence. A read filter is not an update authorization filter.

### Delete

```csharp
var access = await authorization.GetAccessAsync<DeleteInvoices>(ct);
var invoice = await access.Filter(db.Invoices)
    .SingleOrDefaultAsync(x => x.Id == command.Id, ct);
// Handle inaccessible/missing resource.
db.Invoices.Remove(invoice);
```

Bulk update/delete, raw SQL and alternate repositories require explicit treatment. EF query filters alone do not secure every write path.

### Approve and domain rules

```csharp
await authorization.EnsureAsync<ApproveInvoices>(invoice, ct);
invoice.Approve();
```

A maximum approval amount (e.g. PLN 10,000) might be a grant parameter, an authorization policy or a domain invariant. Compare these options; do not encode all business rules in IAM. Approval status and accounting invariants belong to the domain. Test a user with read A, delete B, and approval only below a threshold.

## 8. Declarative scope-to-domain glue

The proposed common-case mapping experience:

```csharp
permissions.For<Invoice, InvoiceScope>()
    .Map(scope => scope.CompanyIds, invoice => invoice.Customer.CompanyId);

permissions.For<CreateInvoice, InvoiceScope>()
    .Map(scope => scope.CompanyIds, command => command.CompanyId);
```

The mapping must define membership semantics, not just match property names. Compare explicit expressions, conventions, attributes and custom validators. Ideally the same semantic binding produces both a point check and a provider-translatable query predicate. For multiple grants, OR the allowed alternatives while preserving AND within each grant; do not independently union correlated dimensions and accidentally create a Cartesian product of access. For example `(company A, department X)` OR `(company B, department Y)` must not grant `(A,Y)`.

An earlier candidate interface was `IResourceAccessFilter<TResource>.GetFilterAsync(action, ct)` returning `Expression<Func<TResource,bool>>`. Another was `IPermissionFilter<Invoice, InvoiceScope>`. These are alternatives, not requirements. Evaluate EF translation, nested navigation, empty scopes, explicit unrestricted grants, null values, custom predicates and providers unable to express collection filters. Unsupported filtering must fail closed, not silently return all rows. Keep core authorization independent of EF; persistence integration is optional. Compare explicit query filters against permission-aware repositories and automatic enforcement; explain how forgotten filters are prevented or detected.

## 9. Tenant context is not just another permission scope

```text
Identity: user-123
Current tenant: T1
Grant: invoices.read -> companies A, B
Grant: invoices.create -> company A
```

Tenant isolation is an independent invariant when tenancy is enabled. Company/project/department are domain-defined scopes. A non-tenant app should not need a dummy tenant. A single-organization ERP can have company scopes without tenancy. Tenant resolution must verify membership and provenance. Tenant context should propagate through persistence, messages, jobs, cache keys and audit. Compare dedicated tenant context with a more general isolation context, but avoid premature universal abstraction. Cross-tenant administration requires explicit authority and audit. SpecFlow project/workspace context is conceptual inspiration, not a model to copy.

## 10. Effective grants and role ownership

Compare role assignment scope, per-permission scope and a hybrid. Preferred direction: optional roles as reusable bundles, scoped role assignments plus direct grants, normalized effective grants with provenance. Multiple grants generally add access; explicit deny, inheritance, delegation and scope intersection rules remain open. No implicit wildcard for absent or malformed scope.

```yaml
role: account-manager
name: Account Manager
permissions:
  - invoices.read
  - invoices.create
  - customers.read
```

```yaml
assignment:
  subject: user-123
  role: account-manager
  tenant: tenant-456
  scope:
    companyIds: [A, B]
```

Role archetypes belong to application composition, not individual invoice/customer modules. IAM owns managed roles and assignments; distinguish product-managed roles from editable templates and administrator-created roles. System roles require secure bootstrap. Adding a permission to a catalog must not automatically grant it to existing users. Role changes must have explicit semantics and audit.

## 11. Integration and registration of access sources

Candidate composition APIs discussed:

```csharp
builder.Services.AddNevoAuthorization(options =>
{
    options.UseClaimsPermissions(); // simple application
    // OR options.UseRemotePermissions(...);
    // OR options.UseDistributedPermissions(...);
    // OR options.UsePermissionProvider<CustomProvider>();
});
```

Earlier local static RBAC example: role `Accountant` maps to read/create permissions in application configuration. Central IAM example: `IamPermissionProvider` returns effective grants directly, no role mapper in Invoice Service. Do not require a separate package for every option. Evaluate remote provider plus optional memory/Redis cache as a preferred central IAM default; projections are an evolution path. Claims remain a supported simple strategy. An external decision engine may return decisions rather than grants, but collection filtering needs an explicit capability. Authentication and access resolution are separate logical steps, not necessarily separate network calls.

```json
{
  "sub": "user-123",
  "iss": "https://identity.example.com",
  "aud": "invoice-api",
  "tenant_id": "tenant-456",
  "scope": "erp-api",
  "exp": 1797850000
}
```

OAuth scope is not permission data scope. Avoid large JWTs containing every permission and every company identifier. Tenant claim is optional depending on token model. Validate issuer, audience, signature, expiry, client and tenant context as applicable.

Candidate effective access response:

```json
{
  "subjectId": "user-123",
  "tenantId": "tenant-456",
  "application": "erp",
  "module": "invoices",
  "revision": 42,
  "grants": [
    {"permission": "invoices.read", "scope": {"companyIds": ["A", "B"]}},
    {"permission": "invoices.create", "scope": {"companyIds": ["A"]}}
  ]
}
```

This is illustrative, not a finalized protocol. Define service authentication, subject delegation, audience/module restrictions, schema evolution, cache keys (including issuer/subject, tenant, application/module and relevant context), expiry, revocation and outage policy. A Redis key like `access:user-123:tenant-456:invoices` is shorthand, not a complete safe key. Distinguish no grants from unavailable provider. Never fall back to allow. For projections define bootstrap, ordering, replay, reconciliation and freshness bounds. Prefer one consistent access snapshot per operation where appropriate.

## 12. Registry, catalog and provisioning

```yaml
schemaVersion: 1
application: erp
module: invoices
version: 1.0.0
permissions:
  - id: invoices.read
    name: Read invoices
    scopes: [company]
  - id: invoices.create
    name: Create invoices
    scopes: [company]
  - id: invoices.delete
    name: Delete invoices
    scopes: [company]
```

Local registry: in-memory definitions, no IAM required. Central catalog: persistent IAM component, not a mandatory separate service. Embedded deployment can synchronize in-process; distributed deployment can provision manifests, self-register through authenticated API or publish events. Prefer controlled deployment provisioning for production and convenient self-registration as a candidate. Compare polling, shared DB and manual definitions; these were less attractive because of coupling or drift. IAM must be usable while business services are offline. Handle idempotency, namespace ownership, conflicting definitions, deprecation, renames, rolling upgrades and downgrades. Never delete permissions merely because a service is offline.

Scope definitions and scope values differ: IAM may know that `company` is a scope but not own company entities. Consider generic scope discovery returning stable IDs and display names from authoritative sources, with tenant-aware authorization. Compare lookup APIs, local projections and manually configured values. Ordinary access resolution should not require live domain lookups. Define stale/deleted scope behavior. Do not replicate entire business databases into IAM.

## 13. Composable IAM: actual registration experience discussed

Embedded host candidate:

```csharp
builder.Services.AddNevoIam(options =>
{
    options.AddIdentity();
    options.AddOpenIddict();
    options.AddPermissionCatalog();
    options.AddRoleManagement();
    options.AddAccessManagement();
    // Optional capabilities:
    options.AddTenantManagement();
    options.AddExternalIdentityProviders();
    options.AddAudit();
});
var app = builder.Build();
app.MapNevoIam();
```

Standalone host candidate:

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddNevoIam(options =>
{
    options.AddIdentity();
    options.AddOpenIddict();
    options.AddPermissionCatalog();
    options.AddRoleManagement();
    options.AddAccessManagement();
    options.AddTenantManagement();
});
var app = builder.Build();
app.MapNevoIam();
app.Run();
```

Same modules, different composition and adapters. A ready Docker image is a possible distribution, not a separate implementation. A custom host should be possible. An organization using Entra directly may only need access management and external identity mapping, not our OAuth server. Logical modules need not each be NuGet packages. Explicit dependencies are allowed; avoid cyclic dependencies and misleading independent registration of modules that cannot function alone. Security-critical audit and account protections must not accidentally become optional through the sample API.

Use OpenIddict and ASP.NET Core Identity as preferred foundations. Do not use IdentityRole as the mandatory domain role model. IAM itself consumes Nevo authorization using a local provider, not HTTP to itself. Bootstrap first administrator through a controlled process. Framework does not depend on IAM.

## 14. External identity and management experience

Federation flow: user -> Nevo IAM -> Entra/Keycloak via OIDC -> verified external identity -> local user and tenant membership -> Nevo token -> business API -> access resolution. Alternatively evaluate direct external token acceptance for deployments without our identity server. Separate User, ExternalIdentity (issuer + subject), TenantMembership and RoleAssignment. Do not link by email alone. Entra tenant is not necessarily application tenant.

Compare JIT provisioning (no automatic grants), invitation-based linking, external group/app-role mapping and SCIM lifecycle provisioning. Example mapping `ERP-Accountants` stable group ID -> local Accountant role scoped to the configured tenant. Account disablement in external IdP does not automatically revoke local sessions or cached grants. Define revalidation, refresh/session invalidation and group removal semantics. Microsoft Graph is not mandatory for basic OIDC federation; group overage and lifecycle integration require further design. SCIM is a later enterprise candidate, not an MVP commitment.

Management UI should dynamically render catalog groups and permissions, allow role creation/editing and scoped assignments, show source/provenance and audit. Example Account Manager contains invoices.read/create and customers.read/create. Scope selectors use declared scope metadata and authoritative values. Prevent administrators from escalating beyond delegated authority. No dependency on invoice CLR types.

## 15. Solution agent deliverables and comparison gates

Before proposing implementation, inspect current Nevo authorization, messaging, persistence, ExampleApp Identity and Documents/ServiceA examples. Compare ABP-style permission definitions, ASP.NET Core policies, resource-centric models (AWS/Cedar), and optional external engines (OPA/OpenFGA) at the level relevant to developer experience. No need to clone these products. Document what can be preserved and what must change.

Provide a coherent proposed API, with compilable representative examples for registration, unscoped and scoped declaration, message and handler checks, direct service use, list/single reads, create/update/delete, scope-changing updates, tenant isolation, local role mapping, remote access and embedded/standalone IAM composition. Show the same business handler under at least local and remote access sources. Explain every material deviation from this workbook. Include permission catalog export/import and external identity scenarios. Identify package/dependency implications, migration from existing mapper model, security invariants, test strategy and incremental delivery boundaries. Separate design decisions from implementation tasks. Do not treat all future SaaS capabilities as first-release scope.

Open decisions: exact permission representation; grant and scope algebra; point/filter equivalence; context lifetime and injection; enforcement against omitted filters; role/template ownership; discovery and versioning; remote protocol; cache/revocation guarantees; tenant context abstraction; federation lifecycle; module/package boundaries. The examples deliberately expose these choices rather than resolve them by fiat.
