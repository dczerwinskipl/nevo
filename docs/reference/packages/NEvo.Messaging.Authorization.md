---
id: packages.nevo-messaging-authorization
type: reference
title: NEvo.Messaging.Authorization
status: current
dependencies:
  - NEvo.Messaging
  - NEvo.Authorization
summary: >
  Message authorization pipeline: AuthorizationContextMiddleware (message stage 300),
  PermissionEnforcementMiddleware for [RequirePermission<T>] (handler stage 200), the opt-in
  ScopedAccessGuardMiddleware, the inbound nevo-auth-* header policy and AddMessageAuthorization.
  The legacy UserContext/AllowPermission types coexist until their removal.
read_when:
  - inspecting NEvo.Messaging.Authorization middleware and contracts
---

# NEvo.Messaging.Authorization

## Message authorization pipeline

`AddMessageAuthorization` on the `NevoAuthorizationBuilder` (inside `AddNevoAuthorization`) installs:

| Type | Stage | Behaviour |
|---|---|---|
| `AuthorizationContextMiddleware` | message `Authorization` (300) | Establishes the frame identity and an empty snapshot memo as the inheritable `AuthorizationFeature`. No provider call, never reads headers. Reuses the feature for the innermost frame, installs one for a differing frame (`Begin(B)`) and restores the previous in `finally`. |
| `PermissionEnforcementMiddleware` | handler `Authorization` (200) | Per invocation and attempt: pushes a fresh internal `HandlerAccessTracking`, collects `[RequirePermission<T>]` from the message type and the handler method (AND), and without requirements only calls `next()`. Otherwise: identity (`IdentityUnavailableException`), lazy snapshot (`AccessResolutionException`), applicable grant by id (`PermissionDeniedException`), then `EnsureAsync(message)` when a `For<TMessage>()` binding exists (scope plus kind-2 and kind-3 conditions), else presence only. |
| `ScopedAccessGuardMiddleware` | handler `Inbox + 50` (450), opt-in | After a `Right`, returns `Left(ScopedAccessNotEnforcedException)` when a required scoped permission was neither message-checked nor consulted by the handler; rolls back with the handler and message transaction and leaves the handler inbox unregistered. A duplicate delivery never reaches it. A dev/test tool. |
| inbound `IInboundHeaderPolicy` | `/dispatch` ingress | Rejects any `nevo-auth-*` key with `DelegationRejectedException` (an `UnauthorizedAccessException`, 403 through `NEvo.Messaging.Web`). |

`MessageExecutionStateProvider` (internal) replaces the default execution-state provider: the same
frame stack (`IExecutionIdentityScope`), then the message's `AuthorizationFeature`, plus the top
`HandlerAccessTracking` as the recording sink for `IAuthorizer`/`PermissionAccess`.

```csharp
services.AddNevoAuthorization(auth => auth
    .AddPermission<ApproveOrders>()
    .AddScopeBindings<OrderBindings>()
    .UseLocalRoles(...)
    .AddMessageAuthorization(o => o.EnableScopedAccessGuard = env.IsDevelopment()));

[RequirePermission<ApproveOrders>]
public record ApproveOrder(Guid CompanyId) : Command;
```

Startup validation (on start): a `[RequirePermission<T>]` on any handler-extracted message type or
handler method must reference a registered permission, and a `For<TMessage>()` binding of such a
message must cover every declared dimension (`AuthorizationConfigurationException`).

Failures at handler stage 200 are `Left`s outside the handler transaction but inside the message
transaction and inbox: the message transaction and its inbox row roll back, and a denial or resolution
failure is not retried. The guard keeps tracking an invocation that continues in a handler-level isolated child
context (for example `RequiresNew`), through an inheritable link to the invocation's tracker.

> The sections below describe the legacy `UserContextMiddleware`/`ValidatePermissionMiddleware`/
> `[AllowPermission]` types. They coexist with the pipeline above and are removed by the legacy-removal Task.

## Purpose

`NEvo.Messaging.Authorization` bridges `NEvo.Authorization`'s user/role/permission
providers into the message pipeline as two opt-in middleware:
`UserContextMiddleware<TId, TUser, TRoleDataScope>` (message-level, populates context) and
`ValidatePermissionMiddleware<TId, TUser>` (handler-level, enforces `[AllowPermission]`).

## When to use

Whenever handlers need permission checks based on the current user's roles. See
`docs/usage/authorization.md` for the complete end-to-end wiring walkthrough — there is
no DI registration helper, so manual setup is required either way.

## When not to use

If you don't need per-handler permission checks — e.g. a service with no user-facing
authorization concerns — skip this package entirely; `NEvo.Messaging` works without it.

## Responsibilities

- Populate a `UserContext<TId, TUser>` message-context feature only from
  `IUserProvider<TUser, TId>`/`IRoleProvider<TRoleDataScope>`/
  `IPermissionProvider<TRoleDataScope>` (`UserContextMiddleware<TId, TUser, TRoleDataScope>`);
  the `user-context` message header is never trusted.
- Enforce permission checks on handler methods annotated with `[AllowPermission(name,
  validatorType)]`, using a per-attribute `IDataScopeMessageValidator`
  (`ValidatePermissionMiddleware<TId, TUser>`).
- Define `UserContext<TId, TUser>` (user, roles, permissions — the last excluded from JSON
  serialization via `[JsonIgnore]`) and the `IDataScopeMessageValidator`/
  `IDataScopeMessageValidator<TDataScope, TMessage>` contract.

## Dependencies

Depends on `NEvo.Messaging` and `NEvo.Authorization` — see
`src/NEvo.Messaging.Authorization/NEvo.Messaging.Authorization.csproj`.

## Public surface

Grounded directly in `src/NEvo.Messaging.Authorization/*.cs`.

```csharp
public class UserContextMiddleware<TId, TUser, TRoleDataScope>(
    IUserProvider<TUser, TId> userProvider,
    IRoleProvider<TRoleDataScope> roleProvider,
    IPermissionProvider<TRoleDataScope> permissionProvider
) : IMessageProcessingMiddleware where TUser : User<TId> where TRoleDataScope : AuthDataScope;

[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public class AllowPermissionAttribute(string name, Type validatorType) : Attribute
{
    public string PermissionName { get; }
    public Type ValidatorType { get; }
}

public class ValidatePermissionMiddleware<TId, TUser>(IServiceProvider serviceProvider)
    : IMessageProcessingHandlerMiddleware where TUser : User<TId>;

public interface IDataScopeMessageValidator<TDataScope, TMessage>
    where TDataScope : AuthDataScope where TMessage : Message
{
    bool Validate(TDataScope dataScope, TMessage message);
}
```

`context.GetUserContext<TId, TUser>()` (a `MessageContextExtensions` helper, backed by
`IMessageContext`'s feature storage from [`NEvo.Messaging.md`](NEvo.Messaging.md)) is
how a handler reads the populated `UserContext<TId, TUser>` after `UserContextMiddleware` has
run.

### How permission validation actually works

`ValidatePermissionMiddleware<TId, TUser>` runs before the handler (it's an
`IMessageProcessingHandlerMiddleware`). For a handler method with an `[AllowPermission
(name, validatorType)]` attribute:

1. It instantiates `validatorType` via `ActivatorUtilities.CreateInstance` (DI-resolved
   constructor dependencies are supported).
2. It iterates the current user's permissions
   (`context.GetUserContext<TId, TUser>().UserPermissions`, populated earlier by
   `UserContextMiddleware`), skips those whose name differs from the attribute's
   `PermissionName`, and calls `validator.Validate(permission, message)` only for the
   rest.
3. Access is granted the moment **any** such permission validates successfully; if none do
   (including when the user has zero permissions), access is denied.

Only user permissions whose name equals `AllowPermissionAttribute.PermissionName` are
passed to the validator.

### What happens when validation fails

`ValidatePermissionMiddleware` short-circuits the handler-level middleware chain and
returns `Either<Exception, object>.Left(new Exception("Permission denied"))` — the
handler itself never runs. This propagates unchanged through
`IMessageProcessor.ProcessMessageAsync` (no exception is thrown; it's the `Left` side of
the returned `Either`, per NEvo's repository-wide error convention — see
[`NEvo.Core.md`](NEvo.Core.md)). If you're exposing this over HTTP via
`NEvo.Messaging.Web`, see `docs/project/known-issues.md` § "Authorization surfaces a
generic HTTP 500, not 403" for what a client actually sees.

## Configuration

**No DI registration helper exists.** `src/NEvo.Messaging.Authorization/
ServiceCollectionExtensions.cs` is an empty `public static class
ServiceCollectionExtensions { }` — unlike most other NEvo packages, there is no
`AddXxx()` convenience method. Register the providers and both middleware stages as follows.

```csharp
// 1. NEvo.Messaging + NEvo.Messaging.Cqrs (if you're using commands)
builder.Services.AddMessages();
builder.Services.AddCommands();

// 2. NEvo.Web.Authorization — supplies IUserProvider/IRoleProvider/IPermissionProvider
builder.Services.AddHttpContextAccessor();
builder.Services.AddClaimsAuthorization<Guid, User<Guid>, DefaultClaimUserProvider<Guid>, MyDataScope>();

// 3. This package — both middleware, registered manually
builder.Services.AddMessageProcessingMiddleware<UserContextMiddleware<Guid, User<Guid>, MyDataScope>>(
    MessageProcessingStage.Authorization);
builder.Services.AddMessageProcessingHandlerMiddleware<ValidatePermissionMiddleware<Guid, User<Guid>>>(
    MessageProcessingHandlerStage.Authorization);
```

The stage constants in `NEvo.Messaging.Handling` place authorization outside
the transaction and inbox of each respective chain regardless of registration
order. `UserContextMiddleware` loads permissions before message retry, transaction
and inbox. `ValidatePermissionMiddleware` checks each handler before its handler
transaction and inbox. The enclosing message transaction may already be active
at that point, and a message inbox hit can skip the handler chain entirely.

See `docs/usage/authorization.md` for the full end-to-end walkthrough with a worked
example.

## Limitations

- Legacy types only: no DI registration helper — see "Configuration". Both middleware must be
  wired up manually, in the right stage (message-level vs. handler-level).
- Permission-denied failures surface as a generic HTTP `500` when using
  `NEvo.Messaging.Web`'s default endpoint mapping, not `403` — see
  `docs/project/known-issues.md`.
- `AllowPermissionAttribute`'s constructor-time check that `validatorType` implements
  `IDataScopeMessageValidator<,>` is disabled — see `docs/project/known-issues.md`.

## Related packages

- [`NEvo.Messaging`](NEvo.Messaging.md) — the package this one extends.
- [`NEvo.Authorization`](NEvo.Authorization.md) — source of the user/role/permission
  providers this package bridges into the pipeline.
- [`NEvo.Web.Authorization`](NEvo.Web.Authorization.md) — the ASP.NET Core-facing
  provider implementations this package's middleware typically consumes.

## Examples and tests

`tests/NEvo.Messaging.Authorization.Tests/` covers the pipeline end to end (lazy resolution with the
message transaction and inbox, frame switch, guard, conditions, inbound policy, startup validation),
permission checks and stage ordering.
