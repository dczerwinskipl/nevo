# Deliver the outbox in the background

The worker of capability 3 (F1, F3, F4, F8, AC3). It knows only `IOutboxTransport`; REST comes in the next Task.

**Before you start:** the owner must have approved the public API (C1, decision request in the agent notes). Without that approval, do not start.

## Scope

- `NEvo.Messaging`: `IOutboxTransport` and the internal delivery logic, without a reference to hosting or EF. `InternalsVisibleTo` for `NEvo.Messaging.EntityFramework` is approved with the API draft.
- `NEvo.Messaging.EntityFramework`: the internal hosted service, registered by `AddEntityFrameworkOutboxDelivery`.

The rules are in the API draft ("How the caller reads an answer", "Cancellation") and the architecture ("The outbox between services"). The ones that decide whether it works:

- `MessageReceiverUnavailableException` defers and does not count. Any other `Left` counts, and after `MaxAttempts` the row is set aside and logged as an error.
- **A receiver is paused only after three different events in a row were not reached** (`Reached` = false) without a success between them. The rows still held are released.
- Pauses start at one second and double up to `MaxPause`. Each receiver has its own loop.
- **Each message has its own scope and its own message context.** Otherwise the second message fails with `ObjectDisposedException` (F8).
- A call is cancelled when its lease ends. When the host stops, rows are released without the cancelled token.
- A missing table or a database that is down is logged; the worker pauses and goes on, and the host keeps running.
- The host does not start when a route has no transport. Waiting rows whose receiver has no transport are logged as a warning.

## Tests

With a transport of the test, on SQLite and, where marked, on SQL Server:

- **Bad events do not stop healthy ones (AC3, SQL Server too):** one bad event for each group of answers and several at once, followed by healthy events with other keys, which all arrive in order.
- Two workers, one of them stopped with rows in its hands (SQL Server): nothing is lost, and the order per key stays.
- A receiver that is down and comes back: few calls while it is down, then everything arrives. A slow receiver does not delay another one.
- After a restart, undelivered events are delivered. After `DiscardAsync` and `RetryAsync` the events behind go on.
- A table that is missing at first; a database that goes away and comes back (listed as not tested in the architecture).
- The start fails in each case named above.

Use a `TimeProvider` of the test or short pauses, never fixed waits.

## Docs

`packages.nevo-messaging`, `packages.nevo-messaging-entityframework`. The guides follow in `docs-outbox-delivery`.

The former program `.nevo/local/scratch/probe-design2` has a tested version of these rules, if the folder still exists. It is not committed and only a help.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
