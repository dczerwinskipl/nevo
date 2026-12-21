# NEvo.Iam: store, permission catalog, role templates and local access provider

New project `src/NEvo.Iam` (DEC-10, DEC-11; R-I1, R-I2, R-I4, R-I8), referencing
`NEvo.Authorization`, `NEvo.Messaging.Cqrs` and `NEvo.EntityFramework` (Relational comes with
`NEvo.EntityFramework`; a direct reference is allowed per api-draft). Add it to `NEvo.sln`;
NuGet audit enabled.

## Scope

- `IamOptions`, `IamBuilder` (`UseDbContext`, `AddRoleTemplate`), `AddNevoIam(configuration,
  configure)`, `UseNevoIam()` (registers `IamAccessProvider` and the six IAM permissions, all
  unscoped: `iam.catalog.read`, `iam.roles.read`, `iam.roles.manage`, `iam.access.read`,
  `iam.access.manage`, `iam.audit.read`).
- `IamDbContext` (schema `iam`) with entity configurations only, provider chosen by the host, no
  shipped migrations (R-I8). Entities stay internal. Subjects stored as `(SubjectKind, SubjectId)`
  with a unique composite index (architecture §1a, §7). Tables needed by the later IAM Tasks
  (assignments, direct grants, audit, `BootstrapRuns`, template proposals) are modelled here.
- Audit writer: append-only entries written in the same transaction as the change, no credentials.
- Catalog sync hosted service (architecture §7): upsert by `(source, PermissionId)` with the
  descriptor hash as version; audited; absent permissions of the own source marked `Missing`,
  never deleted; other sources untouched; idempotent; never grants anything.
- Role templates (G2): create an editable role from a template only when none has that template
  id; a changed template hash creates an audited `RoleTemplateProposal`.
- `IamAccessProvider` (`Grants | SubjectResolution`) reading the store by both subject columns and
  feeding `GrantNormalizer`; returns `Left` on store failure (never an empty `Right`).
- Writes use NEvo.EntityFramework transaction coordination on `IamDbContext`.

## Tests (new project `tests/NEvo.Iam.Tests`, SQLite)

- AC7: sync idempotent, `Missing` marking, other sources untouched, no auto-grant, audit entries.
- Template creation once; changed template → proposal, existing role unchanged (R-S7).
- Provider: `user:x` and `service:x` get independent snapshots; store failure → `Left`.
- A host can generate a migration for `IamDbContext` (design-time factory or documented
  `AddMigrationWorker<IamDbContext>()` usage in a test host).

## Docs

- New `docs/reference/packages/NEvo.Iam.md` (package-doc template).

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
