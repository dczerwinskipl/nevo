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
  as one write exemption.
read_when:
  - inspecting the IAM persistence and transaction boundary (IamDbContext, store "nevo-iam")
  - inspecting the IAM rules on top of NEvo.Audit (RequireAuditedOperation, RejectRawSql, the protocol exemption)
  - diagnosing an AuditOperationRequiredException or AuditConfigurationException on IamDbContext
  - monitoring failure-audit writes (nevo-audit, store nevo-iam)
---

# NEvo.Iam

## Purpose

`NEvo.Iam` hosts IAM management for an application. This package currently supplies the persistence and
transaction boundary that every IAM module builds on: one relational `IamDbContext`, one coordinator store
(`"nevo-iam"`), and the security audit, which is `NEvo.Audit` applied to that store. The functional modules
(catalog, roles, access, bootstrap) are built on this boundary.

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
| `IgnoreChangesOf<T>` (protocol-state entities) | OpenIddict token and authorization changes made inside an IAM operation do not count toward completeness. It admits nothing. |
| `AllowOutsideOperation<IamProtocolExemption>()` | The protocol rules, below. |
| no `RecordChangesOf` | IAM's events are explicit, so row 5 never blocks protocol bulk DML. |

There is one admission decision on `IamDbContext`, made by the `NEvo.Audit.EntityFramework` interceptors; NEvo.Iam
installs no interceptor of its own. Admission rejections are the generic ones (rows 5 and 8:
`AuditOperationRequiredException`, reason `operation-required`; rows 1–3: `AuditConfigurationException`).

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
The host applies the generated migrations, for example with `services.AddMigrationWorker<IamDbContext>()`.
`IamMigrationTests` scaffolds a migration this way.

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

Each step is invoked once; the service has no retry of its own (retries are the transaction coordinator's). A failed step
fails the host start and the following step does not run. Hosts that start at the same moment against an empty database
can collide on the same insert; the losing host fails to start and succeeds when restarted.

**System role `iam-administrator`.** Provisioned from NEvo.Iam's system template by the same sync, holding only the IAM
management permissions, unscoped; created once, and a changed definition becomes an audited proposal. It cannot be
deleted or demoted: `IamDbContext` throws `IamSystemRoleException` (reason `system-role-protected`) on `SaveChanges`,
also for a detached stub, because the reserved role id is protected whatever values the entry carries.
Holding it neither exempts from anti-escalation nor grants business permissions.

**`IamAccessProvider`** (`Grants | SubjectResolution`) reads through its own read-only, non-tracking
`IamDbContext` from `IDbContextFactory<IamDbContext>`. That instance is not enlisted, so resolving access inside a
transaction on another store never enlists the IAM store; it costs a second pooled connection. It looks up assignments and
direct grants by both subject columns of the effective principal and returns raw roles, assignments and grants for
`GrantNormalizer`. A store failure is a `Left`, never an empty `Right`.

## When to use

When an application hosts IAM management (embedded or standalone) on a relational database.

## When not to use

- Business modules never use or reference `IamDbContext`; they keep their own contexts and stores. IAM and
  business changes are never atomic with each other: an IAM command dispatched inside another store's transaction
  fails with `EfTransactionGuaranteeException` before any IAM write. Dispatch IAM commands as their own messages.
- An application that only checks permissions needs `NEvo.Authorization` (and an access provider), not this package.

## Dependencies

References `NEvo.Authorization`, `NEvo.Messaging.Cqrs`, `NEvo.EntityFramework`, `NEvo.Transactions`, `NEvo.Audit`,
`NEvo.Audit.EntityFramework` and `NEvo.Messaging.Audit`, plus `Microsoft.EntityFrameworkCore.Relational`. It references no
database provider. NuGet audit is enabled. See `src/NEvo.Iam/NEvo.Iam.csproj`. No package references `NEvo.Iam`.

## Public surface

- `AddNevoIam(this IServiceCollection, IConfiguration, Action<IamBuilder>)`; `IamBuilder.UseDbContext(Action<DbContextOptionsBuilder>)`.
- `UseNevoIam(this NevoAuthorizationBuilder)`, `IamAccessProvider`, the six permission definitions (`ReadCatalog`, `ReadRoles`,
  `ManageRoles`, `ReadAccess`, `ManageAccess`, `ReadAudit`), `IamBuilder.AddRoleTemplate`,
  `IamSystemRoleException`.
- `IamOptions` (section `Iam`): `ApplicationSource`, `BootstrapAdministratorSubject`, `BootstrapNonce`, `BootstrapGrants`, `AuditRetention`.
  `Iam:ApplicationSource` and `Iam:FailureAuditTimeout` are forwarded to `AuditOptions.ApplicationContext` and
  `AuditOptions.FailureWriteTimeout` when the host left those unset.
- `IamPersistence.StoreKey` (`"nevo-iam"`), `IamDbContext`, `IIamModelContributor`, `SubjectRef`.
- `IamPersistenceConfigurationException`.

Audit types (`IAuditedExecutor`, `IAuditLog`, `AuditEvent`, `AuditOutcome`, `AuditOptions`, the audit exceptions,
`AuditRecord` and `AuditRecords()`) are NEvo.Audit's; there are no IAM equivalents. Entities, stores and the
protocol exemption are internal. See `src/NEvo.Iam/`.

## Configuration

```csharp
services.AddMessages();
services.AddCommands();
services.AddTransactionalMessaging();
services.AddEntityFrameworkMessageTransactions();   // NEvo.Messaging.EntityFramework: the ITransactionProvider adapter
services.AddNevoIam(configuration, iam => iam
    .UseDbContext(options => options.UseSqlServer(
        configuration.GetConnectionString("Iam"),
        sql => sql.MigrationsAssembly(typeof(Program).Assembly.GetName().Name))));   // the assembly with the migrations
services.AddMigrationWorker<IamDbContext>();        // optional: applies them at startup
```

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
  exists. The protocol mechanism itself is evaluated in `identity-openiddict-server`.
- An IAM handler needs transactional messaging (an execution scope) and propagation `Required` or `RequiresNew`;
  NEvo.Messaging.Audit's startup validation rejects the others.
- `TagWith` is not rendered for `ExecuteUpdate` by the SQLite provider, so tagged protocol `ExecuteUpdate`
  commands fail closed there.
- Relational verification uses SQLite file databases; SQL Server locking, RCSI and provider retry strategies are
  not verified (see `development.testing`).

## Related packages

- [`NEvo.Audit`](NEvo.Audit.md), [`NEvo.Audit.EntityFramework`](NEvo.Audit.EntityFramework.md) and
  [`NEvo.Messaging.Audit`](NEvo.Messaging.Audit.md): the audit mechanism IAM consumes.
- [`NEvo.Transactions`](NEvo.Transactions.md): the engine, `ITransactionalExecutor`, the execution scope tree and the lifecycle observer.
- [`NEvo.EntityFramework`](NEvo.EntityFramework.md): the transaction coordinator `IamDbContext` is registered with.
- [`NEvo.Authorization`](NEvo.Authorization.md): the authorization frame the actor is captured from.
- [`NEvo.Messaging.Cqrs`](NEvo.Messaging.Cqrs.md) and [`NEvo.Messaging.EntityFramework`](NEvo.Messaging.EntityFramework.md):
  IAM commands and the EF `ITransactionProvider` adapter.
- `NEvo.Iam.Identity` (Identity and OpenIddict stores on `IamDbContext`) and `NEvo.Iam.Web` (HTTP endpoints).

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
  reference check (no moved type, no second interceptor, no transaction mechanics in `NEvo.Iam`).

The real OpenIddict issuance, pruning and revocation rows of A22 are verified in `identity-server`.
