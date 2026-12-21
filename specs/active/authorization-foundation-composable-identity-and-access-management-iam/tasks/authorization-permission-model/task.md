# Authorization permission model, grants, normalizer and local roles

First foundation Task of the rewrite (DEC-01–DEC-05, DEC-12) in `src/NEvo.Authorization`
(references only `NEvo.Core`; no ASP.NET Core, no EF).

## Scope

New public types, exactly as shaped in api-draft:
- Identity: `PrincipalKind`, `Principal` (`ToKey`/`ParseKey`, architecture §1a encoding),
  `ExecutionIdentity`, `IExecutionIdentitySource`, `IExecutionIdentityAccessor`.
- Permissions and scopes: `PermissionId`, `ScopeDimension`, `ScopeDimension<T>`,
  `PermissionDescriptor`, `Permission.Define(...)` builder, `IPermissionDefinition`,
  `RequirePermissionAttribute<T>`, `IRequirePermission`, `IPermissionRegistry`.
- Grants and providers: `ScopeConstraint` (`Values`, `Unrestricted`), `Grant`, `GrantProvenance`,
  `AccessSnapshot`, `AccessProviderCapabilities`, `AccessRequest`, `IAccessProvider`,
  `AccessSource`, `RoleDefinition`, `RoleAssignment`.
- `GrantNormalizer`, `NormalizationResult`, `GrantDiagnostic(Kind)` with the semantics of
  architecture §4 (intersection before union, undeclared dimension makes a grant inapplicable,
  missing declared dimension or empty `Values` means no access, additive union with no merging).
- Local roles: `LocalRolesBuilder`, `LocalRoleBuilder`, `AssignmentBuilder`, `ConstraintBuilder`,
  `LocalRoleAccessProvider` (capabilities per api-draft), `BindConfiguration`.
- Exceptions: `PermissionDeniedException`, `IdentityUnavailableException`,
  `AccessResolutionException`/`AccessResolutionFailure`, `AuthorizationConfigurationException`.
- DI: `AddNevoAuthorization`, `NevoAuthorizationBuilder` (`AddPermission`, `AddPermissionsFrom`
  scanning only the named assembly, `UseLocalRoles`, `UseAccessProvider`, `Configure`),
  `NevoAuthorizationOptions`, startup validation for: duplicate or conflicting ids, invalid id
  or dimension formats, zero or more than one `IAccessProvider`, `StrictGrantDiagnostics`.
- Compile the representative api-draft snippets that this Task's types cover (definitions,
  local-roles composition) in tests. Report a deviation from api-draft as a note instead of
  silently changing the shape.

The legacy types (`AuthDataScope`, `Role<T>`, `Permission<T>`, providers, `User<T>` ...) stay
in place and compiling until `replace-legacy-authorization-and-invoice-example` removes them.
Keep the solution building.

## Out of scope

Frames, memo, `IAuthorizer`, bindings and queries (next Tasks); messaging and HTTP adapters.

## Tests (new project `tests/NEvo.Authorization.Tests`, added to `NEvo.sln`)

- Normalizer table/property tests (AC4): correlated dimensions `(A,X) ∪ (B,Y)` never give `(A,Y)`,
  narrowing restriction, restriction not a subset (whole assignment invalid), undeclared and
  missing dimensions, empty sets, explicit `Unrestricted`, unparseable values, unknown role.
- Registry and startup validation (AC7 part): duplicate ids fail at startup; only the named
  assembly is scanned.
- `Principal` key round-trip including ids containing `:`; `user:x` ≠ `service:x`.
- Local roles: claim-based assignment, principal-keyed assignment, capabilities.

## Docs

- `docs/reference/packages/NEvo.Authorization.md`: new model (update further in later Tasks).

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
