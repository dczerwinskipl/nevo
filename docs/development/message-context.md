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
| `UserContextMiddleware<TId, TUser, TRoleDataScope>` | User identity and data scope as context features |

## Reserved headers

Keys with the case-insensitive prefix `nevo-auth-`, and the legacy `user-context` key, are
reserved (`ReservedHeaders` in `NEvo.Messaging.Context`). Untrusted input must never set
them, so they are stripped at every boundary:

- `/dispatch` ingress (`NEvo.Messaging.Web`): strip, then `IInboundHeaderPolicy.Admit`
  receives the removed key names (default policy admits all; a `Left` ends the request),
  then the remaining headers are copied into the context.
- `OutboxMessagePublishStrategy` persists stripped headers.
- `EntityFrameworkMessageOutbox` strips on save and on restore.
- `RestExternalMessageDispatchStrategy` sends the dispatching context's headers minus
  reserved ones.

## Feature storage

`GetFeature<T>()` / `SetFeature<T>(T)` provide typed ambient storage keyed by type.
This is used for user identity, authorization results, and other cross-cutting data
that must travel through the pipeline without changing handler signatures.
