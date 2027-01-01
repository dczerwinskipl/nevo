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
  HTTP transport for messaging: REST dispatch to external services, delivery of outbox
  events over REST, and ASP.NET Core route mapping for commands and generic message envelopes.
read_when:
  - inspecting NEvo.Messaging.Web HTTP transport and REST dispatch contracts
---

# NEvo.Messaging.Web

## Purpose

`NEvo.Messaging.Web` provides HTTP transport for the message pipeline in two
directions: sending messages to *other* services over REST (commands and queries with
`RestExternalMessageDispatchStrategy`, events of the outbox with `AddRestEventReceiver`), and exposing HTTP endpoints so *this* service
can receive messages/commands (`RoutesExtensions`).

## When to use

Whenever a service needs to dispatch commands or queries to another NEvo-based service over HTTP,
or expose its own message/command endpoints. See `docs/usage/cross-service-messaging.md`
for the task-oriented walkthrough.

## When not to use

For purely internal (in-process) messaging with no cross-service HTTP dispatch, this
package isn't needed — use `NEvo.Messaging`/`NEvo.Messaging.Cqrs` directly.

## Responsibilities

- Dispatch a message externally over REST when configured to do so
  (`RestExternalMessageDispatchStrategy` implements `IExternalMessageDispatchStrategy`;
  `ShouldApply` checks whether the message type has REST routing configured).
- Bring the REST `IOutboxTransport` of the [outbox delivery](NEvo.Messaging.md) (`AddRestEventReceiver`).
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
    public static RouteGroupBuilder MapMessagesEndpoints<T>(this T routeBuilder, string prefix = MessagesEndpoint.DefaultPrefix) where T : IEndpointRouteBuilder;
    public static RouteGroupBuilder MapMessagesEndpoints<T>(this T routeBuilder, Action<MessagesEndpointOptions> configure, string prefix = MessagesEndpoint.DefaultPrefix) where T : IEndpointRouteBuilder;
    public static RouteHandlerBuilder MapCommandEndpoint<TCommand>(this IEndpointRouteBuilder routeBuilder, string routeName) where TCommand : Command;
    public static RouteHandlerBuilder MapCommandEndpoint<TCommand, TResult>(this IEndpointRouteBuilder routeBuilder, string routeName) where TCommand : Command<TResult>;
    public static RouteHandlerBuilder MapQueryEndpoint<TQuery, TResult>(this IEndpointRouteBuilder routeBuilder, string routeName) where TQuery : Query<TResult>;
}
```

```csharp
namespace NEvo.Messaging.Web;

public static class MessagesEndpoint
{
    public const string DefaultPrefix = "/internal/messages";
    public static Uri AddressAt(Uri host);
}

public static class HttpResults
{
    /// <summary>200 with the value; a refusal 409, "not found" 404, no right 403, a malformed message 400; everything else 500.</summary>
    public static IResult ToHttpResult<TResult>(this Either<Exception, TResult> result);
}
```

`MapMessagesEndpoints` maps `POST {prefix}/dispatch`, accepting a generic
`MessageEnvelopeDto` and routing it through `IMessageProcessor`. `MapCommandEndpoint<TCommand>`
maps a command without a result to `ICommandDispatcher.DispatchAsync` (from
[`NEvo.Messaging.Cqrs`](NEvo.Messaging.Cqrs.md)) and answers `200` with `{}`.
`MapCommandEndpoint<TCommand, TResult>` maps a command with a result and answers `200` with the
result as JSON. `MapQueryEndpoint<TQuery, TResult>` maps a query to `IQueryDispatcher.DispatchAsync`:
when `TQuery` has a parameterless constructor and declares no public properties of its own outside
`Message`/`Query<TResult>`, the endpoint creates the query itself instead of binding inherited
message fields from the URL; queries with parameters keep `[AsParameters]` binding unchanged.
`HttpResults.ToHttpResult<TResult>` exposes the same `Right` → `200` / `Left` → problem details
conversion for custom endpoints.

`AddRestMessageDispatcher` throws `ArgumentException` when given a `Command<TResult>` type:
commands with a result are not supported across hosts.

### Where messages are sent and received

The default path of dispatch is `/internal/messages/dispatch`. A receiver without a prefix maps it, and a sender that names
only the host reaches it with `MessagesEndpoint.AddressAt`:

```csharp
// a permission of the receiving host, granted to the calling services and to no user.
// Registered there with AddNevoAuthorization(auth => auth.AddPermission<ReceiveMessages>())
public sealed class ReceiveMessages : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("messages.receive", "Send messages to this host").InGroup("services");
}

// receiver
app.MapMessagesEndpoints().RequirePermission<ReceiveMessages>();

// sender
builder.Services.AddRestMessageDispatcher(client =>
{
    client.Name = "availability";
    client.BaseAddress = MessagesEndpoint.AddressAt(new Uri("https://availability.example"));
}, typeof(HoldRoom));
```

**The endpoint requires no authorization by itself, and a path under `/internal` is no protection.** Require a permission or
a policy for the endpoint, and do not publish it through a proxy.

- `AddressAt` keeps the base path under which a host is mounted: `https://host/base` and `https://host/base/` both give
  `https://host/base/internal/messages/`. A relative address, a query or a fragment is an `ArgumentException`.
- `BaseAddress` is used as it is configured. Nothing is added to it or replaced, so end an address you write yourself with a
  slash.
- An explicit prefix works as before: `app.MapMessagesEndpoints("/api/messages")`.

### Breaking change: the default path of dispatch

The default prefix of `MapMessagesEndpoints` was `/api/messages` and is `/internal/messages`. It concerns a receiver that
gives no prefix, and every sender that sends to it. The default is a constant that the compiler writes into the caller, so an
application gets the new one when it is **built again** with the new version.

While the two sides use different paths, the receiver answers 404. For the outbox that is "not reached": it keeps the events
and sends them later. Commands and queries between the hosts fail in this time. Choose one of three ways:

| Way | Steps | Interruption |
|---|---|---|
| In steps | 1. The receiver takes the new version and maps the endpoint twice. 2. Every sender moves to the new address. 3. The receiver removes the old mapping. | none |
| Together | Receiver and senders are changed, built again and deployed in one release. | commands and queries fail while the versions are mixed; events are delivered later |
| Not at all | The receiver names `/api/messages` explicitly. Senders stay unchanged. | none |

For the way in steps, give both mappings the same protection and the same options. `ReceiveMessages` is the permission
above, and `Configure` is your method that sets the options:

```csharp
app.MapMessagesEndpoints(Configure, "/api/messages").RequirePermission<ReceiveMessages>(); // until every sender has moved
app.MapMessagesEndpoints(Configure).RequirePermission<ReceiveMessages>();
```

A receiver with an [inbox](../../usage/inbox-outbox.md) handles a message that arrives at both paths only once. Without it,
a message sent again at the other path is handled again, as at one path.

### Queries at `/dispatch`

```csharp
namespace NEvo.Messaging.Web;

public sealed class MessagesEndpointOptions
{
    public MessagesEndpointOptions AcceptQuery<TQuery, TResult>() where TQuery : Query<TResult>;
}
```

`/dispatch` answers only the queries listed with `AcceptQuery`; another query is refused with `failed`. The result is written
and read with `JsonSerializerOptions.Web`, whatever the hosts configure. `AcceptQuery` throws, so the host does not start, when
the result, its elements (of a dictionary: keys and values) or a public property of either is `Option` or `Either`. See
[Queries](../../usage/queries.md#5-let-another-host-answer-a-query).

### Events to other hosts

```csharp
namespace Microsoft.Extensions.DependencyInjection;

public static IServiceCollection AddRestEventReceiver(this IServiceCollection services,
    Action<HttpClientServiceConfiguration> configure, params Type[] events);
```

It registers an `IOutboxTransport` that sends to `POST dispatch` of one receiver, and routes the given event types to it. The
name of the HTTP client is the name of the receiver, so it must not be empty. The worker of
`AddEntityFrameworkOutboxDelivery` (see [`NEvo.Messaging.EntityFramework`](NEvo.Messaging.EntityFramework.md)) does the
delivery; without it nothing is sent. The application writes no delivery code:

```csharp
// The sender: publishes, and names who else gets the event
builder.Services.AddEntityFrameworkOutboxDelivery<MessagingDbContext>();
builder.Services.AddRestEventReceiver(o => { o.Name = "availability"; o.BaseAddress = availability; },
    typeof(ReservationCancelled), typeof(PeriodGivenUp));

// The receiver: transactions and the inbox, so that an event delivered twice changes it once
builder.Services.AddTransactionalMessaging();
builder.Services.AddEntityFrameworkMessageTransactions<MessagingDbContext>();
builder.Services.AddEntityFrameworkInbox<MessagingDbContext>();
builder.Services.AddInbox();
app.MapMessagesEndpoints(o => o.RejectEventsWithoutHandler = true);
```

- `BaseAddress` is the address of the receiver's endpoints, with a trailing slash, for example `https://host/internal/messages/`, which
  `MessagesEndpoint.AddressAt` makes from the address of the host.
- One application can use `AddRestMessageDispatcher` and `AddRestEventReceiver` with the same name. They share the HTTP
  client, so give both the same settings.
- Another call with the same name adds events. One event type can have several receivers.
- The host does not start when a given type is not an event.
- An answer is read by the [rules below](#how-the-caller-reads-an-answer). `MessageReceiverUnavailableException` defers the
  event without counting an attempt; every other `Left` counts, and after `MaxAttempts` the event is set aside.
- When an answer has a problem `detail`, the `LastError` of the row contains it, cut to 1,000 characters, for counted and
  deferred events. The receiver writes that text, so treat the outbox table accordingly. The `detail` is not read from a body
  over 32 KB, which is cut. Only the outbox adds it: the message of the `HttpResponseException` that a caller of a command or
  query gets does not change.

**An event without a handler** is a success at `/dispatch` by default, so the sender marks it as delivered.
`MessagesEndpointOptions.RejectEventsWithoutHandler = true` (default `false`) answers `failed` instead, so the sender
counts it and sets it aside.

**A receiver whose database fails** defers its events only when the error is
[transient](../../development/failure-semantics.md#answers-of-the-receiver). `SqlException` and `SqliteException` do not set
`IsTransient`, so the receiver names the errors of its database with
[`TreatAsTransient`](NEvo.EntityFramework.md#transient-database-errors). Without a rule most database errors, an offline
database and a deadlock included, are answered `failed` and count as attempts. With the default options an event is then set
aside after about eight and a half minutes, and an operator sends it again with `IOutboxDeliveryStore.RetryAsync`.

### Inbound headers and status mapping

`/dispatch` strips reserved headers (`nevo-auth-*`; see
[`NEvo.Messaging`](NEvo.Messaging.md)) from the incoming envelope, passes the removed key
names to `IInboundHeaderPolicy.Admit` (a `Left` ends the request) and copies only the
remaining headers into the message context. `RestExternalMessageDispatchStrategy` sends the
dispatching context's headers minus reserved ones.

The command, query and `/dispatch` endpoints answer a `Left` with problem details, which have the additional members
`nevoOutcome` and, for a refusal, `nevoCode`:

| `Left` of a command or query | Status | `nevoOutcome` |
|---|---|---|
| `MalformedMessageException` (for example `operation.malformed`) | 400 | `malformed`, with `nevoCode` |
| exhausted concurrency race or database timeout on an `IRepeatableMessage` | 503 | `unavailable`, with `nevoCode` = `operation.try-again` |
| `MessageRefusedException` and subclasses | 409 | `refused`, with `nevoCode` |
| a [concurrency conflict](#concurrency-conflicts), also inside another error (`OutdatedVersionException` stays 409 even on repeatable messages) | 409 | `refused`, with the code `concurrency-conflict` |
| `ResourceNotFoundException` and subclasses | 404 | `not-found` |
| `UnauthorizedAccessException` and subclasses | 403 | `forbidden` |
| a [transient failure](../../development/failure-semantics.md#answers-of-the-receiver), only at `/dispatch` | 500 | `unavailable` |
| anything else, including `KeyNotFoundException` | 500 | `failed` |

An answer without `nevoOutcome` did not come from a NEvo handler.

**An event at `/dispatch` has only two outcomes, both with status 500:** `unavailable` when every single error is transient,
otherwise `failed`. See [answers of the receiver](../../development/failure-semantics.md#answers-of-the-receiver).
**Change for existing applications:** an event that is refused before its handlers run, for example for a reserved header
that `NEvo.Messaging.Authorization` does not accept, was a 403 and is now a 500. A command keeps the 403.

`/dispatch` also answers and logs a thrown exception, for example of a middleware or of an unknown message type. It is a 500
with `unavailable` or `failed`; only a thrown `MessageRefusedException` or concurrency conflict of a message that is not an event is a 409. An aborted
request gets no answer. **Change for existing applications:** an exception handler of the application no longer sees these
exceptions.

### How the caller reads an answer

The REST client of messages, which also sends the events of the outbox, turns a call without a success status into one of these. What happened decides, not the type of the
exception, so errors of a resilience handler are covered too. Any 2xx status means the message was handled. A query also needs
a result in the body: `null` or a body that cannot be read is a `Left`.

| Answer | `Left` of the caller |
|---|---|
| `refused` | `MessageRefusedException` with the same code and message |
| `not-found` | `ResourceNotFoundException` with the same message |
| `failed`, `forbidden` | `HttpResponseException` with status and body |
| `unavailable` | `MessageReceiverUnavailableException`, `Reached` = true |
| without `nevoOutcome`: 3xx, 401, 403, 404, 405, 408, 429, 502, 503, 504 | `MessageReceiverUnavailableException`, `Reached` = false |
| without `nevoOutcome`: another 5xx | `MessageReceiverUnavailableException`, `Reached` = true |
| without `nevoOutcome`: another 4xx, for example 400, 413, 415 | `HttpResponseException` |
| no response: a connection error, or no token could be obtained (`HttpRequestException`) | `MessageReceiverUnavailableException`, `Reached` = false |
| no response: a time limit, or any other error while sending | `MessageReceiverUnavailableException`, `Reached` = true |
| the caller cancelled | `OperationCanceledException` |

`MessageReceiverUnavailableException` (`NEvo.Messaging.Outbox`) means there is no usable answer: the same message may be sent
again, and the receiver may still have handled it. `Receiver` is the name of the client. The former error is its
`InnerException`; a refusal and "not found" have none.

Because a caller keeps only the first 32 KB of an answer, the endpoints cut a `detail` that takes more than 24 KB of JSON to
its first 4096 characters.

**The client of messages does not follow redirects**, so that a sign-in page or a moved address is never read as "handled".

**Changes for existing applications:**

- A connection error or a time limit of another host arrives as `MessageReceiverUnavailableException`, with the former
  `HttpRequestException` or `TaskCanceledException` inside.
- So does an error status without a NEvo refusal, "not found" or failure in it, for example 401, 502 or the 500 of a proxy
  or of an older NEvo; see the table above. Until now it was an `HttpRequestException`.
- Any 2xx answer to a command or an event is a success, and its body is not read. Until now a body that was not JSON, or
  empty, was an error.
- A "not found" of another host arrives as `ResourceNotFoundException`, so an endpoint that passes commands on answers 404
  instead of 500.
- The client respects the `CancellationToken`.
- A receiver behind a redirect, for example from `http` to `https`, is no longer followed there: configure its real address.
- A receiver with an older NEvo sends no `nevoOutcome`, so its failures are read by their status alone. Update receivers first.

### Concurrency conflicts

A conflict is [`ConcurrencyConflictException`](NEvo.Transactions.md#concurrency-conflicts)
or a type derived from it, found by `ConcurrencyConflictException.Find`: also as the cause of
another exception, or as the only error of an `AggregateException`. So a conflict of an event
handled in the publisher's host answers the publishing command with 409. An
`AggregateException` with several errors and an uncertain commit stay 500, and so does a 403
or 404 inside another error. A module writes no code for this and cannot replace the code.
An event received at `/dispatch` is the exception: its conflict is 500, so the sender can
send the event again.

The answer is a refusal with the general code, and `detail` is the message of the conflict:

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
another host that sends a command: it gets a `MessageRefusedException` with the code
`concurrency-conflict`, and passing that on answers its own user with the same 409.

## Configuration

```csharp
builder.Services.AddMessages();               // NEvo.Messaging
builder.Services.AddCommands();                // NEvo.Messaging.Cqrs
builder.Services.AddRestMessageDispatcher(configure =>
{
    // HttpClientServiceConfiguration — see NEvo.Web.md
}, typeof(MyExternalCommand), typeof(MyExternalQuery));
```

The single-argument `AddRestMessageDispatcher()` overload registers only
`IRestMessageClientFactory`/`IExternalMessageDispatchStrategy`; the overload above also
wires up the HTTP client (`AddHttpClientServices`, from `NEvo.Web`) and marks the given
command and query types as externally-routed. **Change for existing applications:** until now a query type given here had no
effect. On the receiving side, map endpoints in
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
- Only `MessageRefusedException` and a concurrency conflict (409), `UnauthorizedAccessException` (403) and
  `ResourceNotFoundException` (404) have a dedicated status; every other `Left` is a 500.
- A refusal keeps only its code and message over REST, so compare the code and not a derived type.
- A host that uses EF Core without NEvo's EF integration, or a handler that wraps the EF Core
  exception in its own type, gets 500: NEvo does not know that conflict.

## Related packages

- [`NEvo.Messaging`](NEvo.Messaging.md), [`NEvo.Messaging.Cqrs`](NEvo.Messaging.Cqrs.md)
  — both real dependencies (see "Dependencies").
- [`NEvo.Web`](NEvo.Web.md) — provides the underlying HTTP client wrapper this
  package's REST dispatch is built on.

## Examples and tests

`tests/NEvo.Messaging.Web.Tests/` — the answers of the endpoints and the REST client.
