---
id: packages.nevo-web-authorization
type: reference
title: NEvo.Web.Authorization
status: current
dependencies:
  - NEvo.Authorization
summary: >
  HTTP adapter for NEvo.Authorization: an execution identity source from HttpContext.User and
  nevo:perm:<id> endpoint policies (RequirePermission<T>). Despite the name, does not depend on NEvo.Web.
read_when:
  - inspecting NEvo.Web.Authorization HTTP identity and endpoint policies
---

# NEvo.Web.Authorization

## Purpose

`NEvo.Web.Authorization` turns `HttpContext.User` into an execution identity (`AddHttpIdentity`) and enforces
`RequirePermission<T>()` endpoint policies through `IAuthorizer`.

## When to use

An ASP.NET Core host whose callers are authenticated by ASP.NET Core (JWT bearer, cookies, and so on).

## When not to use

A host without HTTP. Trusted jobs and consumers open an identity with `IExecutionIdentityScope`
([authorization guide](../../usage/authorization.md)).

## Dependencies

Depends only on `NEvo.Authorization` among NEvo packages, plus the ASP.NET Core shared framework.
**It does not depend on `NEvo.Web`, despite the name.**

## Public surface

```csharp
namespace NEvo.Web.Authorization;

public sealed class HttpIdentityOptions
{
    public string SubjectClaimType { get; set; } = "sub";
    public string ClientIdClaimType { get; set; } = "client_id";
    public string PrincipalKindClaimType { get; set; } = "principal_kind";   // "user" | "service"
}

// NEvo.Authorization builder entry point (Microsoft.Extensions.DependencyInjection)
public static NevoAuthorizationBuilder AddHttpIdentity(this NevoAuthorizationBuilder builder,
    Action<HttpIdentityOptions>? configure = null);

// Microsoft.AspNetCore.Builder
public static RouteHandlerBuilder RequirePermission<TPermission>(this RouteHandlerBuilder builder) where TPermission : IPermissionDefinition;
public static RouteGroupBuilder RequirePermission<TPermission>(this RouteGroupBuilder builder) where TPermission : IPermissionDefinition;
```

`AddHttpIdentity` registers `IHttpContextAccessor`, the internal `HttpExecutionIdentitySource`
(`IExecutionIdentitySource`, priority 300) and the policy adapter.

Principal kind resolution from an authenticated `HttpContext.User`, first match wins:

1. a `principal_kind` claim (`user` / `service`) selects the kind; the id is `sub`, or `client_id` when `sub` is absent;
2. `client_id` present and `sub` absent or equal to `client_id` (RFC 9068 client-credentials tokens) → `Service(client_id)`;
3. `sub` present → `User(sub)`;
4. otherwise no identity.

An unknown `principal_kind` value (including `system`, which is trusted code only) is ignored and the remaining rules apply.
The `ClaimsPrincipal` is attached to the identity in memory only.

`RequirePermission<T>()` sets the policy `nevo:perm:<id>`. An internal `IAuthorizationPolicyProvider` serves
those policies (other names fall back to the default provider) and a requirement handler calls
`IAuthorizer` (presence check). Denied or missing identity → the requirement fails (403 through ASP.NET Core);
any other failure, such as an unavailable access provider, is thrown and never turns into an allow.
Endpoint checks complement message-level checks and do not replace them.

Roles from token claims are configured in `NEvo.Authorization` (`UseLocalRoles` with `AssignFromClaim` or
`AssignFromScopedClaim`), not in this package.

## Configuration

`AddHttpIdentity` wraps the registered `IAuthorizationPolicyProvider` (ASP.NET Core's default, or a host's own provider
registered before it) so ordinary policy names keep resolving; a provider the host registers *after*
`AddHttpIdentity` replaces the wrapper and disables `nevo:perm:` policies.

```csharp
builder.Services.AddNevoAuthorization(b => b
    .AddPermission<ExportReports>()
    .AddHttpIdentity()
    .UseLocalRoles(...));
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/export", Export).RequirePermission<ExportReports>();
```

## Limitations

- The package adds no ASP.NET Core middleware: the host still calls `UseAuthentication()`
  and `UseAuthorization()`. Authentication itself (JWT, cookies) stays the host's job.
- Endpoint policies are a presence check only; resource-level checks stay in handlers.

## Related packages

- [`NEvo.Authorization`](NEvo.Authorization.md): the only NEvo dependency.
- **Not** `NEvo.Web`: despite the name, no dependency exists.

## Examples and tests

- `tests/NEvo.Web.Authorization.Tests/Http/HttpIdentityTests.cs`
- `tests/NEvo.Web.Authorization.Tests/Http/HttpPipelineTests.cs` (real pipeline: 200, 403, provider failure)
