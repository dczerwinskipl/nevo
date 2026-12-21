# NEvo.Iam: authorized management commands, anti-escalation, audit queries and bootstrap

The management side of `src/NEvo.Iam` (R-I2, R-I3, R-I7, R-S7, R-S8, DEC-15, DEC-16;
architecture §7 and §7a).

**Owner decision DEC-17** (decision f2d1a158 on request 6ac9d05c): explicit bootstrap grants.
`iam-administrator` holds only the IAM management permissions and never exempts its holder from
anti-escalation. Business authority comes only from explicit bootstrap grants or from normal,
anti-escalation-checked delegation. Bootstrap is host-controlled trust establishment, not a
bypass (architecture §7 "Bootstrap grants").

## Scope

- The CQRS commands and queries of api-draft "NEvo.Iam". The command list is binding; finalize
  the DTO shapes here.
  - Commands: `CreateRole`, `UpdateRolePermissions`, `ApplyRoleTemplateProposal`,
    `DismissRoleTemplateProposal`, `AssignRole`, `RevokeAssignment`, `GrantPermission`,
    `RevokeGrant`.
  - Queries: `GetCatalog`, `GetRoles`, `GetSubjectAccess` (assignments plus effective
    grants with provenance), `GetAuditLog`.
  - Wire types: `SubjectRef`, `ScopeDto`, `ScopeValueDto`, with string ids only.
  - Each message carries `[RequirePermission<…>]` and is authorized by the local provider
    in-process, never over HTTP.
- Write validation against the catalog: the permission exists, its dimensions are declared
  (DEC-04), and restrictions are subsets of the assignment scope (DEC-03). One subject can hold
  any number of assignments and grants (DEC-15).
- Anti-escalation:
  - the actor needs `iam.access.manage`;
  - the actor can only grant what they hold: every resulting effective grant must be
    covered by one of the actor's own effective grants;
  - role edits apply the rule to every existing assignee.
- Audit (DEC-16):
  - every successful change is recorded through the transactional writer;
  - every denied or failed management command (authorization denial, validation failure,
    anti-escalation refusal) is recorded through the failure writer, with outcome and
    reason;
  - `GetAuditLog` needs `iam.audit.read`.
- Anti-escalation applies to **every** management operation, including those of
  `iam-administrator` holders (DEC-17). There is no administrator exemption.
- Bootstrap hosted service (architecture §7 "Bootstrap"):
  - settings `Iam:Bootstrap:AdministratorSubject`, `Iam:Bootstrap:Nonce` (default `initial`) and
    the optional list `Iam:Bootstrap:Grants` (`IamOptions.BootstrapGrants`, api-draft);
  - it runs after `iam-administrator` is provisioned and after catalog sync;
  - **validation before any write:** every grant id must be well formed and registered in the
    catalog (not `Missing`). A failure ends bootstrap with an error and writes nothing (no
    `BootstrapRuns` row, assignment, grant or audit). The failure is logged, and it is also
    recorded through the failure audit writer;
  - **one transaction** inserts `BootstrapRuns(nonce)`, assigns `iam-administrator` and writes
    one direct grant per configured permission (`Unrestricted` on each declared dimension,
    provenance `bootstrap:<nonce>`, no tenant or other boundary bypass), plus the audit
    records. All of it commits or none of it does;
  - the loser of a unique-key race rolls back and treats bootstrap as done;
  - a consumed nonce does nothing: no assignment, no grants, even if the list has changed;
  - it does not restore a revoked assignment or grant (a warning is logged);
  - a new nonce gives exactly one audited recovery run, even for the same subject (no subject
    uniqueness conflict, DEC-15), and grants exactly its configured list;
  - a permission registered later is never granted automatically, to anyone (R-S7);
  - it never creates users or passwords.

## Tests (`tests/NEvo.Iam.Tests`, SQLite)

- **Fresh host end to end:**
  1. empty database;
  2. sync provisions `iam-administrator`;
  3. bootstrap assigns it to the configured subject;
  4. under that subject's identity, IAM management commands succeed: `CreateRole` with
     IAM permissions, `AssignRole` of an IAM role to another subject, `GetAuditLog`;
  5. each change is audited.
- AC8:
  - management is denied without the permission, and the denial is audited;
  - an administrator cannot grant beyond their own grants (scope widening, another
    permission, a role edit affecting assignees), and each refusal is audited;
  - no credentials appear in audit records.
- DEC-15: `AssignRole` twice for one subject with different scopes, plus two
  `GrantPermission`s, are all stored and returned by `GetSubjectAccess`; `user:x` and
  `service:x` stay separate.
- Validation errors: unknown permission, undeclared dimension, non-subset restriction.
- Bootstrap and delegation (DEC-17), all integration tests on SQLite:
  - the first start assigns `iam-administrator` and the configured grants; each is audited;
  - **successful delegation:** the bootstrap subject, holding `invoices.read` `Unrestricted`
    from bootstrap, assigns `accountant` to another subject scoped to company A, and that
    subject's snapshot then allows only A;
  - **grant not held:** the bootstrap subject tries to grant a permission it does not hold
    (`AssignRole` and `GrantPermission`) → refused and audited, store unchanged;
  - **scope escalation:** a delegate holding `invoices.read@{A}` with `iam.access.manage` tries
    to grant `@{A,B}` or `Unrestricted` → refused and audited;
  - **no administrator exemption:** an `iam-administrator` holder without business grants
    cannot grant a business permission;
  - **replay:** a restart with the consumed nonce and a changed grant list adds nothing;
  - **audited recovery:** a new nonce with an extended list grants the new permission once and
    is audited as recovery; a second new nonce for the same subject also runs once;
  - **atomic failure:** an unknown, `Missing` or malformed permission id → nothing is written
    (no run row, assignment, grant or audit of a success), and a later valid start with the
    same nonce succeeds;
  - **no automatic grants:** registering a new permission after bootstrap (catalog sync) gives
    nobody a grant: not the bootstrap subject, not `iam-administrator` holders;
  - revoke then restart does not re-assign;
  - two service providers racing on one SQLite file produce exactly one run, one assignment,
    one set of grants and one set of audit entries.

## Docs

- `docs/reference/packages/NEvo.Iam.md`: management operations, anti-escalation, audit
  coverage, and the bootstrap and recovery procedure.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
