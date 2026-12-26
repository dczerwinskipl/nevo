---
id: development.transport-development
type: engineering
title: Adding a transport
status: current
read_when:
  - adding a new transport to NEvo itself
  - implementing IExternalMessageDispatchStrategy
  - implementing IOutboxTransport
summary: >
  How to add a new transport mechanism to NEvo itself, as distinct from a consumer
  using an existing one. Worked example: NEvo.Messaging.Web.
related:
  - development.messaging-pipeline
  - development.extension-points
---

# Adding a transport

## Subsystem responsibility

This document covers adding a new transport **to NEvo itself** (a new package that
plugs into the pipeline the way `NEvo.Messaging.Web` does) — not a consumer using an
existing transport, which is a usage-guide topic.

## Intended extension points

**Worked example:** `NEvo.Messaging.Web`
(`docs/reference/packages/NEvo.Messaging.Web.md`).

Outbound dispatch and inbound receipt are separate concerns:

1. **Outbound:** implement `IExternalMessageDispatchStrategy` (`DispatchAsync` for the
   message, plus `ShouldApply(IMessage)` to decide whether your transport handles a
   given message) — see `RestExternalMessageDispatchStrategy` in `NEvo.Messaging.Web`
   for the shape: resolve/build a `MessageEnvelopeDto` via `IMessageEnvelopeMapper`,
   then hand it to your transport client.
2. **Inbound:** map an endpoint (or equivalent entry point for your transport) that
   resolves `IMessageProcessor`/`ICommandDispatcher` from DI and calls
   `ProcessMessageAsync`/`DispatchAsync` — see `RoutesExtensions.MapMessagesEndpoints`/
   `MapCommandEndpoint` in `NEvo.Messaging.Web` for the ASP.NET Core shape.
3. Register your strategy following the DI shape in
   `docs/development/coding-conventions.md` § "DI registration shape" —
   `NEvo.Messaging.Web`'s `AddRestMessageDispatcher` is the reference.

## A transport for outbox events

To deliver stored events another way (a broker, for example), implement `IOutboxTransport` of `NEvo.Messaging.Outbox`. No
dispatch strategy is needed: the [outbox delivery](inbox-outbox.md#outbox-delivery) does storing, leases, order and retries.

```csharp
public sealed class BrokerOutboxTransport(IBrokerClient broker) : IOutboxTransport
{
    public string Receiver => "billing";

    public async Task<Either<Exception, Unit>> SendAsync(MessageEnvelopeDto message, CancellationToken cancellationToken)
    {
        try
        {
            await broker.SendAsync(message, cancellationToken);
            return Unit.Default;
        }
        catch (TimeoutException exception)
        {
            return new MessageReceiverUnavailableException(Receiver, reached: true, exception);
        }
    }
}

services.AddScoped<IOutboxTransport, BrokerOutboxTransport>();
services.AddEntityFrameworkOutboxDelivery<MessagingDbContext>(o => o.Route(typeof(ReservationCancelled), "billing"));
```

`IBrokerClient` stands for the client of your broker. The rules of a transport:

- One transport per receiver name. It is resolved from a new scope for every message, with that message's context.
- Send the envelope with its headers and `MessageId`, which the inbox of the receiver needs.
- `Right` means that the event has arrived; the row is marked as published.
- `Left(MessageReceiverUnavailableException)` defers the event without counting. `reached: false` says that the way to the
  receiver seems broken, which can pause the receiver.
- Any other `Left`, or a thrown exception, counts as an attempt.
- Honour the token: it is cancelled when the lease ends and when the host stops.

The receiving side is the inbound entry point above, with the inbox.

## Required tests

`dotnet build` confirms your implementation satisfies the interface; run the relevant
package's own test project as a starting point for testing your extension, and add
characterization tests per `docs/development/testing-strategy.md` if you're modifying
existing behavior rather than adding new behavior alongside it.

## Known unresolved decisions

None specific to transport extension beyond what `docs/development/extension-points.md`
§ "Forbidden or unsafe extension approaches" already covers.
