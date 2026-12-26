# Tell temporary database errors apart and keep no lost leases

Three weak points of the outbox: a receiver whose SQL Server or SQLite database is offline or locked loses events to the attempt counter, a failed `LeaseAsync` leaves rows taken, and `LastError` does not say why the receiver failed.

**Public API:** one new method, `EfTransactionBuilder.TreatAsTransient`, number 5 of the API draft. It needs the owner's approval, asked for in a decision request. Do not start this Task before that answer.

## Scope

**1. Transient database errors** (API draft, number 5)

- `TreatAsTransient(Func<DbException, bool> rule)` in `NEvo.EntityFramework`. Rules of several calls add up; one yes is enough. The transaction provider asks them, so `/dispatch` and the retry of transactions both follow.
- **A rule alone does nothing on SQL Server.** EF Core wraps the errors that matter in a plain `InvalidOperationException`, and two places refuse that type: `EfTransactionProvider.IsTransientFailure` and `TransactionEngine.IsTransient`. Both must look through an exception that is **exactly** `InvalidOperationException` when a `DbException` is among its causes. The API draft has the shapes that were run.
- **Keep:** types derived from `InvalidOperationException` (guarantee, configuration, duplicate, aborted), cancellation, an uncertain commit and `DbUpdateConcurrencyException` decide as before. **Without a rule every answer is the same as today.**
- No reference to a database provider in `src/`.
- The booking hosts register a rule for SQL Server in `AddBookingDatabase`: deadlock (1205), database not available (4060), time limit (-2) and lost connections (class 20 and above). SQLite is used only by the tests, so its rule belongs there.

**2. Leases after a failed `LeaseAsync`**

- `LeaseAsync` takes rows one by one, and each is committed at once. Outside a transaction, a failure **after the first taken row** returns the rows taken so far. Nothing taken yet: `Left`, as today.
- Inside an active transaction: `Left`, as today, because everything is rolled back.
- This also covers a failure while an unreadable row is set aside.

**3. The reason in `LastError`**

- When the answer of the receiver has a problem `detail`, the error that the REST transport returns to the worker contains it, cut to 1,000 characters. This applies to counted and to deferred events.
- **Only for the outbox.** The message of `HttpResponseException` stays as it is: a command endpoint would otherwise show the text of another service to its user.
- `NEvo.Messaging` cannot see `HttpResponseException`, so this belongs in `NEvo.Messaging.Web`. Whether an event is counted, deferred or pauses the receiver does not change.

**Not in this Task:** the index for delivered rows on SQLite (an open idea), and retries of transactions in the booking hosts, which stay off.

## Tests

- Provider and engine, with and without a rule: a bare error, the wrapped shapes of the API draft, and each excluded type with a transient error inside.
- Over real HTTP: a receiver whose database is missing (SQL Server) or locked (SQLite) answers `unavailable`, the event is deferred and no attempt is counted. Without a rule it is counted, as today.
- A real deadlock in an event handler on SQL Server.
- `LeaseAsync` with an interceptor that fails the second row: the first is returned and can be completed. The same inside a transaction gives `Left`. Existing tests with several workers still pass.
- `LastError` with a `detail`, with a very long one, and with an answer that is no JSON.

## Docs

`development.failure-semantics`, `development.transaction-model`, `guides.inbox-outbox` (with a rule to copy for each database), and the references of `NEvo.EntityFramework`, `NEvo.Transactions`, `NEvo.Messaging.Web` and `NEvo.Messaging.EntityFramework`. **Remove the known issue** "Database errors of SQL Server and SQLite are not seen as transient".

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check --write`
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
