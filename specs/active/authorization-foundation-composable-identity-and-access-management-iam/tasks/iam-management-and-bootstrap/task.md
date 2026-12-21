# NEvo.Iam: authorized management commands, anti-escalation, audit queries and bootstrap

The management side of `src/NEvo.Iam` (R-I2, R-I3, R-I7, R-S7, R-S8, DEC-15, DEC-16;
architecture §7 and §7a).

**Open owner decision:** decision request 6ac9d05c ("Authority of the bootstrapped IAM
administrator over business permissions") decides how the bootstrap subject gets authority to
grant business permissions under the anti-escalation rule. Implement whatever the owner
decides. If it is still open when this Task starts, build and test everything else, leave
business-permission granting by the bootstrapped administrator unimplemented, and report it.
Do not choose an option yourself.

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
- Bootstrap hosted service (architecture §7 "Bootstrap"):
  - settings `Iam:Bootstrap:AdministratorSubject` and `Iam:Bootstrap:Nonce` (default
    `initial`);
  - it runs after `iam-administrator` is provisioned;
  - one transaction inserts `BootstrapRuns(nonce)`, assigns `iam-administrator` and writes
    the audit entry;
  - the loser of a unique-key race rolls back and treats bootstrap as done;
  - it does not restore a revoked assignment (a warning is logged);
  - a new nonce gives exactly one audited recovery run, even for the same subject (no
    subject uniqueness conflict, DEC-15);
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
- Bootstrap:
  - the first start assigns;
  - revoke then restart does not re-assign;
  - a new nonce re-assigns once;
  - a second new nonce for the same subject also runs once and is audited;
  - two service providers racing on one SQLite file produce exactly one assignment and one
    audit entry.

## Docs

- `docs/reference/packages/NEvo.Iam.md`: management operations, anti-escalation, audit
  coverage, and the bootstrap and recovery procedure.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
