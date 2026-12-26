---
id: guides.cross-service-messaging
type: product
title: Cross-service messaging
status: current
summary: >
  Dispatching a command or a query from one service to another over REST, generalized from
  the example app's cross-service scenario, and choosing between a command and an event.
read_when:
  - sending messages across services over HTTP with NEvo.Messaging.Web
---

# Cross-service messaging

## Goal

Dispatch a command from one service (the caller) to another (the receiver) over HTTP,
instead of handling it locally. A [query](#asking-another-service) works the same way.

## Command or event

| Use a command when | Use an event when |
|---|---|
| You ask one service to do something and need its answer now | You tell others what has happened and do not need an answer |
| A refusal or a failure must stop your operation | Your operation must succeed also while the others are down |
| There is exactly one handler | There can be any number of handlers and receivers |

A command is sent while you wait, and no transaction spans both services: the receiver can have done the work although your
operation fails afterwards. An event is stored in the outbox with your change and sent later, at least once, so the receiver
needs the [inbox](inbox-outbox.md) and reacts with a delay.

## Send events through the outbox worker

`AddEntityFrameworkOutboxDelivery<TDbContext>()` runs a worker that sends stored events, and `AddRestEventReceiver` names a
service that gets them:

```csharp
builder.Services.AddEntityFrameworkOutboxDelivery<MessagingDbContext>();
builder.Services.AddRestEventReceiver(o => { o.Name = "service-b"; o.BaseAddress = new Uri("https://service-b.internal/api/messages/"); },
    typeof(OrderPlaced));
```

Publish with `IEventPublisher` as usual. The [inbox/outbox guide](inbox-outbox.md#deliver-events-to-other-hosts) has the
receiver's registration, the order, retries and what an operator does.

## Prerequisites

- [`NEvo.Web`](../reference/packages/NEvo.Web.md) and
  [`NEvo.Messaging.Web`](../reference/packages/NEvo.Messaging.Web.md) referenced on the
  calling service.
- [`NEvo.Messaging.Web`](../reference/packages/NEvo.Messaging.Web.md) referenced on the
  receiving service, with an endpoint mapped to receive it (see
  [Commands](commands.md)).

## Steps

### 1. Mark the command as externally routed, on the caller

```csharp
builder.Services.AddRestMessageDispatcher(configure =>
{
    configure.Name = "service-b";
    configure.BaseAddress = new Uri("https://service-b.internal/api/messages/");
}, typeof(ProcessOrder));
```

This registers `ProcessOrder` as externally-routed: dispatching it goes out over REST
to the configured target instead of being handled locally by this service.

`BaseAddress` is the address of the target's message endpoints, **with a trailing slash**. `AddRestMessageDispatcher` and
[`AddRestEventReceiver`](#send-events-through-the-outbox-worker) with the same name share one HTTP client, and the later call
wins, so give both the same settings.

### 2. Dispatch normally

```csharp
await commandDispatcher.DispatchAsync(new ProcessOrder(orderId), cancellationToken);
```

Because `ProcessOrder` is configured as externally-routed, this call goes out over REST
to the target service's `POST /api/messages/dispatch` endpoint instead of resolving a
local handler.

### 3. Receive it, on the target service

```csharp
app.MapMessagesEndpoints(); // generic message-envelope endpoint
```

The target service needs a normal `ICommandHandler<ProcessOrder>` registered (see
[Commands](commands.md)) — from the handler's perspective, a dispatch that arrived over
REST from another service is indistinguishable from a local one.

## Asking another service

A query type is given to `AddRestMessageDispatcher` like a command, and `IQueryDispatcher` then asks the other service. The
receiver must list the query, otherwise `/dispatch` refuses it:

```csharp
// caller
builder.Services.AddRestMessageDispatcher(o => { o.Name = "rooms"; o.BaseAddress = rooms; }, typeof(GetRoomNames));

// receiver
app.MapMessagesEndpoints(o => o.AcceptQuery<GetRoomNames, IReadOnlyList<RoomName>>());
```

See [Queries](queries.md#5-let-another-host-answer-a-query) for what a result may hold.

## Constraints and failure modes

- The receiving endpoint (`MapMessagesEndpoints`) does not require authorization by
  default — decide explicitly whether your internal dispatch path needs its own
  authentication (network isolation, service-to-service auth, or an
  `.RequireAuthorization()` call), rather than leaving it open. The
  [example application](example-app-walkthrough.md#cross-service-dispatch) shows service-to-service
  authorization: the caller uses a client-credentials token and the receiver requires a permission.
- The caller can tell three things apart (see
  [how the caller reads an answer](../reference/packages/NEvo.Messaging.Web.md#how-the-caller-reads-an-answer)):
  - **Refusal:** `MessageRefusedException` with the same code as in process. Compare the code.
  - **Failure:** the other host answered that it failed, or did not accept the request: `HttpResponseException`,
    or `ResourceNotFoundException` when something was not found.
  - **No answer:** `MessageReceiverUnavailableException`. The receiver may still have handled the message, so send it again only
    when handling it twice is harmless, for example with the [inbox](inbox-outbox.md).
- A cancelled call returns `Left(OperationCanceledException)`.

## Verification

A successful dispatch is observable on the **receiving** service's side (its handler's
own side effect, e.g. a `Console.WriteLine` or a persisted state change) — not the
caller's. This is the concrete way to confirm the dispatch actually crossed the service
boundary rather than being handled locally.

## Next steps

[Inbox/outbox](inbox-outbox.md) — for making cross-service message delivery
idempotent and transactional, rather than best-effort. A command or a query is not stored: it is sent once, when you
dispatch it.
