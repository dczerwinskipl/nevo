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
read_when:
  - inspecting NEvo.Messaging.Authorization middleware and contracts
---

# NEvo.Messaging.Authorization

## Purpose

Enforce [`NEvo.Authorization`](NEvo.Authorization.md) permissions on messages and their handlers, and give handler code
the identity and access snapshot of the message being processed.

## When to use

When commands, queries or events declare permissions, or handlers check them while processing a message. See the
[authorization guide](../../usage/authorization.md).

## When not to use

A service that only checks permissions in HTTP endpoints or direct code needs `NEvo.Authorization` (and
[`NEvo.Web.Authorization`](NEvo.Web.Authorization.md)), not this package.

## Message authorization pipeline

`AddMessageAuthorization` on the `NevoAuthorizationBuilder` (inside `AddNevoAuthorization`) installs:

| Type | Stage | Behaviour |
|---|---|---|
| `AuthorizationContextMiddleware` | message `Authorization` (300) | Establishes the frame identity and an empty snapshot memo as the inheritable `AuthorizationFeature`. No provider call, never reads headers. Reuses the feature for the innermost frame, installs one for a differing frame (`Begin(B)`) and restores the previous in `finally`. |
| `PermissionEnforcementMiddleware` | handler `Authorization` (200) | Per invocation and attempt: pushes a fresh internal `HandlerAccessTracking`, collects `[RequirePermission<T>]` from the message type and the handler method (AND), and without requirements only calls `next()`. Otherwise: identity (`IdentityUnavailableException`), lazy snapshot (`AccessResolutionException`), applicable grant by id (`PermissionDeniedException`), then `EnsureAsync(message)` when a `For<TMessage>()` binding exists (scope plus kind-2 and kind-3 conditions), else presence only. |
| `ScopedAccessGuardMiddleware` | handler `Inbox + 50` (450), opt-in | After a `Right`, returns `Left(ScopedAccessNotEnforcedException)` when a required scoped permission was neither message-checked nor consulted by the handler; rolls back with the handler and message transaction and leaves the handler inbox unregistered. A duplicate delivery never reaches it. A dev/test tool. |
| inbound `IInboundHeaderPolicy` | `/dispatch` ingress | Rejects any `nevo-auth-*` key with `DelegationRejectedException` (an `UnauthorizedAccessException`; for its status see the [mapping of `NEvo.Messaging.Web`](NEvo.Messaging.Web.md#inbound-headers-and-status-mapping)). |
| `IOperationCaller` (internal) | handler `Operation` (350) | Registered via `TryAddScoped`. Resolves the caller key using `Principal.ToKey()` after stage 200 and refuses any `IRepeatableMessage` whose required scoped permission lacks a `For<TMessage>()` binding (naming the message and the permission). |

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

## Dependencies

`NEvo.Messaging` and `NEvo.Authorization`.

## Public surface

`AddMessageAuthorization`, `MessageAuthorizationOptions`, `AuthorizationContextMiddleware`,
`PermissionEnforcementMiddleware`, `ScopedAccessGuardMiddleware`, `AuthorizationFeature`,
`DelegationRejectedException` and `ScopedAccessNotEnforcedException`. Source:
`src/NEvo.Messaging.Authorization/Pipeline/`.

## Limitations

- Identity does not cross processes: a consumer of a dispatched message runs under its own identity.
- The guard needs an active transaction to roll anything back.

## Related packages

- [`NEvo.Messaging`](NEvo.Messaging.md): the pipeline this package extends.
- [`NEvo.Authorization`](NEvo.Authorization.md): permissions, checks and access providers.
- [`NEvo.Web.Authorization`](NEvo.Web.Authorization.md): the HTTP identity source.

## Examples and tests

`tests/NEvo.Messaging.Authorization.Tests/` covers the pipeline end to end (lazy resolution with the
message transaction and inbox, frame switch, guard, conditions, inbound policy, startup validation),
permission checks and stage ordering.
