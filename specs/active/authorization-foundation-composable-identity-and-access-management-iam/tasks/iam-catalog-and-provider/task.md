# NEvo.Iam: catalog, role templates, system role and IAM access provider

Replaces `iam-store-and-provider`, with the same scope, now on NEvo.Audit through
`iam-on-audit` (DEC-11, DEC-15, DEC-17, DEC-18, DEC-19, DEC-22; R-I1, R-I2, R-I4;
architecture §3a, §7, §7b and §2b; `audit.md` §9). Every write runs as an **audited
operation** in a coordinator transaction on `"nevo-iam"`, with its success record:
- **Hosted operations** (catalog sync, template provisioning) call
  `IAuditedExecutor.ExecuteAsync` with a policy whose `StoreKey` is `"nevo-iam"` (the
  service-resolved form, per `audit.md` §9);
- **events** are recorded with `IAuditLog.Record(new AuditEvent(...))`.

There is no `IIamOperations`/`IIamAuditWriter`, no `EfTransactionOptions`/
`ExecuteInTransactionAsync` call, and no transaction or retry logic of their own.
`IamDbContext` uses `RequireAuditedOperation()`, so a management write outside an audited
operation is rejected before SQL.

## Scope

- `UseNevoIam()`:
  - registers `IamAccessProvider`;
  - registers the six IAM permissions, all unscoped: `iam.catalog.read`, `iam.roles.read`,
    `iam.roles.manage`, `iam.access.read`, `iam.access.manage` and `iam.audit.read`;
  - marks them as IAM management permissions **by defining assembly**, which bootstrap
    validation needs (DEC-17);
  - provides a hook through which `NEvo.Iam.Identity` contributes its permissions to the
    `iam-administrator` template (§7a).
- Management entities via the NEvo.Iam `IIamModelContributor`: catalog, roles, templates and
  proposals, assignments, direct grants, bootstrap runs.
- **Subject keys (DEC-15, architecture §1a and §7):**
  - `SubjectKind` and `SubjectId` are separate columns;
  - in assignments, direct grants, audit and bootstrap runs the pair is a **non-unique**
    composite lookup index;
  - a unique constraint may express only the record's own business identity;
  - there is no principal table.
- **Catalog sync hosted service** (§7):
  - upserts by `(source, PermissionId)`, using the descriptor hash as the version;
  - audits every change;
  - marks the own source's absent permissions `Missing` and never deletes them;
  - leaves other sources untouched;
  - is idempotent and never grants anything.
- **Role templates (G2):**
  - creates an editable role from a template only when no role has that template id;
  - a changed template hash creates an audited `RoleTemplateProposal`.
- **System role `iam-administrator`:**
  - provisioned by the startup sync from NEvo.Iam's system template, holding only the IAM
    management permissions, unscoped;
  - provisioning completes before the bootstrap service runs;
  - G2 rules apply: created once, a changed definition becomes an audited proposal;
  - it cannot be deleted.
- **`IamAccessProvider`** (`Grants | SubjectResolution`, an `NEvo.Authorization.Extensibility`
  extension point):
  - reads through its **own read-only instance from `IDbContextFactory<IamDbContext>`**
    (no tracking, not enlisted; §3a), so resolving access inside a business-store
    transaction never causes cross-store enlistment;
  - looks up by both subject columns and feeds `GrantNormalizer`;
  - returns `Left` on store failure, never an empty `Right`.

## Tests (`tests/NEvo.Iam.Tests`, SQLite file database)

- **AC7:** sync is idempotent, marks permissions `Missing`, leaves other sources untouched,
  never grants automatically, and writes success audit records with the operation's id.
- **Templates:** a template creates its role once; a changed template creates a proposal and
  leaves the existing role unchanged (R-S7).
- **`iam-administrator`:** a fresh database provisions it before bootstrap; a restart
  changes nothing; a changed definition creates a proposal; delete is refused.
- **DEC-15 integration tests:**
  - one subject with several role assignments (different scopes) and several direct
    grants;
  - role-derived and direct grants coexist and resolve correctly through
    `IamAccessProvider`;
  - `user:x` and `service:x` are fully isolated.
- A management entity saved outside an audited operation → `AuditOperationRequiredException`
  before SQL; success records are `AuditRecord` rows (`Source = Operation`) in schema `iam`.
- **Provider:**
  - resolution inside an open transaction on another store succeeds without enlistment;
  - store failure → `Left`.
- A host can generate a migration for `IamDbContext` (design-time factory, or documented
  `AddMigrationWorker<IamDbContext>()` usage in a test host).

## Docs

- `docs/reference/packages/NEvo.Iam.md`: catalog, templates, system role, provider, subject
  keys.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale
  generated indexes are an owner follow-up, not a blocker).
