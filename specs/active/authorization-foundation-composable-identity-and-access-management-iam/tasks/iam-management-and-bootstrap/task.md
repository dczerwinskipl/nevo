# NEvo.Iam: authorized management commands, anti-escalation, audit queries and bootstrap

Management side of `src/NEvo.Iam` (R-I2, R-I3, R-I7, R-S7, R-S8; architecture §7).

## Scope

- CQRS commands and queries of api-draft "NEvo.Iam" (the command list is binding; finalize the
  DTO shapes here): `CreateRole`, `UpdateRolePermissions`, `ApplyRoleTemplateProposal`,
  `DismissRoleTemplateProposal`, `AssignRole`, `RevokeAssignment`, `GrantPermission`,
  `RevokeGrant`, `GetCatalog`, `GetRoles`, `GetSubjectAccess` (assignments plus effective grants
  with provenance), `GetAuditLog`; `SubjectRef`, `ScopeDto`, `ScopeValueDto` with string ids only.
  Each carries `[RequirePermission<…>]` and is authorized by the local provider in-process (never
  over HTTP).
- Write validation against the catalog: permission exists, dimensions declared (DEC-04),
  restrictions are subsets of the assignment scope (DEC-03).
- Anti-escalation: the actor needs `iam.access.manage` and can only grant what they hold — every
  resulting effective grant must be covered by one of the actor's own effective grants; role edits
  apply the rule to every existing assignee.
- Every change audited in the same transaction.
- Bootstrap hosted service (architecture §7 "Bootstrap"): `Iam:Bootstrap:AdministratorSubject` and
  `Iam:Bootstrap:Nonce` (default `initial`); one transaction inserting `BootstrapRuns(nonce)`,
  assigning system role `iam-administrator` and writing the audit entry; unique-key loser rolls
  back and treats bootstrap as done; no restore after revocation (warning logged); new nonce =
  one audited recovery run; never creates users or passwords.

## Tests (`tests/NEvo.Iam.Tests`, SQLite)

- AC8: management denied without the permission; an administrator cannot grant beyond their own
  grants (scope widening, other permission, role edit affecting assignees); every change audited
  without credentials; `user:x` / `service:x` distinct.
- Validation errors for unknown permission, undeclared dimension, non-subset restriction.
- Bootstrap: first start assigns; revoke + restart does not re-assign; new nonce re-assigns once;
  two service providers racing on one SQLite file produce exactly one assignment and one audit
  entry.

## Docs

- `docs/reference/packages/NEvo.Iam.md`: management operations, anti-escalation, bootstrap and
  recovery procedure.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
