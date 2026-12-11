# Relational scenarios for the R7 clarifications

## Goal
Extend the SQLite end-to-end suite from `transactional-scenario-suite` with the R7 cases added to architecture "Automated verification plan" scenarios 9 and 13, through the real pipeline and `EfMessagingTransactionProvider`.

## Scope (`tests/NEvo.Messaging.EntityFramework.Tests`)
- Scenario 9 (R7.1), sequential event handlers inside a command's EF transaction: isolated-only failure (`RequiresNew` + `Suppress`) commits the command's writes and the `RequiresNew` handler's own writes stay rolled back; mixed failure rolls everything back; shared checkpoint / handler-level inbox failure dooms the tx; cancellation in an isolated handler rolls back; root event with isolated-only failure rolls back its own shared transaction, and on redelivery a committed `RequiresNew` handler is skipped only with `InboxOptions.EnableHandlerLevel = true` (and re-executes when it is false).
- Scenario 13 policy rules end to end: R7.5 (handlers of a `Suppress` event write outside any transaction; handlers of a `Required` event join it), R7.2 (contributor `Disabled` beats `DefaultRetryMode = Enabled`: no retry on a transient failure), R7.4 (merged attributes open the transaction with the explicit isolation level / store key).
- If `transactional-scenario-suite` already covers some of these, extend rather than duplicate.

## Acceptance criteria
- All new scenarios pass under `dotnet test` without Docker; each test states which SQL Server-specific behavior it does not prove.

## Verification
- `dotnet build`
- `dotnet test`
