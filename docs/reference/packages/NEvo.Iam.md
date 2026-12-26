---
id: packages.nevo-iam
type: reference
title: NEvo.Iam
status: draft
dependencies:
  - NEvo.Authorization
  - NEvo.Messaging.Cqrs
  - NEvo.EntityFramework
  - NEvo.Transactions
  - NEvo.Audit
  - NEvo.Audit.EntityFramework
  - NEvo.Messaging.Audit
summary: >
  Composable Identity and Access Management: the single IamDbContext persistence and transaction
  boundary, audited through NEvo.Audit (log of store "nevo-iam", schema iam) with the IAM protocol rules
  as one write exemption; the permission catalog, roles and templates, the authorized and audited
  management commands and queries with anti-escalation, and the bootstrap and recovery runs.
read_when:
  - managing roles, assignments and grants through the IAM commands and queries
  - approving an upgrade of the system role iam-administrator (Iam:SystemRoleUpgrade)
  - diagnosing a refused IAM command (anti-escalation, validation) or a failed bootstrap
  - configuring Iam:Bootstrap (administrator subject, nonce, bootstrap grants) or recovering lost administrators
  - inspecting the IAM persistence and transaction boundary (IamDbContext, store "nevo-iam")
  - inspecting the IAM rules on top of NEvo.Audit (RequireAuditedOperation, RejectRawSql, the protocol exemption)
  - diagnosing an AuditOperationRequiredException or AuditConfigurationException on IamDbContext
  - monitoring failure-audit writes (nevo-audit, store nevo-iam)
---

# NEvo.Iam

## Purpose

`NEvo.Iam` hosts IAM management for an application. It supplies the persistence and transaction boundary that
every IAM module builds on: one relational `IamDbContext`, one coordinator store (`"nevo-iam"`), and the security
audit, which is `NEvo.Audit` applied to that store. On this boundary it provides the permission catalog, roles and
role templates, the IAM access provider, the authorized management commands and queries, and the bootstrap run.

## Responsibilities

- **The single IAM persistence boundary.** `IamDbContext` (schema `iam`, no public entity sets) is the only
  context for IAM-managed state. Its model is composed from the registered `IIamModelContributor`s plus the
  append-only audit table (`ApplyNevoAudit(schema: "iam")`). The model cache key includes the contributor set,
  so hosts with and without a module get the right model. No navigation crosses modules; each module reads and
  writes only its own entities through its own internal stores.
- **Transaction ownership.** `NEvo.Transactions` owns every IAM transaction on `IamPersistence.StoreKey`; `NEvo.Iam`
  contains no transaction begin or commit, retry loop or outcome tree of its own, and the commit-ownership
  interceptor of `NEvo.EntityFramework` rejects a begin or commit the coordinator did not issue. Interactive and
  hosted IAM code runs through `IAuditedExecutor.ExecuteAsync` with a policy on store `"nevo-iam"`
  (**interactive flows pass `TransactionPolicy.RequiresNew`**); IAM handlers carry
  `[Audited("operation")]` and `[Transactional(StoreKey = IamPersistence.StoreKey)]`.
- **Audit is NEvo.Audit.** Operations, completeness (an operation that changed IAM state needs a record of its own),
  success events (`IAuditLog.Record(new AuditEvent(...))`), the final outcome, the failure writer, redaction,
  the health check and the counter are all described in [`NEvo.Audit`](NEvo.Audit.md),
  [`NEvo.Audit.EntityFramework`](NEvo.Audit.EntityFramework.md) and
  [`NEvo.Messaging.Audit`](NEvo.Messaging.Audit.md). IAM does not repeat them.

### What IAM adds to the audit log of `"nevo-iam"`

| Registration | Effect |
|---|---|
| `RequireAuditedOperation()` | Every write on `IamDbContext` needs an audited operation with an active coordinator transaction (admission rows 4, 6, 8); otherwise `AuditOperationRequiredException` before any SQL. A read-only factory instance is never enlisted, so it can never be written. |
| `RejectRawSql()` | `ExecuteSqlRaw`, `FromSqlQuery` and unknown command sources are rejected (`AuditConfigurationException`), inside and outside operations. |
| `AllowOutsideOperation<IamProtocolExemption>()` | The protocol rules, below. |
| no `RecordChangesOf` | IAM's events are explicit, so row 5 never blocks protocol bulk DML. |

There is one admission decision on `IamDbContext`, made by the `NEvo.Audit.EntityFramework` interceptors; NEvo.Iam
installs no interceptor of its own. Admission rejections are the generic ones (rows 5 and 8:
`AuditOperationRequiredException`, reason `operation-required`; rows 1–3: `AuditConfigurationException`).

Completeness is strict: no IAM entity is excluded from it. A change made inside an audited operation, including a change
of an OpenIddict token or authorization, needs that operation's own success record
(see [Completeness](NEvo.Iam.Identity.md)).

### The protocol exemption

`IamProtocolExemption` (admission row 7) holds the IAM protocol rules. It is consulted last and lifts only row 8:

- `AllowsSave`: only inside an `IamProtocolScope`, and only when every pending entry is an entity type annotated as
  protocol state (OpenIddict tokens and authorizations: issuance, redemption, rotation). A save is admitted as a whole.
- `AllowsCommand`: only for `ExecuteUpdate`/`ExecuteDelete` inside an active, unused `IamProtocolOperation` that the
  command matches; it consumes the single-use permit. The match is the leading tag
  `nevo-iam:protocol:<operation>:<table>`.
- Everything else under the protocol scope is rejected before SQL by row 8: management entities, Identity users, an
  untagged or mismatched command and a second command under a used permit. Audit rows and the failure writer are decided
  by rows 1–2 before the exemption is consulted.

`IamProtocolScope` (an `AsyncLocal` flag) and `IamProtocolOperation` (one permit for one command) are internal
primitives used by the identity module's OpenIddict stores. Application code cannot open them.

**Verified on EF Core 10.0.16** (see `PersistenceBoundaryTests`):
- EF reports `ExecuteUpdate` and `ExecuteDelete` through the distinct `CommandSource.ExecuteUpdate` and
  `CommandSource.ExecuteDelete` values on every execution, async and sync, including query-cache hits.
- `TagWith` is rendered as a leading SQL comment for `ExecuteDelete`, but the SQLite provider does **not** render it
  for `ExecuteUpdate`. A tagged protocol `ExecuteUpdate` on SQLite is therefore rejected (fail closed, decision 90bf2fef).
  The matching is unchanged; `NEvo.Iam.Identity` does not depend on it, because it issues no bulk DML (see
  [Revocation and pruning](NEvo.Iam.Identity.md#revocation-and-pruning)).

## Catalog, role templates, system role and access provider

**Registration.** `AddNevoAuthorization(a => a.UseNevoIam())` selects `IamAccessProvider` and registers the six IAM
permissions, all unscoped: `iam.catalog.read` (`ReadCatalog`), `iam.roles.read`, `iam.roles.manage`, `iam.access.read`,
`iam.access.manage` and `iam.audit.read`. They are the IAM management permissions, identified **by their defining type**
(not by id prefix; DEC-17), which bootstrap validation uses to refuse them in `Iam:Bootstrap:Grants`.
An internal hook (`IamBuilder.AddManagementPermission<T>()`, visible to `NEvo.Iam.Identity` only) adds that module's
permissions to the set and to the `iam-administrator` template; it refuses a scoped definition or one from another
assembly. Startup fails (`AuthorizationConfigurationException`) unless the permission registry holds each management
permission from its IAM definition, so call `UseNevoIam()` and never define those ids elsewhere.
`Iam:ApplicationSource` (`IamOptions.ApplicationSource`, default `default`) is this host's catalog source id.

`UseNevoIam()` is the **only** registration of the provider: its constructor is internal. Startup fails
(`AuthorizationConfigurationException`) when an IAM management permission is registered and the active `IAccessProvider`
is another one, for example local roles or a custom provider, because it would grant the permission without the MFA rule
below.

### Management access needs MFA

`IamAccessProvider` withholds every IAM management permission from an identity that did not prove MFA, from the first
request after the grant. The rule is always on and has no option. Business permissions are not affected.

**The proof** is the claim `amr` = `mfa` in `ExecutionIdentity.ActorClaims`, also under the name the .NET JWT handler maps
it to by default, `http://schemas.microsoft.com/claims/authnmethodsreferences`. `acr` is not read. At least one identity
of the principal must be authenticated, and **every** authenticated one must carry the claim, so merged authentication
schemes cannot lend one user's proof to another.

| Execution identity | Management permissions |
|---|---|
| A user, no other subject | Only with the proof |
| A user without claims (a job or a test that names only the id) | Withheld |
| Delegated, with a user as the subject | Withheld: the claims describe the actor |
| Delegated from a user to a service or system subject | Only when the actor proved MFA |
| A service (client credentials) or `system`, with no user involved | Not affected |
| Any identity in Development (`IHostEnvironment.IsDevelopment()`) | Not affected |

Without a registered `IHostEnvironment` the host counts as production. Bootstrap and startup synchronization write
directly and are not affected.

- **External identity providers** must send `amr` with `mfa`, or the host must map their claim to it where it validates the
  token. Otherwise users get no management access.
- **The result** is the ordinary `PermissionDeniedException` (403) with its denial audit record, and an `Information` log
  saying that management access was withheld because the identity has no MFA.
- **Stored access is not filtered:** `GetSubjectAccess` still shows the management permissions, and anti-escalation still
  counts them for the account being changed.

**Management entities** (internal, schema `iam`, contributed through `IIamModelContributor`): `CatalogPermissions`,
`IamRoles`, `IamRolePermissions`, `RoleTemplateProposals`, `RoleAssignments`, `DirectGrants`, `BootstrapRuns`. The host
generates and applies the migrations of `IamDbContext`; NEvo.Iam ships none. For generation (`dotnet ef migrations add`,
package `Microsoft.EntityFrameworkCore.Design` in the host) supply a design-time factory that composes `AddNevoIam`, so
the model has the registered contributors:

```csharp
public sealed class IamDesignTimeFactory : IDesignTimeDbContextFactory<IamDbContext>
{
    public IamDbContext CreateDbContext(string[] args)
    {
        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddNevoIam(configuration, iam => iam.UseDbContext(o => o.UseSqlServer(
            configuration.GetConnectionString("Iam"),
            sql => sql.MigrationsAssembly(typeof(IamDesignTimeFactory).Assembly.GetName().Name))));
        return services.BuildServiceProvider().GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();
    }
}
```

**Set `MigrationsAssembly` to the assembly that holds the host's migrations**, in the factory and in the runtime
`UseDbContext` alike (see "Configuration" below). EF defaults to the assembly of `IamDbContext` (`NEvo.Iam`):
`dotnet ef` then fails with a migrations assembly mismatch and the runtime migrator finds no host migrations.
`IamMigrationTests` scaffolds a migration this way.

**Apply the migrations before the host starts.** Catalog synchronization queries the tables at startup, so the schema
must be complete by then. Run them in a deployment step (`dotnet ef database update`, or a migration bundle), or await
them before the host starts:

```csharp
var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<IamDbContext>().Database.MigrateAsync();

await app.RunAsync();   // the IAM hosted services start here
```

A background migration worker gives no completion guarantee, so do not use one to create the IAM schema.

`IamRoles` has a `Revision` column (see "Role concurrency" below). A host that already has IAM migrations adds it with its
next one: `bigint`, not null, default 0.

**Subject keys (DEC-15).** `SubjectKind` (`user`, `service`, `system`) and `SubjectId` are separate columns. In assignments, direct
grants and bootstrap runs the pair is a **non-unique** composite lookup index; a unique constraint only expresses a
record's own business identity (assignment id, grant id, bootstrap nonce, template and hash of a proposal). There is no
principal table, so one subject has many assignments and grants, and `user:x` and `service:x` never meet.

**Startup sync** (`IamCatalogSync`, a hosted service registered by `AddNevoIam`; services registered after it, such as
the bootstrap service, start after it completes). Each step is an audited operation (`IAuditedExecutor`, store
`"nevo-iam"`, `Required`) with one success record (`AuditRecord`, `Source = Operation`) per change:

| Operation | Does |
|---|---|
| `iam.catalog.sync` | Upserts the registry's descriptors by `(source, permission id)`, the descriptor hash being the version (`permission-added`, `permission-updated`, `permission-restored`). Permissions of **its own source** that are absent become `Missing` (`permission-missing`), never deleted; other sources are untouched. Idempotent, and it never grants anything. |
| `iam.role-templates.provision` | For each template (the application's `IamBuilder.AddRoleTemplate(id, name, r => r.Grants<T>())`, and the system template) it creates an editable role **only when no role has that template id** (`role.created-from-template`). When the template hash changed it writes a `RoleTemplateProposal` once per hash (`role-template.proposal-created`) and leaves the role unchanged. |

**Several hosts starting together (DEC-27, architecture §7e).** Hosts that start at the same moment read the same state and
insert the same rows, on a fresh database and also when a new version adds a permission or changes a template or a descriptor.
All of them start; none needs a restart, a delay or a one-at-a-time rollout. Migrations must still be complete before any
host starts (see above).

- **Order of writes.** Each step reads and decides first, then writes in one transaction: the inserts, **one row per save** in
  a fixed key order (the system role first, then by id; a new role's permission rows follow in a separate save), then the
  catalog updates in one save that contains only them, then the audit records in a last save. `CatalogPermission.DescriptorHash`
  and `Status` are concurrency tokens, so two hosts updating one row conflict (no column is added).
- **Bounded repeat.** After a **recognized** conflict the complete synchronization (catalog, then templates) runs again, from
  the start, in new DI scopes, contexts and transactions, against fresh state. At most **5 attempts** in total (an internal
  constant, not an option), no delay. A step that already committed finds nothing to do and writes nothing. This is separate
  from the transaction coordinator's retry of transient failures, and it changes no isolation level or lock.
- **Recognition**, decided only after the attempt has rolled back completely, without provider error codes: a failed insert of
  one catalog permission, role or proposal is a conflict only when a new read-only context finds a row with **that row's own
  key** (no other planned key is looked at); the update save's `DbUpdateConcurrencyException` is always a conflict. Everything
  else is never one: a new role's permission rows, the audit save, another error of the update save, the commit, a read,
  cancellation. Such a failure fails the host start at once, with that error as the cause; so does the last attempt, with the
  database error of that attempt (never an internal carrier exception).
- **Audit.** Each change has exactly one success record, from the host that made it. Each lost attempt leaves one `Failed`
  record of its operation: reason `database-error` for an insert, `concurrency-conflict` for an update. These records are
  expected when hosts start together; they are not a sign of a fault. An Information log names the operation, the attempt and
  the repeat.

Apart from that, a failed step fails the host start and the following step does not run.

**System role `iam-administrator`.** Provisioned from NEvo.Iam's system template by the same sync, holding only the IAM
management permissions, unscoped; created once, and a changed definition becomes an audited proposal. It cannot be
deleted or demoted: `IamDbContext` throws `IamSystemRoleException` (reason `system-role-protected`) on `SaveChanges`,
also for a detached stub, because the reserved role id is protected whatever values the entry carries.
Holding it neither exempts from anti-escalation nor grants business permissions.

### Upgrading the system role

A module can add IAM management permissions to the definition of `iam-administrator`. On an existing database the
synchronization only proposes that change, and nobody can apply the proposal by command, because no one holds the added
permissions yet. The host operator approves it in configuration (DEC-26, architecture §7e).

**This changes the role's definition: every current holder of `iam-administrator` gets the new permissions.** No assignment
is created, changed or restored, so a revoked administrator stays revoked. Business permissions are never granted this way,
and application role templates still need an administrator.

1. **Find the version.** While an upgrade is pending, every start logs one Warning with the version (64 hex characters, the
   hash of the definition's display name and sorted permission ids), the permissions it adds and removes, and the setting
   name. The audit record `iam.role-template.proposal-created` of `iam-administrator` has the same version. The same build
   gives the same version in every environment, so a staging start shows the one for production.
2. **Approve it** and restart:

   ```json
   { "Iam": { "SystemRoleUpgrade": "<version>" } }
   ```

3. **Verify.** The audit log has one `iam.system-role.upgraded` record (operation `iam.system-role.upgrade`, actor
   `system:iam-system-role-upgrade`) with the proposal, the version, the previous version, the previous proposal status
   (`Pending` or `Dismissed`), the approval (setting name and approved version) and the added and removed ids. The proposal is
   `Applied` and `GetRoles` shows the new permissions.

The upgrade (`IamSystemRoleUpgrade`, a startup step after the synchronization and before the bootstrap) applies only when
the setting equals the version of **this host's own** definition:

| State | Result |
|---|---|
| The role already has this version, or its proposal is `Applied` | Nothing: no change, no record |
| The proposal is `Pending` or `Dismissed` | Applied. The approval names the version, so it supersedes a dismissal; the dismissal record stays |
| Unset, or another value, while an upgrade is pending | Nothing. The Warning says when the configured value does not match |
| A value that matches nothing, no pending upgrade | Nothing; an Information log |

A value that does not match never fails the start. **The approval is spent once applied:** restarts with the setting left
in place change nothing, and a later definition has another version and needs a new approval.

The permissions come from the host's own definition, never from the stored proposal. The change, the revision of the role,
the proposal status and the audit record commit or roll back together. A concurrent change of the role or the proposal
(an assignment, another host) is a conflict: the upgrade repeats completely, at most 5 attempts, each lost one leaving one
`Failed` / `concurrency-conflict` record. Any other failure fails the host start. `RoleTemplateProposal.Status` is a
concurrency token (no new column), so `ApplyRoleTemplateProposal` and `DismissRoleTemplateProposal` return
`Left(IamConcurrencyConflictException)` when the proposal was resolved after they read it.

**`IamAccessProvider`** (`Grants | SubjectResolution`) reads through its own read-only, non-tracking
`IamDbContext` from `IDbContextFactory<IamDbContext>`. That instance is not enlisted, so resolving access inside a
transaction on another store never enlists the IAM store; it costs a second pooled connection. It looks up assignments and
direct grants by both subject columns of the effective principal and returns raw roles, assignments and grants for
`GrantNormalizer`. A store failure is a `Left`, never an empty `Right`. For an identity without MFA it then removes the
IAM management permissions ([Management access needs MFA](#management-access-needs-mfa)).

### How access is computed

NEvo.Iam computes effective access in one place, the internal `IamEffectiveAccess`. Enforcement (`IamAccessProvider`),
inspection (`GetSubjectAccess`) and anti-escalation (`AssignRole`, `GrantPermission`, role edits and template proposals)
all take their `AccessSource` from it, and its `Evaluate` holds the only `GrantNormalizer` call in the package. One private
step, `Compose`, builds every source; it is the only place where NEvo.Iam may ever expand access (for example inherited
roles), so an expansion reaches every path. A source check in the tests fails if `GrantNormalizer.Normalize` or
`new AccessSource(` appears anywhere else. `CreateRole` and bootstrap do not use it. There is no public type, hook or
registration for it. Three invariants hold:

1. **Same semantics.** Enforcement, `GetSubjectAccess` and `Evaluate` of the stored access give equal grants.
2. **Candidate equals result.** The grants evaluated for a change are exactly what the subject gains on commit.
3. **Additive and monotone.** The access of a union of elements is the union of their access, and adding an element never
   removes a grant. This is why a candidate is checked alone and a revocation needs no check. A mechanism that breaks it
   (an exclusion, a deny) must compare the complete access of every affected principal before and after the change.

A scope constraint kind other than `Values` or `Unrestricted` fails closed: `GrantNormalizer` drops the grant,
`PredicateComposer` treats it as not applicable, and the serializer and the DTO mapping throw `NotSupportedException`.

## Management commands and queries

`AddNevoIam` registers the handlers with the host's messaging (`AddCommands()`, `AddQueries()`). Every message carries
`[RequirePermission<…>]` (enforced at handler stage 200 when the host adds `AddMessageAuthorization()`), and its handler
checks the same permission again through `IAuthorizer`, so the local provider authorizes it in-process even without
the message stage. Wire types use string ids only: `SubjectRef(Kind, Id)` (`user`, `service` or `system`),
`ScopeDto(Dimensions)` and `ScopeValueDto(Values, Unrestricted)` (`ScopeValueDto.Of("A")`, `ScopeValueDto.All`,
`ScopeDto.None`).

The management side is organized as vertical feature slices under `src/NEvo.Iam/Features/` (`Roles`, `Access`,
`Catalog`, `Audit`): one file per command or query, holding the message, its handler and the use case itself:
validation, grant computation, anti-escalation, the write and the success record. There is no management service behind
the handlers. The slices share only small internal helpers in `Features/Shared`:
- the anti-escalation guard;
- catalog permission resolution;
- scope and subject validation;
- the read side of the queries;
- the role permission change that `UpdateRolePermissions` and `ApplyRoleTemplateProposal` both apply.

| Message | Permission | Audited operation | Success record (`Action`, `Target`) |
|---|---|---|---|
| `CreateRole(RoleId, DisplayName, Permissions)` | `iam.roles.manage` | `iam.roles.create` | `iam.role.created`, role |
| `UpdateRolePermissions(RoleId, Permissions)` | `iam.roles.manage` | `iam.roles.update-permissions` | `iam.role.permissions-updated`, role |
| `ApplyRoleTemplateProposal(ProposalId)` | `iam.roles.manage` | `iam.role-template-proposals.apply` | `iam.role-template.proposal-applied`, role |
| `DismissRoleTemplateProposal(ProposalId)` | `iam.roles.manage` | `iam.role-template-proposals.dismiss` | `iam.role-template.proposal-dismissed`, role |
| `AssignRole(Subject, RoleId, Scope, Restrictions)` | `iam.access.manage` | `iam.access.assign-role` | `iam.role.assigned`, `kind:id` |
| `RevokeAssignment(AssignmentId)` | `iam.access.manage` | `iam.access.revoke-assignment` | `iam.role.assignment-revoked`, `kind:id` |
| `GrantPermission(Subject, Permission, Scope)` | `iam.access.manage` | `iam.access.grant-permission` | `iam.permission.granted`, `kind:id` |
| `RevokeGrant(GrantId)` | `iam.access.manage` | `iam.access.revoke-grant` | `iam.permission.grant-revoked`, `kind:id` |
| `GetCatalog()` → `CatalogDto` | `iam.catalog.read` | — | — |
| `GetRoles()` → `RoleDto[]` (with pending `RoleTemplateProposalDto`s) | `iam.roles.read` | — | — |
| `GetSubjectAccess(Subject)` → `SubjectAccessDto` | `iam.access.read` | — | — |
| `GetAuditLog(From, Take)` → `AuditEntryDto[]` | `iam.audit.read` | — | — |

`GetSubjectAccess` returns the subject's assignments and direct grants (with their stored provenance: `management` or
`bootstrap:<nonce>`) and its effective grants after normalization, each with its provenance (`role-assignment` with
role and assignment id, or `direct-grant` with the grant id). `GetAuditLog` returns records with `RecordedAt >= From`,
oldest first, at most `Take` (1–1000). Queries read through a read-only, non-tracking `IamDbContext` from the factory and
are not audited operations.

Each command handler carries `[Audited("<operation>")]` and `[Transactional(StoreKey = IamPersistence.StoreKey)]`
(NEvo.Messaging.Audit stages 150 and 460, one coordinator transaction on `"nevo-iam"`, `Required`). Every check runs
before the first write.

**Write validation** (each failure is a `ValidationException`, reason `validation`):
- a permission is well formed, registered in this host and `Active` in the catalog (not `Missing`);
- `AssignRole` fails closed on the role's stored permissions: each one must be well formed, registered in this host and
  `Active` in the catalog. Otherwise the command is refused, the message names the offending id, and nothing is written.
  A permission is never skipped. Skipping it would hide the grants it gives from anti-escalation, so a host that does not
  register it (another application source, or a rolling deployment sharing the IAM database) could hand it out;
- a role id is new on `CreateRole` and existing elsewhere; a system role (`iam-administrator`) changes only through its
  template proposals, never through `UpdateRolePermissions`;
- a scope value is a non-empty set of values or `Unrestricted`, never both; values must parse for the dimension's type;
- `GrantPermission` constrains exactly the permission's declared dimensions (an undeclared one is rejected, DEC-04; a
  missing one would grant nothing, so it is rejected too);
- `AssignRole`: every scope dimension is declared by a permission of the role (DEC-04); a restriction names a
  permission of the role, constrains only its declared dimensions and is a subset of the assignment scope (DEC-03);
- one subject can hold any number of assignments and grants (DEC-15).

**Anti-escalation** (DEC-17), for every management operation, with no administrator exemption: holding
`iam-administrator` gives the IAM management permissions only and never the right to grant business permissions.
- The actor needs `iam.access.manage` whenever the change results in effective grants.
- The actor can only grant what they hold: every resulting effective grant (computed with `GrantNormalizer`, as the
  access provider would) must be covered by one of the actor's own effective grants, per dimension `Unrestricted` or a
  superset.
- Role edits (`UpdateRolePermissions`, `ApplyRoleTemplateProposal`) apply the rule to every existing assignee: each
  added permission, through each existing assignment, must be covered.
- Defining a role (`CreateRole`) and adding permissions to one need the actor to hold each named permission.
- A refusal is `Left(PermissionDeniedException)` before any change.

**Role concurrency** (architecture §7d). What a role gives, and to whom, depends on its permissions and on its
assignments. Without protection, an `AssignRole` and a role edit that commit at the same time could each pass
anti-escalation against the old state and together give a subject access that neither actor may give. The role is
therefore one concurrency boundary. `AssignRole`, `UpdateRolePermissions`, `ApplyRoleTemplateProposal`, the system-role
upgrade and the bootstrap
run read the role first, validate, and then advance its revision before they write anything else. The one that finds the
revision changed fails:

- `Left(IamConcurrencyConflictException)` (`RoleId`; an `InvalidOperationException`; audit reason
  `concurrency-conflict`; HTTP `409` with the code `concurrency-conflict`, see
  [`NEvo.Messaging.Web`](NEvo.Messaging.Web.md#concurrency-conflicts). It was `500`, so a client that
  repeats every 5xx no longer repeats it);
- the whole operation rolls back: no change, no success record, exactly one `Failed` record;
- it is never retried inside the operation, whatever `RetryMode`, `RetryOnConcurrencyConflict` or `ShouldRetry` say,
  because a retry would keep the message's authorization frame.

**To repeat an operation, send the command again** in a new DI scope and authorization frame (a new request). It passes
authorization and every validation against the current state, so it can now be denied:

```csharp
for (var attempt = 1; ; attempt++)
{
    await using var scope = services.CreateAsyncScope();   // and the actor's identity, as for any dispatch
    var result = await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, cancellationToken);
    if (attempt == 3 || !result.Match(_ => false, error => error is IamConcurrencyConflictException))
        return result;
}
```

Two concurrent assignments of the same role also conflict, so one caller repeats. A failed bootstrap run fails the host
start and runs again at the next one. Revocations, direct grants, `CreateRole`, proposal dismissal and startup
synchronization do not take part, so a revocation never fails because of a role edit. The actor's own grants still come
from the frame snapshot, which may be as old as `AccessSnapshotMaxAge`.

The protection needs `READ COMMITTED` or stronger, the default of the supported providers; `READ UNCOMMITTED` is not
supported for the IAM store. A write to the role tables by the host outside NEvo.Iam is not protected.

The documented conflict result (`Left(IamConcurrencyConflictException)`, never retried) is verified under
`READ COMMITTED` only. Under a stronger isolation level the protection still holds, but the losing operation may instead
receive a deadlock or other provider error, and a transaction retry the host opted into may repeat a deadlock victim.

**Audit coverage.** Every successful change records its success event through `IAuditLog` in the same transaction,
with the operation's own `OperationId`. A denied or failed command (authorization denial, validation failure,
anti-escalation refusal) writes nothing directly: it returns its `Left`, and the NEvo.Audit observer writes the failure
record once from the final outcome (`Denied`/`permission-denied` for denials and refusals, `Failed`/`validation` for
invalid input). A handler-inbox duplicate writes no record. Records never contain credentials.

**Dispatching IAM commands.** Dispatch each IAM command as its own message. IAM and business changes are never atomic
with each other: an IAM command dispatched inside a transaction on another store fails with
`TransactionGuaranteeException` (store mismatch on join) before any IAM write. Nested IAM commands dispatched from an IAM
handler join its transaction; each keeps its own operation and records.

## Bootstrap and recovery

`IamBootstrap`, a hosted service registered after the catalog sync (so it runs once the catalog is synchronized and
`iam-administrator` is provisioned), establishes the first administrator. It is host-controlled trust establishment,
not a management operation and not a bypass. Settings:

| Setting | Meaning |
|---|---|
| `Iam:Bootstrap:AdministratorSubject` | `kind:id` of the subject; unset disables bootstrap |
| `Iam:Bootstrap:Nonce` | the run's identity, default `initial`; a new value means one recovery run |
| `Iam:Bootstrap:Grants` (`IamOptions.BootstrapGrants`) | optional list of registered **business** permission ids granted directly to the subject |

For a subject and an unconsumed nonce, the run:
1. **Validates before any write**: the subject is a well-formed `kind:id`; every grant id is well formed, registered in
   the catalog and not `Missing`, and a business permission. The IAM management permissions (those of `NEvo.Iam` and
   `NEvo.Iam.Identity`, identified by their defining assembly, not by id prefix) are rejected: authority over them comes
   only from `iam-administrator`. On failure nothing is written (no `BootstrapRuns` row, assignment, grant or success
   record), the NEvo.Audit failure writer records exactly one `Failed` record with reason `bootstrap.validation-failed`,
   and the host does not start (`IamBootstrapValidationException`). The record's details name the offending ids by
   category (`unknown`, `missing`, `management`); malformed entries are reported by their position only (`malformed`),
   never by value, and a malformed subject as `subject: malformed`.
2. Runs **one audited operation** (`IAuditedExecutor`, operation `iam.bootstrap`, actor `system:iam-bootstrap`) in one
   coordinator transaction on `"nevo-iam"`: it inserts `BootstrapRuns(nonce)` first (the claim, `AuditEntryId` = the
   run's `OperationId`), assigns `iam-administrator` and writes one direct grant per configured permission
   (`Unrestricted` on each declared dimension, an unscoped permission as a plain grant, provenance `bootstrap:<nonce>`).
   Each assignment and grant has its success record (`iam.bootstrap.role-assigned`, `iam.bootstrap.permission-granted`)
   with the nonce and `run` = `initial` or `recovery`. All of it commits or none of it does. Grants never bypass tenant
   isolation or any other independent boundary.

Afterwards:
- **Replay:** a consumed nonce does nothing, even if the list changed (a warning names the grants not applied).
- **Revocation is not undone:** a restart never restores a revoked assignment or grant; a warning is logged while the
  setting remains configured.
- **Recovery** (all administrators lost): set a **new** `Iam:Bootstrap:Nonce` (and the subject, and the grant list it
  needs) and restart. Exactly one audited recovery run assigns the role and grants exactly its list; a second new nonce
  for the same subject also runs once (no subject uniqueness conflict, DEC-15). Recovery requires configuration access to
  the host, which is the trust anchor.
- **No automatic grants:** a permission registered later is never granted automatically, to anyone (R-S7). It comes only
  from a recovery run whose list names it, or from anti-escalation-checked delegation.
- **Concurrent hosts:** two hosts racing on the same nonce both try to insert it. The loser fails on the nonce key
  before writing anything else, leaves no records and no failure record (a lost race is not a failed security
  operation), logs at Information and treats bootstrap as done.
- Bootstrap never creates users or passwords.

## When to use

When an application hosts IAM management (embedded or standalone) on a relational database.

## When not to use

- Business modules never use or reference `IamDbContext`; they keep their own contexts and stores. IAM and
  business changes are never atomic with each other: an IAM command dispatched inside another store's transaction
  fails with `TransactionGuaranteeException` before any IAM write. Dispatch IAM commands as their own messages.
- An application that only checks permissions needs `NEvo.Authorization` (and an access provider), not this package.

## Dependencies

References `NEvo.Authorization`, `NEvo.Messaging.Cqrs`, `NEvo.EntityFramework`, `NEvo.Transactions`, `NEvo.Audit`,
`NEvo.Audit.EntityFramework` and `NEvo.Messaging.Audit`, plus `Microsoft.EntityFrameworkCore.Relational`. It references no
database provider. NuGet audit is enabled. See `src/NEvo.Iam/NEvo.Iam.csproj`. No package references `NEvo.Iam`.

## Public surface

- `AddNevoIam(this IServiceCollection, IConfiguration, Action<IamBuilder>)`; `IamBuilder.UseDbContext(Action<DbContextOptionsBuilder>)`.
- `UseNevoIam(this NevoAuthorizationBuilder)`, `IamAccessProvider` (registered by `UseNevoIam()` only), the six permission definitions (`ReadCatalog`, `ReadRoles`,
  `ManageRoles`, `ReadAccess`, `ManageAccess`, `ReadAudit`), `IamBuilder.AddRoleTemplate`,
  `IamSystemRoleException`, `IamConcurrencyConflictException`.
- `IamOptions` (section `Iam`): `ApplicationSource`, `BootstrapAdministratorSubject`, `BootstrapNonce`, `BootstrapGrants`, `SystemRoleUpgrade`, `AuditRetention`.
  `Iam:ApplicationSource` and `Iam:FailureAuditTimeout` are forwarded to `AuditOptions.ApplicationContext` and
  `AuditOptions.FailureWriteTimeout` when the host left those unset.
- `IamPersistence.StoreKey` (`"nevo-iam"`), `IamDbContext`, `IIamModelContributor`, `SubjectRef`.
- Commands `CreateRole`, `UpdateRolePermissions`, `ApplyRoleTemplateProposal`, `DismissRoleTemplateProposal`, `AssignRole`,
  `RevokeAssignment`, `GrantPermission`, `RevokeGrant`; queries `GetCatalog`, `GetRoles`, `GetSubjectAccess`, `GetAuditLog`;
  DTOs `ScopeDto`, `ScopeValueDto`, `CatalogDto`, `CatalogPermissionDto`, `RoleDto`, `RoleTemplateProposalDto`,
  `SubjectAccessDto`, `AssignmentDto`, `DirectGrantDto`, `EffectiveGrantDto`, `AuditEntryDto`.
- `IamPersistenceConfigurationException`, `IamBootstrapValidationException` (`IAuditReasonCode`, `IAuditFailureDetails`).

Audit types (`IAuditedExecutor`, `IAuditLog`, `AuditEvent`, `AuditOutcome`, `AuditOptions`, the audit exceptions,
`AuditRecord` and `AuditRecords()`) are NEvo.Audit's; there are no IAM equivalents. Entities, stores, handlers, the
bootstrap service and the protocol exemption are internal. See `src/NEvo.Iam/`.

## Configuration

```csharp
services.AddMessages();
services.AddCommands();
services.AddQueries();                              // the IAM queries
services.AddTransactionalMessaging();
services.AddEntityFrameworkMessageTransactions();   // NEvo.Messaging.EntityFramework: the ITransactionProvider adapter
services.AddNevoIam(configuration, iam => iam
    .UseDbContext(options => options.UseSqlServer(
        configuration.GetConnectionString("Iam"),
        sql => sql.MigrationsAssembly(typeof(Program).Assembly.GetName().Name))));   // the assembly with the migrations
services.AddNevoAuthorization(a => a.UseNevoIam().AddMessageAuthorization() /* plus the application's permissions */);
```

```json
{ "Iam": { "ApplicationSource": "shop",
           "Bootstrap": { "AdministratorSubject": "user:alice", "Nonce": "initial", "Grants": [ "invoices.read" ] } } }
```

The migrations must be applied before the host starts (see "Management entities" above).

`AddNevoIam` registers NEvo.Audit (`AddNevoAudit`, `AddMessageAudit`). `UseDbContext` (exactly once) registers
`IamDbContext` as scoped, registers it with transaction coordination under `"nevo-iam"` and enlists every instance,
adds `IDbContextFactory<IamDbContext>` for read-only, non-enlisted instances, and adds the audit log of the store
with the IAM rules above. The host registers the health check
(`AddHealthChecks().AddCheck<NevoAuditHealthCheck>(NevoAuditHealthCheck.Name)`). The host chooses the relational provider, the connection and the migrations; the
IAM database may be the business database or a separate one.

**Rejected configurations** (startup validator; one scope, one `IamDbContext`, no I/O). Each throws
`IamPersistenceConfigurationException` naming the row:

| # | Configuration |
|---|---|
| 3 | `IamDbContext` missing, registered twice, not `Scoped`, replaced, or not enlisted under `"nevo-iam"` |
| 4 | Another `DbContext` or a shared-connection factory under `"nevo-iam"`; an IAM handler with `[Transactional]` on another store key |
| 5 | A replaced or decorated `IAuditLog` or `IAuditedExecutor` |
| 6 | A non-relational or unconfigured provider (`Database.IsRelational()` false) |
| 7 | `UseDbContext` called more than once; `IamDbContext` options replaced or configured again (`AddDbContext<IamDbContext>`, `ConfigureDbContext<IamDbContext>`) |

Rows 1–2 (Identity and OpenIddict stores) are validated by `NEvo.Iam.Identity`.

**Monitoring failure-audit writes.** A failure-audit write error is never silent (NEvo.Audit): an `Error` log, the counter
`nevo.audit.failure_write_errors{store="nevo-iam"}` (meter `NEvo.Audit`) and the `nevo-audit` health check, which reports
`Degraded` for the store until a later failure write on it succeeds.

Database-level protection of the append-only audit table is a host obligation.

## Limitations

- **Fail-closed protocol DML (decision 90bf2fef).** Untagged bulk DML is rejected; no weaker source-and-table fallback
  exists. [`NEvo.Iam.Identity`](NEvo.Iam.Identity.md) revokes and prunes with tracked `SaveChanges` and issues no protocol DML.
- An IAM handler needs transactional messaging (an execution scope) and propagation `Required` or `RequiresNew`;
  NEvo.Messaging.Audit's startup validation rejects the others.
- **IAM commands are not deduplicated by an inbox in another database.** An EF inbox (`AddEntityFrameworkInbox<TContext>()`)
  whose context is registered for another store takes no part in a transaction on another connection, at the message and the
  handler level: the command succeeds, no inbox row is written, and a second delivery runs it again. The row could not commit
  together with the IAM changes. With an inbox context that is registered for **no** store the command is rejected
  (`TransactionGuaranteeException`), and an outbox on another connection always rejects. All four cases:
  [Inbox and outbox](../../development/inbox-outbox.md#the-inbox-and-a-transaction-on-another-connection).
- `TagWith` is not rendered for `ExecuteUpdate` by the SQLite provider, so tagged protocol `ExecuteUpdate`
  commands fail closed there.
- On SQL Server only role concurrency and startup synchronization are verified: an assignment against a role edit or a
  template proposal, in both orders under `READ COMMITTED` with `READ_COMMITTED_SNAPSHOT` off and on, a bootstrap run
  against an administrator proposal with it off, the system-role upgrade against hosts, an assignment and a dismissal with it
  off and on, and two and four hosts starting together on a fresh and on an existing
  database, with it off and on. Other relational verification uses SQLite file databases. Other SQL Server locking behavior,
  deadlock handling, snapshot isolation levels and provider retry strategies are not verified, nor is any other
  provider (see `development.testing`).
- SQLite cannot compare or order `DateTimeOffset` columns, so on SQLite `GetAuditLog` selects its page in memory; other
  providers filter, order and page in the database.
- Anti-escalation has no exemption for template proposals: applying a proposal that adds permissions needs an actor who
  holds them. The system role is upgraded by host approval instead (see "Upgrading the system role").

## Related packages

- [`NEvo.Audit`](NEvo.Audit.md), [`NEvo.Audit.EntityFramework`](NEvo.Audit.EntityFramework.md) and
  [`NEvo.Messaging.Audit`](NEvo.Messaging.Audit.md): the audit mechanism IAM consumes.
- [`NEvo.Transactions`](NEvo.Transactions.md): the engine, `ITransactionalExecutor`, the execution scope tree and the lifecycle observer.
- [`NEvo.EntityFramework`](NEvo.EntityFramework.md): the transaction coordinator `IamDbContext` is registered with.
- [`NEvo.Authorization`](NEvo.Authorization.md): the authorization frame the actor is captured from.
- [`NEvo.Messaging.Cqrs`](NEvo.Messaging.Cqrs.md) and [`NEvo.Messaging.EntityFramework`](NEvo.Messaging.EntityFramework.md):
  IAM commands and the EF `ITransactionProvider` adapter.
- [`NEvo.Iam.Identity`](NEvo.Iam.Identity.md) (Identity and OpenIddict stores on `IamDbContext`) and `NEvo.Iam.Web` (HTTP endpoints).
- [Audit](../../usage/audit.md) and [IAM security and deployment](../../usage/iam-security-and-deployment.md): the guides.
- [IAM extensibility](../../development/iam-extensibility.md): the extension design for later levels. It is **not built**.

## Examples and tests

`tests/NEvo.Iam.Tests/` runs the full DI composition over a SQLite file database with test entities, test IAM
handlers (`[Audited]`) and fault-injection interceptors, and verifies durable state from a fresh scope:
- `PersistenceBoundaryTests`: registration, model composition, admission outcomes on `IamDbContext`, append-only and
  raw SQL, the protocol exemption (permit, single use, protocol-state saves) and the `CommandSource` check;
- `StartupValidationTests`: rejected configurations 3–7;
- `OperationAuditTests`: success audit and completeness (T12, T13, T17, T27, T28);
- `FinalOutcomeTests`: retries, uncertain commits, nested, parallel and `RequiresNew` outcomes (T14, T15, T24, T25, T29, T31);
- `FailureAuditWriterTests`: `Denied` final-outcome record in schema `iam`, failure-audit monitoring (T18);
- `BulkCommandGuardTests`: per-execution enforcement with a warm query cache (T21);
- `FoundationBoundaryTests`: one classification per root, engine commit ownership, interactive `RequiresNew`, and the
  reference check (no moved type, no second interceptor, no transaction mechanics in `NEvo.Iam`);
- `ManagementCommandTests`: the fresh-host end-to-end flow, AC8 (denials, anti-escalation refusals, no credentials),
  DEC-15, validation, revocation, template proposals and the queries;
- `AssignRoleFailClosedTests`: `AssignRole` refuses a role whose stored permission is not registered in the executing host
  (another source on the same database) or is `Missing` in the catalog. Each refusal leaves one `validation` failure
  record, no assignment and no effective grant;
- `BootstrapTests`: DEC-17 bootstrap grants and delegation, replay, audited recovery, atomic validation failure with one
  `bootstrap.validation-failed` record, no automatic grants, revoke-then-restart and two hosts racing on one file;
- `ManagementBoundaryTests`: T11 (IAM command inside a business-store transaction), T16 (nested and joined IAM commands),
  T22 (stage-200 denial with a message transaction) and T23 (handler-inbox duplicate);
- `RoleConcurrencyTests` (SQLite): a revision changed between read and advance for each participant, no retry inside the
  operation, the revision advances and two nested assignments in one transaction;
- `RoleConcurrencySqlServerTests` (`Category=SqlServer`): the same races with concurrent transactions on SQL Server;
- `SystemRoleUpgradeTests` (SQLite) and `SystemRoleUpgradeSqlServerTests` (`Category=SqlServer`): the approval states,
  holders and revocations, atomic rollback, conflicts and repeats, and strict anti-escalation for the same proposal;
- `StartupSyncSqlServerTests` (`Category=SqlServer`): two and four hosts starting together (barriers per kind of save, never a
  delay), a changed descriptor, and the failures that are no conflict (S1–S3);
- `StartupSyncTests` (SQLite): a failed insert whose row does not exist, a failed save of a new role's permission rows, and a
  conflict injected into every attempt (S3c, S3d, S4).

The real OpenIddict issuance, pruning and revocation rows of A22 are verified in `identity-server`.
