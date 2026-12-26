# Store, lease and settle outbox rows

The storage side of capability 3: `IOutboxDeliveryStore` and its EF implementation. It answers F1, F3 and F4 without a worker.

**Before you start:** the owner must have approved the public API (C1, decision request in the agent notes). Without that approval, do not start.

## Scope

- `NEvo.Messaging`: `IOutboxDeliveryStore`, `OutboxDelivery`, `UndeliveredEvent`, `OutboxDeliveryStatus`.
- `NEvo.Messaging.EntityFramework`: the implementation for SQL Server and SQLite. `AddEntityFrameworkOutbox` now registers it as well; an application that does not use it notices nothing.

The rules that are easy to get wrong:

- `SaveAsync` writes in the active transaction, one row per receiver.
- `LeaseAsync` takes only the **first undelivered event of each key and receiver**, rows with the fewest deferrals first, then in order. Events without a key do not wait for each other. A row that was set aside holds back
  later ones with its key.
- A row that cannot be read is set aside and does not stop the others.
- Every settling call checks the lease and returns `Right(false)` when another worker has the row.
- `ReleaseAsync` leaves the row as it was, `DeferAsync` counts a deferral, `FailAsync` counts an attempt.
- `RetryAsync` and `DiscardAsync` work for every undelivered row, except one that a worker holds.

Take the time from `TimeProvider`, so tests need no waiting.

## Tests

- Each rule above, on SQLite and SQL Server.
- **On SQL Server:** several stores leasing at the same time never get the same row, and never two events of one key.
- An ended lease can be taken again, and the former holder can no longer settle the row.
- `GetUndeliveredAsync` shows waiting and set aside rows with their error and the number of events behind them.

## Docs

`packages.nevo-messaging` and `packages.nevo-messaging-entityframework`. The guides follow in `docs-outbox-delivery`.

The former program `.nevo/local/scratch/probe-design2` has a tested version of the lease, if the folder still exists. It is not committed and only a help.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
