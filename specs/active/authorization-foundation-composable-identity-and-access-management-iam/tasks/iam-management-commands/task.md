# NEvo.Iam: authorized management commands, anti-escalation, audit queries and bootstrap

Replaces `iam-management-bootstrap`, with the same scope, on NEvo.Audit (R-I2, R-I3, R-I7,
R-S7, R-S8, DEC-15, DEC-16, DEC-17, DEC-18, DEC-19, DEC-22; architecture §7, §7a, §7b and §2b;
`audit.md` §3, §5 and §9). Builds on `iam-catalog-and-provider` and `iam-on-audit`.
- **Failure records** are written once per root by the NEvo.Audit outcome observer, from the
  foundation's final outcome tree. They are never written directly, and not by message
  middlewares.
- **Success records** go through `IAuditLog.Record(new AuditEvent(...))`.
- **Audited operations:**
  - commands are audited through NEvo.Messaging.Audit: `[Audited("<operation>")]` on each IAM
    command handler, on the `"nevo-iam"` store, with entry stage 150 and execution stage 460;
  - hosted work uses `IAuditedExecutor`.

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
  - Each command handler carries `[Transactional(StoreKey = IamPersistence.StoreKey)]` (the
    same `TransactionPolicy` model as direct calls) and is an audited operation
    (`[Audited]`, NEvo.Messaging.Audit stages 150/460). Denials, duplicates and invocations
    are classified by the NEvo.Audit observer. Every state change records its success event
    through `IAuditLog` with the operation's own `OperationId`.
- Write validation against the catalog: the permission exists, its dimensions are declared
  (DEC-04), and restrictions are subsets of the assignment scope (DEC-03). One subject can hold
  any number of assignments and grants (DEC-15).
- Anti-escalation:
  - the actor needs `iam.access.manage`;
  - the actor can only grant what they hold: every resulting effective grant must be
    covered by one of the actor's own effective grants;
  - role edits apply the rule to every existing assignee.
- Audit (DEC-16, DEC-18):
  - every successful change records a success audit record in the same transaction;
  - a denied or failed management command (authorization denial, validation failure,
    anti-escalation refusal) gets **no** direct failure write. It returns its `Left`, and
    the NEvo.Audit observer classifies it and writes the failure record once, from the final
    outcome;
  - `GetAuditLog` needs `iam.audit.read` and reads `AuditRecords()` through the read-only
    context factory (no tracking).
- Anti-escalation applies to **every** management operation, including those of
  `iam-administrator` holders (DEC-17). There is no administrator exemption.
- Bootstrap hosted service (architecture §7 "Bootstrap"):
  - settings `Iam:Bootstrap:AdministratorSubject`, `Iam:Bootstrap:Nonce` (default `initial`) and
    the optional list `Iam:Bootstrap:Grants` (`IamOptions.BootstrapGrants`, api-draft);
  - it runs after `iam-administrator` is provisioned and after catalog sync;
  - **validation before any write:** every grant id must be well formed, registered in the
    catalog (not `Missing`), and a **business** permission. IAM management permissions (those of
    `NEvo.Iam` and `NEvo.Iam.Identity`, identified by defining assembly, not by id prefix) are
    rejected. On failure:
    - no state and no success audit are written (no `BootstrapRuns` row, assignment or grant);
    - exactly one `bootstrap.validation-failed` record is written by the NEvo.Audit failure
      writer, with the offending ids and no secrets;
    - the host fails to start;
  - it runs as an audited operation through `IAuditedExecutor` (store key `"nevo-iam"`) in one
    coordinator transaction on `"nevo-iam"`;
  - **one transaction** inserts `BootstrapRuns(nonce)`, assigns `iam-administrator` and writes
    one direct grant per configured permission (`Unrestricted` on each declared dimension,
    provenance `bootstrap:<nonce>`, no tenant or other boundary bypass), plus the audit
    records. All of it commits or none of it does;
  - the loser of a unique-key race rolls back and treats bootstrap as done. A lost race is not a
    failed security operation: it writes no failure audit, only an Information log;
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
  - **atomic failure:** an unknown, `Missing` or malformed permission id, and a registered IAM
    management permission (for example `iam.access.manage`), each:
    - write no run row, assignment, grant or success audit;
    - leave exactly one `bootstrap.validation-failed` failure record, checked in a fresh
      scope;
    - fail host start.
    A later valid start with the same nonce succeeds;
  - **no automatic grants:** registering a new permission after bootstrap (catalog sync) gives
    nobody a grant: not the bootstrap subject, not `iam-administrator` holders;
  - revoke then restart does not re-assign;
  - two service providers racing on one SQLite file produce one run, one assignment, one grant
    per configured permission and that run's success audit entries exactly once. The loser
    leaves no records and no failure audit.
- §7b tests owned by this Task, on a SQLite file database with fresh-scope checks:
  - **T11:** an IAM command dispatched inside a business-store transaction → the guarantee
    exception §7b names (store mismatch on join), with no IAM row;
  - **T16:** nested and joined IAM commands, with the inner one failing: exactly one failure
    record per failed operation, written once by the NEvo.Audit observer for the root;
  - **T22:** a stage-200 denial with a message transaction enabled → exactly one `Denied`
    record after the `ROLLBACK`;
  - **T23:** a handler-inbox duplicate → no completeness failure and no record for the
    duplicate.

## Docs

- `docs/reference/packages/NEvo.Iam.md`: management operations, anti-escalation, audit
  coverage, the bootstrap and recovery procedure (bootstrap grants, rejected IAM management
  permissions, validation failure audit), and dispatching IAM commands as their own messages
  (no IAM and business atomicity).

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale
  generated indexes are an owner follow-up, not a blocker).
