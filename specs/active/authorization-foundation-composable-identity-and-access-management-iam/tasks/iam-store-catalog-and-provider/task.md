# NEvo.Iam: store, security audit, permission catalog, system roles and local access provider

New project `src/NEvo.Iam` (DEC-10, DEC-11, DEC-15, DEC-16; R-I1, R-I2, R-I4, R-I7, R-I8),
referencing `NEvo.Authorization`, `NEvo.Messaging.Cqrs` and `NEvo.EntityFramework` (Relational
comes with `NEvo.EntityFramework`; a direct reference is allowed per api-draft). Add it to
`NEvo.sln`; NuGet audit enabled.

## Scope

- `IamOptions`, `IamBuilder` (`UseDbContext`, `AddRoleTemplate`), `AddNevoIam(configuration,
  configure)`, `UseNevoIam()`. `UseNevoIam` registers `IamAccessProvider` and the six IAM
  permissions, all unscoped: `iam.catalog.read`, `iam.roles.read`, `iam.roles.manage`,
  `iam.access.read`, `iam.access.manage` and `iam.audit.read`. Expose an internal or
  documented hook so that `NEvo.Iam.Identity` can contribute its permissions to the
  `iam-administrator` template (architecture §7a).
- `IamDbContext` (schema `iam`) with entity configurations only. The host chooses the provider,
  and no migrations ship (R-I8). Entities stay internal. Model every table the later IAM Tasks
  need: roles, assignments, direct grants, audit, `BootstrapRuns`, template proposals.
- **Subject keys (DEC-15, architecture §1a and §7).**
  - `SubjectKind` and `SubjectId` are separate columns.
  - In assignments, direct grants, audit entries and bootstrap runs, the pair is a
    **non-unique** composite lookup index.
  - A unique constraint may express only the record's own business identity (for example
    one assignment per subject, role and normalized scope), never one record per subject.
  - No principal table is added only for uniqueness.
- **Security audit infrastructure (DEC-16, architecture §7a).**
  - Each record holds the actor, the affected subject or resource, the operation, the
    outcome, the timestamp, the application source and correlation data when available.
  - Records are append-only: no update or delete path exists in IAM code.
  - A redaction rule keeps passwords, tokens, secrets, private keys and recovery codes out
    of every record. Test it.
  - Two writers:
    - a **transactional** writer, used by successful changes in the same `IamDbContext`
      transaction;
    - a **failure** writer, which records failed security operations in its own
      context/transaction, so the record survives the rollback of the caller's
      transaction.
  - If the transactional audit write fails, the change fails with it.
- Catalog sync hosted service (architecture §7):
  - upserts by `(source, PermissionId)`, using the descriptor hash as the version;
  - audits its changes;
  - marks the own source's absent permissions `Missing` and never deletes them;
  - leaves other sources untouched;
  - is idempotent and never grants anything.
- Role templates (G2):
  - creates an editable role from a template only when no role has that template id;
  - a changed template hash creates an audited `RoleTemplateProposal`.
- **System role `iam-administrator`** (architecture §7 "System role"):
  - provisioned by the startup sync from a NEvo.Iam system template holding every IAM
    permission, unscoped;
  - provisioning completes **before** the bootstrap hosted service runs (order the hosted
    services, or have bootstrap await sync);
  - G2 rules apply: created once, a changed definition becomes an audited proposal;
  - administrators cannot delete it.
- `IamAccessProvider` (`Grants | SubjectResolution`):
  - reads the store by both subject columns and feeds `GrantNormalizer`;
  - returns `Left` on store failure, never an empty `Right`.
- Writes use NEvo.EntityFramework transaction coordination on `IamDbContext`.

## Tests (new project `tests/NEvo.Iam.Tests`, SQLite)

- AC7: sync is idempotent, marks permissions `Missing`, leaves other sources untouched,
  never grants automatically, and writes audit entries.
- Templates: a template creates its role once; a changed template creates a proposal and
  leaves the existing role unchanged (R-S7).
- `iam-administrator`: a fresh database provisions it with the IAM permissions before
  bootstrap; a restart changes nothing; a changed definition creates a proposal; delete is
  refused.
- DEC-15 integration tests:
  - one subject with several role assignments (different scopes) and several direct
    grants;
  - role-derived and direct grants coexist and resolve correctly through
    `IamAccessProvider`;
  - `user:x` and `service:x` are fully isolated.
- Audit:
  - a failed transactional audit write fails the change;
  - a failure record written inside a transaction that then rolls back is still present;
  - no credential material appears in any record.
- Provider store failure → `Left`.
- A host can generate a migration for `IamDbContext` (design-time factory, or documented
  `AddMigrationWorker<IamDbContext>()` usage in a test host).

## Docs

- New `docs/reference/packages/NEvo.Iam.md` (package-doc template): subject keys,
  audit record contents, the append-only rule, and database-level audit protection as a
  host obligation.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
