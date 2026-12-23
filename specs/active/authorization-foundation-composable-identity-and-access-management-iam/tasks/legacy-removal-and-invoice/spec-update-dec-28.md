# Specification update: DEC-28, scoped role assignment from trusted claims

The owner approved this extension in the session of `legacy-removal-and-invoice` (attempt 1): extend
the claim-based role assignment of `LocalRoles` to support scoped assignments, reusing grant and
scope abstractions, with explicit scope configuration and resolution from trusted claims, no implicit
cross products between independent role and scope claims, fail-closed behaviour and explicit
`Unrestricted`. The implementation and tests are in this Task's commit. This Task cannot write the
Specification documents, so the exact text to apply is here.

## decisions.md: add after DEC-27

| DEC-28 | **Scoped role assignment from trusted claims** (owner decision in the session of `legacy-removal-and-invoice`, attempt 1). `LocalRoles` gets two explicit forms next to the unscoped `AssignFromClaim`: a configured scope for every role of a claim type, and `AssignFromScopedClaim`, where one claim value carries one role **and that role's own scope and restrictions** (`roleId;company=a,b;invoices.update:company=a`). It reuses `RoleAssignment`, `ScopeConstraint` and `GrantNormalizer`; unrestricted needs an explicit `*`; anything malformed, unknown or not a subset contributes nothing. Independent role and scope claims are never crossed. No example-specific `IAccessProvider` is needed. | Without it a claim-assigned role could never grant a company-scoped permission, so AC5 could not run in the claims mode (AC6 a). Per-value scope keeps the relationship between a role and its scope, as correlated dimensions do (DEC-04). Rejected: a separate scope claim combined with role claims (an implicit cross product), and an example-local provider. |

## api-draft.md: replace the section "NEvo.Authorization: local roles"

### NEvo.Authorization: local roles

```csharp
public sealed class LocalRolesBuilder
{
    public LocalRoleBuilder Role(string roleId);
    public LocalRolesBuilder AssignFromClaim(string claimType = "role");      // claim value = roleId, unscoped
    public LocalRolesBuilder AssignFromClaim(string claimType, Action<AssignmentBuilder> configure);   // every role of this claim type gets the configured scope
    public LocalRolesBuilder AssignFromScopedClaim(string claimType = "role");   // claim value = "roleId;dimension=v1,v2;permission.id:dimension=v1": one role with its own scope (DEC-28)
    public LocalRolesBuilder Assign(Principal principal, string roleId, Action<AssignmentBuilder>? configure = null);
    public LocalRolesBuilder Grant(Principal principal, PermissionId permission, Action<ConstraintBuilder>? configure = null);
    public LocalRolesBuilder BindConfiguration(IConfigurationSection section);   // same model from appsettings
}
public sealed class LocalRoleBuilder
{
    public LocalRoleBuilder Grants<TPermission>() where TPermission : IPermissionDefinition;
}
public sealed class AssignmentBuilder
{
    public AssignmentBuilder Scope<T>(ScopeDimension<T> dimension, params T[] values) where T : IParsable<T>;
    public AssignmentBuilder ScopeUnrestricted(ScopeDimension dimension);
    public AssignmentBuilder Restrict<TPermission, T>(ScopeDimension<T> dimension, params T[] values)
        where TPermission : IPermissionDefinition where T : IParsable<T>;
}
```

`LocalRoleAccessProvider.Capabilities` is `Grants | SubjectResolution` when no
`AssignFromClaim`/`AssignFromScopedClaim` is configured. Otherwise it is `Grants` only, because
claim-based assignments can only describe the actor.

**Claim-assigned roles and scope (DEC-28).** The plain `AssignFromClaim("role")` is unscoped, so
a scoped permission gets no access through it (`MissingDeclaredDimension`, fail closed). Scope
reaches a claim-assigned role in exactly two explicit ways, both reusing `RoleAssignment`,
`ScopeConstraint` and `GrantNormalizer`:
- `AssignFromClaim(type, a => a.Scope(...).Restrict<...>(...))`: configured scope, applied to every
  role value of that claim type; it is configuration, never derived from other claims.
- `AssignFromScopedClaim(type)`: **each claim value is one assignment** that carries its role and
  that role's own scope: `roleId[;dimension=v1,v2|*][;permission.id:dimension=v1,v2|*]`. The first
  kind of segment is the assignment scope (`*` is the explicit `Unrestricted`; an empty list means
  no access), the second a per-permission restriction that must be a subset of the scope (otherwise
  the whole assignment is ignored with a `RestrictionNotSubset` diagnostic). Values never contain
  `;`, `,`, `=` or `:`. A malformed value, an unknown role, a duplicate dimension or an invalid
  permission id contributes nothing (fail closed). Two values for one role are two separate
  assignments, so their scopes are never merged. A separate `company` claim is **not** a scope
  source: independent role and scope claims are never crossed. Claims are trusted only because the
  host validated the token. A claim type is assigned in one way only; assigning it with two
  different scopings throws `AuthorizationConfigurationException`. `BindConfiguration` also accepts
  `ScopedClaimType`. Startup `StrictGrantDiagnostics` validates the shape of the plain and the
  configured form; scoped claim values are only known per request.


## Addendum: restrictions on permissions the role does not grant

A scoped claim value whose restriction names a permission its role does not grant (a typo such as `invoices.updat`, or a registered permission outside the role) contributes **nothing**; otherwise the restriction would be dropped and the permission would get the whole scope. Tests: `A_restriction_on_a_permission_the_role_does_not_grant_makes_the_value_grant_nothing`.

Not changed here, for the owner: the shared `GrantNormalizer` behaves the other way for *configured* restrictions (`Assign(...).Restrict<...>` and `BindConfiguration`): a restriction on a permission the role does not grant is silently ignored, so that permission keeps the full assignment scope. That predates this Task. Consider rejecting it (diagnostic or startup failure) in a later change.
