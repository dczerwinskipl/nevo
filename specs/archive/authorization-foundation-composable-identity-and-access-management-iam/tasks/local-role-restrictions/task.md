# NEvo.Authorization: restrictions on permissions a local role does not grant

A mistyped permission id in a configured restriction (for example `invoices.updat`) is silently
ignored today, and the intended permission keeps the full scope. DEC-34 (architecture §4, note
9ca3cdea) makes it an error. A small Task, independent of the identity hardening. It also adds one
missing `NEvo.Iam` test (note 7b726663, item 1).

## Scope (`src/NEvo.Authorization`)

- **`LocalRolesBuilder.Build()`** checks the static configuration once, after all roles are known:
  - `Assign` and `BindConfiguration`: when **that role** does not grant the restricted permission,
    the assignment contributes nothing;
  - `AssignFromClaim(type, configure)`: a mistake only when **no defined role** grants it; then that
    claim source contributes nothing. Otherwise each role gets the restrictions of the permissions
    it grants, and a role that grants none of them is not affected;
  - `AssignFromScopedClaim` already contributes nothing in that case and does not change.
- **Diagnostic:** `GrantDiagnosticKind.RestrictionOnUngrantedPermission`, one per mistake, in the
  internal `LocalRolesDefinition.Diagnostics`. With `StrictGrantDiagnostics` startup fails, together
  with the normalizer's diagnostics. Otherwise each is logged once as a Warning at startup.
- **Unchanged:** `GrantNormalizer`, `AccessSource`, and stored IAM assignments, where a later role
  edit may legitimately leave such a restriction behind.

## Tests

`tests/NEvo.Authorization.Tests`:
- `Assign` and `BindConfiguration` with a permission the role does not grant → the assignment gives
  nothing; strict startup fails; normal startup logs one Warning.
- `AssignFromClaim` with two roles, one of which grants the permission → both roles work, the
  restriction applies to the one, and strict startup passes.
- `AssignFromClaim` with a permission no role grants → nothing granted; strict startup fails;
  normal startup logs one Warning.

`tests/NEvo.Iam.Tests` (`SystemRoleUpgradeTests`, SQLite; no production change expected):
- A conflict in **every** attempt of the system-role upgrade → five `Failed` /
  `concurrency-conflict` records; the start fails with the documented message and
  `IamConcurrencyConflictException` as the cause; role and proposal unchanged.

## Docs

- `docs/reference/packages/NEvo.Authorization.md`: the rule per form and the diagnostic.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale generated
  indexes are an owner follow-up, not a blocker).
