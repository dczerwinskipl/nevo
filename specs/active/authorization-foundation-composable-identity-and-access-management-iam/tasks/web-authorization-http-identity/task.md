# HTTP identity source and endpoint permission policies

New HTTP adapter in `src/NEvo.Web.Authorization` (R-F3, R-F11; architecture §1a and §6). It
references `NEvo.Authorization` and the ASP.NET Core framework only, never messaging.

## Scope

- `HttpIdentityOptions` and the internal `HttpExecutionIdentitySource` (priority 300), resolving
  the principal kind in the order of architecture §1a: `principal_kind` claim → `client_id` with
  no `sub` or `sub == client_id` (RFC 9068) → `sub` → no identity. The `ClaimsPrincipal` is
  attached in memory only.
- Internal `PermissionPolicyProvider` for policies `nevo:perm:<id>` and a requirement handler that
  calls `IAuthorizer` (presence check), falling back to the default policy provider for other
  names.
- `PermissionEndpointExtensions.RequirePermission<TPermission>()` for `RouteHandlerBuilder` and
  `RouteGroupBuilder`.
- `AddHttpIdentity(configure)` registering `IHttpContextAccessor`, the identity source and the
  policy adapter.
- The new types coexist with the legacy claim providers until
  `replace-legacy-authorization-and-invoice-example` removes them. Keep the solution building.

## Tests (`tests/NEvo.Web.Authorization.Tests`)

- HTTP kind resolution: every §1a rule, including client-credentials tokens with `sub == client_id`
  and without `sub`, custom claim types, and no identity.
- Policy adapter: granted → 200, denied → 403, provider down → failure (never allow).
- `AddHttpIdentity` works without a manual `AddHttpContextAccessor`.

## Docs

- `docs/reference/packages/NEvo.Web.Authorization.md`.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
