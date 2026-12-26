# NEvo.Iam: one computation of effective access

Internal refactoring of `src/NEvo.Iam` (DEC-23, architecture §7c; owner decision f077bc80 on
note d3fdce5b). Today enforcement, inspection and anti-escalation each compose access
themselves. A later expansion added to one path would be missed by the others. **No behaviour
change and no public contract change.** It runs after `iam-role-concurrency` (same handlers)
and before `identity-sign-in-mfa`, which uses the component for the MFA rule.

## Scope

- **`NEvo.Iam.Management.IamEffectiveAccess`** (internal static) and the record
  `SubjectAccess(StoredAccess Stored, AccessSource Source)`, with the members in §7c:
  `ReadSubjectAsync`, `OfAssignment`, `OfGrant`, `OfRoleAdditionsAsync` and `Evaluate`. One
  private step, `Compose`, builds every `AccessSource`. It is the only place where NEvo.Iam
  may ever expand access.
- **Every path uses it** (§7c table): `IamAccessProvider`, `GetSubjectAccess`, `AssignRole`,
  `GrantPermission` and `RolePermissionChange`. Remove the direct `GrantNormalizer` calls and
  `StoredAccess.ToSource()`.
- **What stays as it is:**
  - `IamAccessProvider` keeps its public constructor;
  - the actor's side of anti-escalation still comes from the frame snapshot;
  - catalog resolution, DEC-03/DEC-04 validation and each handler's rejection rules stay in
    the handlers;
  - `CreateRole` and bootstrap do not use the component;
  - the role protocol of `iam-role-concurrency` (read the role first, validate, advance,
    write) keeps its order.
- **Unknown constraint kinds fail closed.** Name `Values` and `Unrestricted` explicitly, with
  failure as the default, in:
  - `PredicateComposer` (not applicable), and the validation step of `GrantNormalizer` (the
    grant is dropped);
  - `GrantNormalizer.Intersect` (an empty `Values` set for a pair it does not know);
  - `ScopeJson.ToWire` and `IamReadSide.ToDto` (`NotSupportedException`).
- No expansion hook, no new registration and no new public type (§9: extensions are designed
  only).

## Tests (`tests/NEvo.Iam.Tests`, `tests/NEvo.Authorization.Tests`)

| # | Test | Expected |
|---|---|---|
| E1 | A stored matrix: several scoped assignments, restrictions, direct grants, an invalid restriction, an unregistered permission, an empty set | The snapshot grants of `IAuthorizer`, `GetSubjectAccess.EffectiveGrants` and `Evaluate(ReadSubjectAsync)` are equal, provenance included |
| E2 | `AssignRole`, `GrantPermission`, `UpdateRolePermissions` and `ApplyRoleTemplateProposal`, on subjects with and without existing access | The evaluated candidate grants equal the subject's grants after the commit minus those before it, by provenance and permission |
| E3 | Property test over generated sets A and B of assignments and direct grants, over one set of roles. Use a fixed seed and print it on failure; add no package | `Evaluate(A ∪ B)` = `Evaluate(A) ∪ Evaluate(B)` |
| E4 | Source check over `src/NEvo.Iam` | `GrantNormalizer.Normalize` and `new AccessSource(` occur only in `IamEffectiveAccess` |
| E5 | The existing management, bootstrap, provider and C1–C8 suites | Pass with unchanged expectations |

## Docs

- `docs/reference/packages/NEvo.Iam.md`: the section on how access is computed (one
  computation for enforcement, inspection and anti-escalation; the three invariants of §7c).

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale generated
  indexes are an owner follow-up, not a blocker).
