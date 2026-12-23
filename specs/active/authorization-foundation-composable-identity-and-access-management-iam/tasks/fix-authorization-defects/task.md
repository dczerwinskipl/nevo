# Fix the R-D1 and R-D2 authorization defects

First Task of the Specification (DEC-14). It fixes the two confirmed defects in the **current**
types, before the rewrite, with regression tests. It changes no public API shape.

## Scope

- **R-D1**: `ValidatePermissionMiddleware` (`src/NEvo.Messaging.Authorization/ValidatePermissionMiddleware.cs`)
  must require the user's permission name to equal `AllowPermissionAttribute.PermissionName`
  before it consults the scope validator. A user holding `X` with a matching scope is denied an
  operation requiring `Y` (AC1).
- **R-D2**: `UserContextMiddleware` must no longer restore user context from the
  client-controllable `user-context` header. Identity, roles and permissions come only from the
  registered providers (AC2, scenarios R1–R2 in architecture.md "Documentation & verification
  impact").
- Regression tests in `tests/NEvo.Messaging.Authorization.Tests`:
  - AC1: permission `X` with a matching scope does not satisfy a requirement for `Y`;
  - AC2: a `user-context` header supplied on the message context (as `/dispatch` copies envelope
    headers) establishes no identity, roles or permissions.
  Name the tests so that they can be re-targeted to `PermissionEnforcementMiddleware` and
  `AuthorizationContextMiddleware` when the rewrite lands (api-draft "Compatibility & migration
  notes").
- Docs: update `docs/project/known-issues.md` (mark "PermissionName not checked" and the
  `user-context` header trust issue resolved) and the affected statements in
  `docs/usage/authorization.md`.

## Out of scope

- Any redesign (later Tasks). Reserved-header stripping in `NEvo.Messaging` and the 403 mapping
  on `/dispatch` are done in `messaging-reserved-headers-and-http-status`.

## Verification

- `dotnet build NEvo.sln` and `dotnet test NEvo.sln` pass.
- `nevo-specflow docs check` passes.
