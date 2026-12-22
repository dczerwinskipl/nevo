# NEvo.Iam: role concurrency (anti-escalation under concurrent changes)

Closes a security gap in finished code (DEC-25, architecture §7d; owner decisions 8af3287b
on note 0980464d and d70e41da on note d1e2db96). `AssignRole` and a role edit can commit at
the same time and give a subject access that neither actor may give (write skew). This Task
runs directly after `iam-management-commands` and before every other open IAM Task.

## Owner constraints (binding, decision d70e41da)

- The three additions are approved: the public `IamConcurrencyConflictException`; the
  test-only dependency `Microsoft.EntityFrameworkCore.SqlServer` in `NEvo.Iam.Tests`; a SQL
  Server service container for pull-request CI.
- The production IAM implementation stays provider-independent. No SQL Server-specific
  behaviour in a package under `src`, and no change to global NEvo transaction semantics
  (no isolation level, lock hint or default changes).
- The public exception does not expose EF Core details as part of its contract.
- The concurrency tests run genuinely concurrent operations, each with its own context and
  transaction, and synchronize deterministically. No test relies on timing.
- If a conflicting operation is repeated, the complete operation runs again against current
  state, including effective access resolution and anti-escalation validation. Retrying only
  the persistence step is not acceptable.
- The existing SQLite coverage stays. SQL Server is used for the scenarios that need
  realistic concurrent relational transactions.

## Scope

- **`RoleEntity.Revision`** (`long`, `IsConcurrencyToken()`): incremented by the application,
  0 for a new role. Not a provider `rowversion`, and `UpdatedAt` is not used for it. It stays
  internal: no query, command or audit record exposes it. The repository ships no IAM
  migrations, so the host's next migration adds the column with default 0. Extend
  `IamMigrationTests` to show this.
- **`NEvo.Iam.Features.RoleRevision`** (internal), the one component every participant uses:
  1. `ReadAsync` reads the role first, tracked, before its permissions, its assignments and
     anything derived from them;
  2. the handler validates (catalog, scope, restrictions, anti-escalation);
  3. `AdvanceAsync` increments the revision and saves **only that**, before any other change is
     added. No matching row gives `Left(IamConcurrencyConflictException)`;
  4. the operation's rows and audit records are written in the same coordinator transaction.
- **Participants:**
  - `AssignRole`;
  - `UpdateRolePermissions` and `ApplyRoleTemplateProposal`, through `RolePermissionChange`. It
    always advances, also when it only removes permissions or changes nothing;
  - `IamBootstrap`, which reads and advances `iam-administrator` after the nonce claim. The
    lost-race rule does not change. A conflict rolls the claim back and fails the start; the
    next start runs it again.
- **Not participants** (§7d table gives the reasons): `RevokeAssignment`, `RevokeGrant`,
  `GrantPermission`, `CreateRole`, `DismissRoleTemplateProposal`, template synchronization and
  catalog synchronization. A revocation must never fail because of a role edit.
- **`IamConcurrencyConflictException`** (public, sealed, in `NEvo.Iam`), with the shape in the
  api-draft: derives from `InvalidOperationException`, implements `IAuditReasonCode` with
  `concurrency-conflict`, and has `RoleId`. Its cause is only a general inner `Exception`;
  neither its members nor its XML docs promise an EF Core type.
- **Result of a conflict:** the whole operation rolls back, with no success record and exactly
  one `Failed` record with reason `concurrency-conflict`. HTTP keeps the existing mapping (500).
- **No retry inside the operation.** The engine must not retry the conflict, whatever
  `RetryMode`, `RetryOnConcurrencyConflict` or `ShouldRetry` say. Repeating it means a new
  dispatch in a new scope and authorization frame.
- The role, role-permission and assignment tables are never written with `ExecuteUpdate` or
  `ExecuteDelete`.

## Tests (`tests/NEvo.Iam.Tests`)

| # | Test | Provider |
|---|---|---|
| C1 | `AssignRole` held after validation while `UpdateRolePermissions` commits → the assignment conflicts; the role has the new permission and no new assignee; repeated, the assignment is denied | SQL Server, `READ_COMMITTED_SNAPSHOT` off and on |
| C2 | The reverse: the role edit held while `AssignRole` commits → the edit conflicts; the assignee keeps only the old permissions; repeated, the edit is denied | SQL Server, off and on |
| C3 | C2 with `ApplyRoleTemplateProposal`; the proposal stays `Pending` | SQL Server |
| C4 | A permission-removing `iam-administrator` proposal held while a bootstrap run commits, and the reverse → the operation that commits first wins, and the held one fails with the conflict. **Bootstrap held:** its nonce claim was already flushed; a fresh scope shows the nonce unconsumed and no new assignment, and the next start completes. **Proposal held:** it stays `Pending`, and repeating the command succeeds | SQL Server |
| C5 | The revision changes between the read and the advance (test interceptor on the same connection), for **each** participant → conflict; no role, permission, assignment, proposal or nonce change; no success record; one `Failed` / `concurrency-conflict` record | SQLite |
| C6 | C5 with retry and `RetryOnConcurrencyConflict` enabled → exactly one attempt; a new dispatch loads and evaluates the new state | SQLite |
| C7 | Each participant advances the revision by one per operation, also for an edit that changes nothing; revocation and dismissal do not advance it | SQLite |
| C8 | Two nested assignments of one role in one transaction → both succeed | SQLite |

- **Prove the tests first:** run C1–C3 against the code without the token and record that they
  fail there. State the result in the Task's report.
- **Synchronization:** a `SaveChangesInterceptor` holds the operation at its **revision-advance
  save**: the save in which a tracked `RoleEntity` has a modified `Revision`. The operation has
  then read the role and finished its validation. A signal releases it when the other
  operation has committed. Do not hold it at its *first* save: for bootstrap that is the nonce
  claim, before the role is read, so no conflict could occur. The code without the token has no
  advance save, so for that run the two commands of C1–C3 are held at their only save. A timeout
  may only fail a hung test, never order the operations.
- After every scenario, check the database through a fresh scope and context.

### SQL Server test setup

- Trait `Category=SqlServer`, and a new database per test, dropped afterwards.
- The server is the one named by `NEVO_TEST_SQLSERVER`, otherwise LocalDB when it is
  installed. With neither, the tests are reported as **skipped with the reason**, so a local
  `dotnet test` needs no Docker. The repository uses xunit 2.8.1, so set `Skip` in a custom
  fact/theory attribute; do not add a package for it.
- When the variable is set, an unreachable server is a **failure**, never a skip.
- Keep the setup reusable: `iam-startup-sync` and `iam-system-role-upgrade` use it with two and
  four hosts on one database.
- `Microsoft.EntityFrameworkCore.SqlServer` (10.0.16, already in `Directory.Packages.props`) is
  referenced only by the test project.
- **CI:** `.github/workflows/dotnet.yml` gets a SQL Server service container with a health
  check, and sets `NEVO_TEST_SQLSERVER` for the test step. The password is a throwaway value
  for that container, not a repository secret.

## Docs

- `docs/reference/packages/NEvo.Iam.md`:
  - the role boundary, the conflict and its public exception, and how to repeat an operation;
  - `READ COMMITTED` as the minimum isolation, and that a write by the host outside NEvo.Iam is
    not protected;
  - the `Revision` column in the host's next migration;
  - the limitation "SQL Server locking, RCSI … not verified" now names what C1–C4 verify and
    what is still not verified.
- `docs/reference/packages/NEvo.Iam.md`, schema readiness (note c70634c7): migrations must
  **complete before the host starts**, because catalog synchronization queries the tables at
  startup. Show a deployment migration step, or an awaited migration before the host starts.
  Remove `AddMigrationWorker<IamDbContext>()` as a first-start recipe, in the "Configuration"
  example and in the migrations section: the worker gives no completion guarantee. Keep the
  `AddNevoAuthorization(… UseNevoIam() …)` registration in the example.
- `docs/usage/authorization.md` (IAM section): the conflict, and how to repeat an operation.
- `docs/development/architecture-overview.md` and `docs/development/persistence-development.md`:
  the invariant, and the rule for later operations (advance the revision of every role the
  evaluation depends on; no bulk DML on these tables).
- `docs/development/testing-strategy.md` and `docs/development/local-setup.md`: the SQL Server
  tests, the variable, LocalDB, skipping and the CI service.
- `docs/development/transaction-model.md`, "Commit ownership (EF)" (note 8a4ba3d4): remove the
  stale sentence about `installOwnershipInterceptor: false`. The parameter no longer exists.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale generated
  indexes are an owner follow-up, not a blocker).
- `dotnet test tests/NEvo.Iam.Tests --filter Category=SqlServer` against a real server. Report
  which server was used. Skipped tests do not count as verified.
- No project under `src` references a SQL Server provider because of this Task.
