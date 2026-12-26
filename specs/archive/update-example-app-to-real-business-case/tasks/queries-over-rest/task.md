# Let another host answer a query

Capability 2 of the API draft (F9, F10, R7, AC5). `IQueryDispatcher` keeps its shape, and `NEvo.Messaging.Cqrs` gets no HTTP reference (C4).

**Before you start:** the owner must have approved the public API (C1, decision request in the agent notes). Without that approval, do not start.

## Scope

- `NEvo.Messaging.Cqrs`: `QueryDispatchStrategyConfiguration` and a second constructor of `QueryDispatcher`, which uses the existing `IExternalMessageDispatchStrategy` for the listed types.
- `NEvo.Messaging.Web`:
  - `AddRestMessageDispatcher` also accepts query types;
  - `MessagesEndpointOptions` with `AcceptQuery`, and the overload of `MapMessagesEndpoints` that takes it. `RejectEventsWithoutHandler` belongs to `outbox-rest-receivers`;
  - a query that is not listed is refused as today;
  - results are written and read with `JsonSerializerOptions.Web`, whatever the host configures;
  - the host does not start when the result, its elements or their public properties are `Option` or `Either`.

## Tests

- The same query gives the same result in process and from another host, also as a list, and in a receiving host with its own JSON options.
- Without the new registration a query stays local, and `/dispatch` refuses an unlisted one.
- Refusal, not found and no answer reach the caller as for commands. A `null` result gives `Left` on both ways.
- `AcceptQuery` with `Option` or `Either` in each of the three places stops the start with a clear message.

## Docs

`guides.queries`, `guides.cross-service-messaging`, `packages.nevo-messaging-web`, and `packages.nevo-messaging-cqrs`, which today says that queries never leave the host.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
