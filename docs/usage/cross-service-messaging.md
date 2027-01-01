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

An event between services is an **integration event**. A domain event never leaves its service. In the booking system,
[`ReservationIntegrationEvents.cs`](../../examples/BookingSystem/NEvo.Booking.Reservations/Integration/ReservationIntegrationEvents.cs)
says which domain events of a reservation become events for others
([Domain-driven design](domain-driven-design.md#6-announce-integration-events)).

## Clean up after a failed call

No transaction spans two services, so a command can be done at the receiver although your operation fails: the answer can be
lost, or your own next step can fail. Where a command reserves something, undo it yourself and let the reservation also end
by itself. The handlers of the [booking system](example-app-walkthrough.md) hold a room like this
([`RoomHolds.cs`](../../examples/BookingSystem/NEvo.Booking.Reservations/UseCases/RoomHolds.cs)):

```csharp
public static async Task<Either<Exception, TResult>> ReleaseOnFailureAsync<TResult>(
    this Task<Either<Exception, TResult>> holding, HoldRoom hold, ICommandDispatcher commands)
{
    var result = await holding;
    if (result.IsLeft)
    {
        using var cleanup = new CancellationTokenSource(CleanupTime);
        await commands.DispatchAsync(new ReleaseHold(hold.HoldId), cleanup.Token);
    }

    return result.MapLeft(AvailabilityError);
}
```

The changed period of a reservation uses it around the hold and the dispatch of its domain events, so a failure of either
releases the new hold ([`ChangeReservationPeriod.cs`](../../examples/BookingSystem/NEvo.Booking.Reservations/UseCases/ChangeReservationPeriod.cs)):

```csharp
commands.DispatchAsync(hold, cancellationToken)
    .BindAsync(_ => domainEvents.DispatchAsync(reservation, cancellationToken))
    .MapAsync(_ => new SavedReservation(db.VersionOf(reservation)))
    .ReleaseOnFailureAsync(hold, commands);
```

- **Call also when there was no answer.** You do not know whether the receiver did the work, so releasing something that is
  not there must succeed.
- **The caller creates the id** of what is reserved, so it can undo it without an answer.
- **The cleanup can fail too.** The hold then ends by itself, here after 15 minutes. A crash is covered the same way.
- **Save your own change first, then call.** An own error or a lost race is then found before anything happens elsewhere.
- **Give the call a time limit**, because your transaction stays open meanwhile. In the booking system it is the `Timeout`
  of the named `HttpClient`; a resilience handler added to that client would replace the limit with none.
- **A step that cannot be undone needs another answer.** A confirmation is sent once more with the same message when there
  is no answer. If both are lost, a person decides.

In one host, the same handler needs none of this: everything is rolled back together.

## Send events through the outbox worker

`AddEntityFrameworkOutboxDelivery<TDbContext>()` runs a worker that sends stored events, and `AddRestEventReceiver` names a
service that gets them:

```csharp
builder.Services.AddEntityFrameworkOutboxDelivery<MessagingDbContext>();
builder.Services.AddRestEventReceiver(o => { o.Name = "service-b"; o.BaseAddress = MessagesEndpoint.AddressAt(new Uri("https://service-b.internal")); },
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
    configure.BaseAddress = MessagesEndpoint.AddressAt(new Uri("https://service-b.internal"));
}, typeof(ProcessOrder));
```

This registers `ProcessOrder` as externally-routed: dispatching it goes out over REST
to the configured target instead of being handled locally by this service.

`BaseAddress` is the address of the target's message endpoints, **with a trailing slash**. `MessagesEndpoint.AddressAt` makes
it for a target that receives at the default prefix; an address you write yourself is used as it is. An application that used
the former default, `/api/messages`, reads
[the breaking change](../reference/packages/NEvo.Messaging.Web.md#breaking-change-the-default-path-of-dispatch).

`AddRestMessageDispatcher` and [`AddRestEventReceiver`](#send-events-through-the-outbox-worker) with the same name share one
HTTP client, and the later call wins, so give both the same settings.

### 2. Dispatch normally

```csharp
await commandDispatcher.DispatchAsync(new ProcessOrder(orderId), cancellationToken);
```

Because `ProcessOrder` is configured as externally-routed, this call goes out over REST
to the target service's `POST /internal/messages/dispatch` endpoint instead of resolving a
local handler.

### 3. Receive it, on the target service

```csharp
app.MapMessagesEndpoints(); // generic message-envelope endpoint
```

The target service needs a normal `ICommandHandler<ProcessOrder>` registered (see
[Commands](commands.md)) — from the handler's perspective, a dispatch that arrived over
REST from another service is indistinguishable from a local one.

## A host with several modules

A monolith needs no dispatch endpoint: its modules talk in the process, so the
[booking system](example-app-walkthrough.md) does not map one there. In a hybrid deployment, a host with several modules also
receives messages from services outside it. Switch the endpoint on with one call at the start of that host, one for the whole
host and not one for each module:

```csharp
app.MapMessagesEndpoints(o =>
{
    o.RejectEventsWithoutHandler = true;
    o.AcceptQuery<GetRoomNames, IReadOnlyList<RoomName>>(); // the queries of any of its modules that others ask
}).RequirePermission<ReceiveMessages>(); // a permission that only services have
```

`ReceiveMessages` stands for a permission of your host, registered with `AddPermission<T>()` and granted to the calling
services. Register the [inbox](inbox-outbox.md) when events arrive, and keep the path out of every proxy and gateway. The
callers give the address of this host, `MessagesEndpoint.AddressAt(...)`, for each service name it now answers for. In the
booking system the call is `MapBookingServiceDispatch<TPermission>()`, and
[`HybridHostTests`](../../tests/NEvo.Booking.Tests/Monolith/HybridHostTests.cs) starts such a host with the call and
without it.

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
  [booking system](example-app-walkthrough.md#cross-service-dispatch) shows service-to-service
  authorization: the caller uses a client-credentials token and the receiver requires a permission.
- The caller can tell three things apart (see
  [how the caller reads an answer](../reference/packages/NEvo.Messaging.Web.md#how-the-caller-reads-an-answer)):
  - **Refusal:** `MessageRefusedException` with the same code as in process. Compare the code. A
    [concurrency conflict](../reference/packages/NEvo.Messaging.Web.md#concurrency-conflicts) in the other host is one too, with
    the code `concurrency-conflict`; in process it is a `ConcurrencyConflictException`.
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
