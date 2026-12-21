---
id: development.message-context
type: architecture
title: Message context
status: current
read_when:
  - modifying context propagation
  - adding context features
  - working with correlation or causation IDs
summary: >
  Describes IMessageContext, its propagation via AsyncLocal, header management,
  and the feature storage mechanism.
related:
  - development.messaging-pipeline
---

# Message context

## Subsystem responsibility

`IMessageContext` carries cross-cutting information through message processing without
requiring every handler to declare it as a parameter.

## Interface

Defined in `src/NEvo.Messaging/Context/`:

```csharp
interface IMessageContext
{
    IMessageContext CreateChildContext(IServiceProvider serviceProvider);
    MessageContextHeaders Headers { get; }
    IServiceProvider ServiceProvider { get; }
    Option<string> CorrelationId => Headers.CorrelationId;
    Option<string> CausationId => Headers.CausationId;
    T GetFeature<T>() where T : new();
    void SetFeature<T>(T value) where T : new();
}
```

`MessageContextHeaders` is a `Dictionary<string, string>` wrapper with typed accessors.

## Control and data flow

The scoped `IMessageContextProvider` caches its context. The accessor uses
`AsyncLocal` to make the current binding available across awaits.
`IMessageContextAccessor.BeginScope(context)` returns an `IDisposable`.
Dispose bindings in reverse order to restore the previous context, including
on failure. Disposal is idempotent. Setting or clearing the accessor replaces
the holder so a forked flow can no longer clear its parent's or sibling's binding.

For isolated processing, call `parent.CreateChildContext(childScope.ServiceProvider)`
and bind the child for the duration of the work. Parallel handlers, retry attempts
and isolated nested boundaries use this pattern. Each child has a copy of the
headers and its own feature dictionary. Features implementing
`INonInheritableMessageContextFeature`, including transaction execution state,
are excluded. Other feature values are shallow copies. Avoid concurrent mutation
of shared objects. Read transaction state through `GetTransactionContext()`.

## Built-in context population

The following middleware populate context automatically (see
`docs/development/messaging-pipeline.md`):

| Middleware | What it sets |
|---|---|
| `CorrelationIdMessageProcessingMiddleware` | `Headers.CorrelationId` — generated if absent |
| `CausationIdMessageProcessingMiddleware` | `Headers.CausationId` — set from incoming message |
| `UserContextMiddleware<TId, TUser, TRoleDataScope>` | Legacy: user identity and data scope as context features (removed with the legacy authorization types) |
| `AuthorizationContextMiddleware` (`NEvo.Messaging.Authorization`, message stage 300) | `AuthorizationFeature`: the frame's identity and snapshot memo; no provider call, never reads headers |
| `PermissionEnforcementMiddleware` (handler stage 200) | An internal `HandlerAccessTracking` per handler invocation and attempt |

### Authorization context features

`AuthorizationFeature` is **inheritable**: it references the authorization frame of the
processing (`Identity` plus that frame's `AccessSnapshotMemo`) and never holds
per-invocation state. Retry attempts, nested messages on the same context and in-process
child contexts share it, so they share one frame and one memo. It is created without a
provider call; the memo stays empty until the first permission-based need.
`AuthorizationContextMiddleware` reuses it when its frame is the innermost frame. For a
message dispatched inside `IExecutionIdentityScope.Begin(B)` it installs a feature for `B`
and restores the previous one in `finally`. Otherwise it opens a frame from the identity
source (HTTP); without an identity the feature holds `None`.

`HandlerAccessTracking` is **non-inheritable** (`INonInheritableMessageContextFeature`).
`PermissionEnforcementMiddleware` pushes a fresh one per handler invocation and attempt and
restores the previous one in `finally`, so sequential siblings, nested same-context messages
and retry attempts each have their own. It records which required permissions were checked
against the message and which handler code consulted (`IAuthorizer`, `PermissionAccess`,
`AuthorizedQuery` terminals) through the execution-state seam; the optional scoped-access
guard reads it. It records nothing until the middleware's own enforcement is finished, and
an inheritable internal `HandlerInvocationLink` points the isolated child context of a
handler-level `RequiresNew`/`Suppress` transaction at the same invocation tracker, so the guard
and the recording sink keep tracking the same handler continuation. Nested messages push their
own tracker, which takes precedence; retry attempts and parallel handlers are created outside the
invocation and never see the link.

## Reserved headers

Keys with the case-insensitive prefix `nevo-auth-` are
reserved (`ReservedHeaders` in `NEvo.Messaging.Context`). Untrusted input must never set
them, so they are stripped at every boundary:

- `/dispatch` ingress (`NEvo.Messaging.Web`): strip, then `IInboundHeaderPolicy.Admit`
  receives the removed key names (default policy admits all; a `Left` ends the request),
  then the remaining headers are copied into the context. With
  `AddMessageAuthorization` installed the policy returns
  `Left(DelegationRejectedException)` for any `nevo-auth-*` key, which maps to 403.
- `OutboxMessagePublishStrategy` persists stripped headers.
- `EntityFrameworkMessageOutbox` strips on save and on restore.
- `RestExternalMessageDispatchStrategy` sends the dispatching context's headers minus
  reserved ones.

## Feature storage

`GetFeature<T>()` / `SetFeature<T>(T)` provide typed ambient storage keyed by type.
This is used for user identity, authorization results, and other cross-cutting data
that must travel through the pipeline without changing handler signatures.
