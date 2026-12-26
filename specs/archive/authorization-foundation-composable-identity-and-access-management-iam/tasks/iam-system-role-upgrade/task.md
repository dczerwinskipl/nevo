# NEvo.Iam: host-approved upgrade of the system role

When a module adds IAM management permissions to `iam-administrator`, an existing database only
gets a proposal, and under strict anti-escalation nobody can apply it. The host operator can now
approve that exact version in configuration (DEC-26, architecture §7e "Approved system-role
upgrade"; owner decisions 25271b4d on note 550e2ab5 and 6b4a619e on note 47243afa). This Task runs
after `iam-startup-sync` and before `identity-management-ops`.

## Owner constraints (binding)

- The upgrade is an intentional change of the role **definition**. All existing holders of
  `iam-administrator` get the new IAM management permissions.
- The host operator enables it explicitly. It is audited, atomic and idempotent. A new version, a
  newly registered permission or a restart alone never expands access.
- An approval is for one specific upgrade, never a permanent opt-in to later additions.
- Business permissions are never granted through a system-role upgrade.
- Existing assignments and revocations are preserved.

## Scope (`src/NEvo.Iam`)

- **Option:** `IamOptions.SystemRoleUpgrade` (`Iam:SystemRoleUpgrade`), the template hash of the
  approved definition. It is the only new public member. No command and no endpoint.
- **`IamSystemRoleUpgrade`** (internal), a startup step after `IamCatalogSync` and before
  `IamBootstrap`: operation `iam.system-role.upgrade`, actor `system:iam-system-role-upgrade`, one
  audited operation in one transaction.
- **When it applies** (the state table in §7e is binding). The setting must equal the version of
  **this host's own** definition. Then:
  - the version is already the role's, or the proposal is `Applied`: no change and no record;
  - the proposal is `Pending` or `Dismissed`: the upgrade is applied. The earlier dismissal record
    stays unchanged.
  - An unset or different value changes nothing and never fails the start. A pending upgrade logs
    one Warning per start with the version, the added and removed permissions and the setting name,
    and says when the configured value does not match. A value that matches nothing, with no
    pending upgrade, gives an Information log.
- **Permissions** come from the host's verified `IamDefinitions.AdministratorTemplate()`, never from
  the JSON stored in the proposal. Only `iam-administrator` is handled; application templates still
  need an administrator.
- **Transaction** with the §7d protocol: read the role first, tracked, and check that it is the
  system role of this template; read the proposal and the permissions and decide; advance the
  revision; replace the permission rows, the display name and `TemplateHash`, and set the proposal
  to `Applied`. The state is saved first, then the record `iam.system-role.upgraded` with the
  proposal, the version, the previous version, the previous proposal status, the approval and the
  added and removed ids.
- **Repeat:** at most 5 attempts, each complete and in a new scope. Only
  `IamConcurrencyConflictException` from the advance and `DbUpdateConcurrencyException` from the
  state save count as a conflict; the audit save never does. Each lost attempt leaves one
  `Failed` / `concurrency-conflict` record. Any other failure stops the start.
- **`RoleTemplateProposal.Status` becomes a concurrency token** (no new column). In
  `ApplyRoleTemplateProposal` and `DismissRoleTemplateProposal` such a conflict is
  `Left(IamConcurrencyConflictException)`.
- **Unchanged:** `ApplyRoleTemplateProposal` keeps strict anti-escalation, also for
  `iam-administrator` and its holders (DEC-17). Bootstrap grants still reject IAM management
  permissions.

## Tests (`tests/NEvo.Iam.Tests`)

Use test management permissions; the real ones of `NEvo.Iam.Identity` are tested in
`identity-management-ops`.

| # | Test | Provider |
|---|---|---|
| U1 | A pending upgrade with no setting, with another value, and with a restart → the role is unchanged, the Warning names the version, the host starts | SQLite |
| U2 | The matching approval, then a restart → every holder has the new permissions, a revoked holder does not, assignments are unchanged; the proposal is `Applied` with one success record; the restart changes and records nothing | SQLite |
| U3 | After U2, a further definition with the old approval still set → the role is unchanged, with a new pending upgrade | SQLite |
| U4 | A fault between the revision advance and the commit → role, proposal, revision and success records unchanged; the next start applies it | SQLite |
| U5 | Two hosts, and four, start together with the approval → all start; applied once, with one success record | SQL Server |
| U6 | The step held at its advance while `AssignRole` of `iam-administrator` commits → the step repeats and applies. The reverse → the assignment conflicts | SQL Server |
| U7 | A dismissed proposal, then a restart → applied once; the record names the former status `Dismissed` and the approval; the dismissal record is unchanged. A dismissal racing the upgrade → the final status matches the role. A business permission added to the stored proposal JSON → not granted | SQLite |
| U8 | An administrator applies the same adding proposal by command → still denied | SQLite |

Use deterministic barriers and signals (interceptors, as in `iam-role-concurrency` and
`iam-startup-sync`), never delays. Check results through a fresh scope.

## Docs

- `docs/reference/packages/NEvo.Iam.md` and `docs/usage/authorization.md` (IAM section): how to find
  the version, approve it and verify the result; that every current holder gets the permissions;
  that the approval is spent once applied and can supersede a dismissal. In "Limitations", remove
  the case of the system role. Strict anti-escalation for administrators stays documented.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale generated
  indexes are an owner follow-up, not a blocker).
- `dotnet test tests/NEvo.Iam.Tests --filter Category=SqlServer` against a real server. Report
  which one. Skipped tests do not count as verified.
