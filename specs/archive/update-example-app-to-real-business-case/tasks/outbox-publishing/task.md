# Publish one event to local handlers and to several receivers

The publishing side of capability 3 (F6, F7, D14, D15). After this Task events are stored per receiver; the worker follows.

**Before you start:** the owner must have approved the public API (C1, decision request in the agent notes). Without that approval, do not start.

## Scope

- `PartitionKeyAttribute` and `PartitionKeyTypeAttribute` move to `NEvo.Messaging.Attributes`. The misspelled namespace is not kept (D15).
- The order key: a property with `[PartitionKey]` gives the key, with `Type` it is `Type:value`. None means no order, two are an error when publishing.
- `OutboxDeliveryOptions` with `Route`, and `EventWithoutReceiverException`.
- The publish strategy by the table "Publishing": rows first, then the local handlers.
- `AddEntityFrameworkOutboxDelivery`, for now with storage, options and the publish strategy. An own `IExternalMessagePublishStrategy` or `IOutboxDeliveryStore` that was registered first is kept, and the order
  of the calls does not matter.
- The host does not start when `LeaseDuration`, `BatchSize` or `MaxAttempts` is not positive, or when the key of `OutboxMessage` in the model is not `MessageId` and `Receiver`.

**Keep:** with only `AddOutbox()` there is one row with an empty receiver, nothing fails, and an event with a local handler is handled as today. `[PrivateMessage]` events stay in process.

## Tests

- Every row of the "Publishing" table, with commit and rollback. Joined handlers and rows roll back together; parallel and isolated handlers keep their work.
- One event with a local handler and two receivers: one call of the handler, two rows.
- The order key in all its forms.
- The group 1 tests of `characterize-rest-and-outbox` pass unchanged.

## Docs

`packages.nevo-messaging`, `packages.nevo-messaging-entityframework`. The guides follow in `docs-outbox-delivery`.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
