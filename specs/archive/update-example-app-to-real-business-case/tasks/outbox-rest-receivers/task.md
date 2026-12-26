# Send outbox events to other hosts over REST

Completes capability 3: outbox, REST and inbox work together without code in the application (R6, AC13, AC18).

**Before you start:** the owner must have approved the public API (C1, decision request in the agent notes). Without that approval, do not start.

## Scope

- `AddRestEventReceiver`: an `IOutboxTransport` over REST and its routes. The name of the client is the name of the receiver. It reads answers with the rules of `rest-client-outcomes`, not with a copy of them.
- The host does not start when a given type is not an event.
- `RejectEventsWithoutHandler` in `MessagesEndpointOptions`: an event without a handler is a failure instead of a silent success. Default: off.

One application can use `AddRestMessageDispatcher` and `AddRestEventReceiver` for the same receiver name, as the usage example in the API draft does.

## Tests

Two or three real hosts on ports, with database, outbox and inbox:

- An event with a handler in the same host and a receiver in another host reaches both (**AC18**). One with two receivers reaches both.
- An event delivered twice changes the receiver once (**AC13**).
- For each group of answers over real HTTP: deferred or counted as the table says. This includes 413, a wrong address, a missing token and a receiver whose database is down.
- With `RejectEventsWithoutHandler` the event is counted and set aside; without it, it is published.

## Docs

`packages.nevo-messaging-web`. The guides follow in `docs-outbox-delivery`.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
