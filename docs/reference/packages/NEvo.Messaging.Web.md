---
id: packages.nevo-messaging-web
type: reference
title: NEvo.Messaging.Web
status: current
dependencies:
  - NEvo.Messaging
  - NEvo.Messaging.Cqrs
  - NEvo.Web
summary: >
  HTTP transport for messaging: REST dispatch to external services and ASP.NET Core
  route mapping for commands and generic message envelopes.
read_when:
  - inspecting NEvo.Messaging.Web HTTP transport and REST dispatch contracts
---

# NEvo.Messaging.Web

## Purpose

`NEvo.Messaging.Web` provides HTTP transport for the message pipeline in two
directions: dispatching messages to *other* services over REST
(`RestExternalMessageDispatchStrategy`), and exposing HTTP endpoints so *this* service
can receive messages/commands (`RoutesExtensions`).

## When to use

Whenever a service needs to dispatch commands to another NEvo-based service over HTTP,
or expose its own message/command endpoints. See `docs/usage/cross-service-messaging.md`
for the task-oriented walkthrough.

## When not to use

For purely internal (in-process) messaging with no cross-service HTTP dispatch, this
package isn't needed — use `NEvo.Messaging`/`NEvo.Messaging.Cqrs` directly.

## Responsibilities

- Dispatch a message externally over REST when configured to do so
  (`RestExternalMessageDispatchStrategy` implements `IExternalMessageDispatchStrategy`;
  `ShouldApply` checks whether the message type has REST routing configured).
- Map ASP.NET Core endpoints: a generic message-envelope dispatch endpoint
  (`MapMessagesEndpoints`) and a typed command endpoint
  (`MapCommandEndpoint<TCommand>`).
- Configure the REST client used for outbound dispatch, built on
  [`NEvo.Web`](NEvo.Web.md)'s HTTP client wrapper (`AddHttpClientServices`).

## Dependencies

Depends on `NEvo.Messaging`, `NEvo.Messaging.Cqrs`, and `NEvo.Web` — see
`src/NEvo.Messaging.Web/NEvo.Messaging.Web.csproj`'s `ProjectReference` entries (a
redundant direct reference to `NEvo.Core` is also present but not drawn as a separate
edge in `docs/development/package-boundaries.md` since it's already transitively
reachable via `NEvo.Messaging`).

**This is the one documented exception to `package-boundaries.md` rule 4** ("messaging
extension packages depend on `NEvo.Messaging` but not on each other") — this package
also depends on `NEvo.Messaging.Cqrs`, for its `Command`/`ICommandDispatcher`-based
route mapping (`MapCommandEndpoint<TCommand>`, `RoutesExtensions.cs`). Do not describe
messaging extension packages as fully independent of each other.

## Public surface

Grounded directly in `src/NEvo.Messaging.Web/*.cs`.

```csharp
public interface IRestMessageClientService
{
    Task<Either<Exception, Unit>> DispatchAsync(MessageEnvelopeDto messageEnvelopeDto, CancellationToken cancellationToken);
    Task<Either<Exception, TResult>> DispatchAsync<TResult>(MessageEnvelopeDto messageEnvelopeDto, CancellationToken cancellationToken);
}
```

```csharp
namespace Microsoft.AspNetCore.Routing;

public static class RoutesExtensions
{
    public static RouteGroupBuilder MapMessagesEndpoints<T>(this T routeBuilder, string prefix = "/api/messages") where T : IEndpointRouteBuilder;
    public static RouteHandlerBuilder MapCommandEndpoint<TCommand>(this IEndpointRouteBuilder routeBuilder, string routeName) where TCommand : Command;
}
```

`MapMessagesEndpoints` maps `POST {prefix}/dispatch`, accepting a generic
`MessageEnvelopeDto` and routing it through `IMessageProcessor`. `MapCommandEndpoint`
maps a single typed command directly to `ICommandDispatcher.DispatchAsync` (from
[`NEvo.Messaging.Cqrs`](NEvo.Messaging.Cqrs.md)). `MapQueryEndpoint` does the same for queries.

### Inbound headers and status mapping

`/dispatch` strips reserved headers (`nevo-auth-*`; see
[`NEvo.Messaging`](NEvo.Messaging.md)) from the incoming envelope, passes the removed key
names to `IInboundHeaderPolicy.Admit` (a `Left` ends the request) and copies only the
remaining headers into the message context. `RestExternalMessageDispatchStrategy` sends the
dispatching context's headers minus reserved ones.

Every endpoint (command, query, `/dispatch`) maps a `Left` as follows:

| `Left` | Status |
|---|---|
| `UnauthorizedAccessException` and subclasses, as the outermost error | 403 |
| `ResourceNotFoundException` and subclasses, as the outermost error | 404 |
| a concurrency conflict | 409 |
| anything else, including `KeyNotFoundException` | 500 |

An event received at `/dispatch` is the exception: its conflict is 500, so the sender can
send the event again.

### Concurrency conflicts

A conflict is [`ConcurrencyConflictException`](NEvo.Transactions.md#concurrency-conflicts)
or a type derived from it, found by `ConcurrencyConflictException.Find`: also as the cause of
another exception, or as the only error of an `AggregateException`. So a conflict of an event
handled in the publisher's host answers the publishing command with 409. An
`AggregateException` with several errors and an uncertain commit stay 500, and so does a 403
or 404 inside another error. A module writes no code for this and cannot replace the code.

The problem details carry two more members, and `detail` is the message of the conflict:

```json
{
  "status": 409,
  "detail": "The data was changed meanwhile. Look again and repeat.",
  "nevoOutcome": "refused",
  "nevoCode": "concurrency-conflict"
}
```

409 means that somebody else changed the data first. It does not always mean that nothing was
stored; see [Events](../../usage/events.md#concurrency-conflicts).

**Changed for existing clients:** a conflict was 500 and is now 409. A client or resilience
handler that repeats every 5xx no longer repeats it. This includes a caller of `/dispatch` in
another host that sends a command: its HTTP request fails with 409 and is not repeated.

## Configuration

```csharp
builder.Services.AddMessages();               // NEvo.Messaging
builder.Services.AddCommands();                // NEvo.Messaging.Cqrs
builder.Services.AddRestMessageDispatcher(configure =>
{
    // HttpClientServiceConfiguration — see NEvo.Web.md
}, typeof(MyExternalCommand));
```

The single-argument `AddRestMessageDispatcher()` overload registers only
`IRestMessageClientFactory`/`IExternalMessageDispatchStrategy`; the overload above also
wires up the HTTP client (`AddHttpClientServices`, from `NEvo.Web`) and marks the given
message types as externally-routed. On the receiving side, map endpoints in
`Program.cs`:

```csharp
app.MapMessagesEndpoints();
app.MapCommandEndpoint<CreateOrder>("/api/orders");
```

See `docs/usage/cross-service-messaging.md` for the full end-to-end walkthrough.

## Limitations

- `AddRestMessageDispatcher`'s single-argument overload's configuration API may change
  shape in a future revision (currently a delegate, may move to a builder pattern).
- `MapCommandEndpoint`'s success/failure branches currently write to `Console.WriteLine`
  — no structured logging.
- Only `UnauthorizedAccessException` (403), `ResourceNotFoundException` (404) and a
  concurrency conflict (409) have a dedicated status; every other `Left` is a generic 500.
- A host that uses EF Core without NEvo's EF integration, or a handler that wraps the EF Core
  exception in its own type, gets 500: NEvo does not know that conflict.

## Related packages

- [`NEvo.Messaging`](NEvo.Messaging.md), [`NEvo.Messaging.Cqrs`](NEvo.Messaging.Cqrs.md)
  — both real dependencies (see "Dependencies").
- [`NEvo.Web`](NEvo.Web.md) — provides the underlying HTTP client wrapper this
  package's REST dispatch is built on.

## Examples and tests

No dedicated `tests/NEvo.Messaging.Web.Tests/` project exists in this repository today.
