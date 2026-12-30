# Simplify framework code for readability and update coding conventions

## Goal

Apply every framework readability simplification F-1 through F-9 listed in `code-readability.md` without changing behavior or public API, add the two F-7 characterization tests, and add the "Readable code" principles section to `docs/development/coding-conventions.md` (R25, D30, D31, AC18).

## Scope

### Owns
- **Framework readability changes (F-1 to F-9 from `code-readability.md#all-changes`):**
  - **F-1:** `src/NEvo.Messaging.Ddd/DomainEventDispatcher.cs` — Example 6 (`RollBackOnFailureAsync`, `HandleAndMapAsync`, `HandleUntilNoneWaitsAsync`, `HandleAllAsync`, `HandleAsync`, `PublishAsync`; one `try`/`finally` for `_handling`; single rollback-marking point; no callbacks/fake queue). Keep all invariants I1–I8, D21, D27, lazy mapper enumeration inside mapper phase, 32-round limit, and empty-group no-op.
  - **F-2:** `src/NEvo.Messaging.Ddd/DomainEventStartupValidator.cs` — Example 7 (`FindError` delegating to named checks `FindErrors`, `FindRouteErrors`, `IsCheckMissing`, `DomainEventOf`, `RequestedPropagations`; `Validate` throws from `if`, not ternary). Keep exact error messages and order.
  - **F-3:** `src/NEvo.Messaging.Ddd/ServiceCollectionExtensions.cs` — rename internal `DomainEventOptions()` to `GetDomainEventOptions()` and keep clear helper names (`ThrowIfNoAggregate`, `IsAggregate`, `Meets`).
  - **F-4:** `src/NEvo.Ddd.EntityFramework/UndispatchedDomainEventsValidator.cs` — early return instead of mutating `result` in nested `if`; `DescribeForgottenEvents` with two plain loops.
  - **F-5:** `src/NEvo.Ddd.EntityFramework/DomainEventCheckStartupValidator.cs` — rename `transactional`/`@checked` to `contextsInTransactions`/`contextsWithCheck` compared via `Except`; `AggregatesThatCollectEvents` returning names; `throw` from `if`.
  - **F-6:** `src/NEvo.Ddd.EntityFramework/TypedIdConventions.cs` — extract `FindValueType(type)` so `ConvertTypedIds` is a single loop with one `if`.
  - **F-7:** `src/NEvo.Ddd.EventSourcing/MessageEvents.cs`, `Deciding/AggregateDeciderExtractor.cs`, `Evolving/AggregateEvolverExtractor.cs` — replace ternary-throw-in-`Select` and duplicate checks with `MessageEvents.ThrowOnMessageEvent()` (`foreach` + `if`), keeping the decider check **before** the command filter so the exact same methods are refused with the same exception.
  - **F-8:** `src/NEvo.Messaging/Events/SequentialEventProcessingStrategy.cs` — name the compound `&&`/`||` condition `stopsOnFailure`.
  - **F-9:** `src/NEvo.Transactions/Engine/TransactionEngine.cs` — Example 8 (`RunAndValidateAsync` extracted from `OpenAsync`, preserving `Abandon` before `holder.Detach()`).
- **Coding conventions doc:**
  - `docs/development/coding-conventions.md` — replace the last bullet of "The `Either<Exception, T>` convention" and add the `## Readable code` principles section using the exact text in `code-readability.md#the-principles` (D30).
- **New F-7 tests (`tests/NEvo.Ddd.EventSourcing.Tests/`):**
  - Add two tests following R8 naming (`UnitOfWork_StateUnderTest_ExpectedBehavior`) and visible phases proving `AggregateDeciderExtractor` still rejects an `Event`-returning method without a command parameter and one with the command in the second parameter position.

### Out of scope
- Touching code listed under `code-readability.md#looked-at-and-kept` (`TransactionAggregates`, `AggregateSaveInterceptor`, typed ids, `EventSourcedCommandExecutor`, etc.).
- Changing any existing test in any test project (D31).
- Booking and Documents changes B-1 to B-7 (`simplify-booking-and-documents-with-mappings`).

## Requirements & Contracts

1. **Zero behavior or public API change (D31, AC18):** no public type, signature, exception message text, log entry, event, HTTP status, or table changes in F-1 to F-9.
2. **Existing tests stay untouched (D31):** do **not** edit any existing test. If any existing test fails, behavior changed — stop and fix the code rather than editing the test.
3. **Checklist items 8–11** from `code-readability.md#checklist-for-the-final-review` (for F-1 to F-9 and `coding-conventions.md`) must hold.

## Verification commands

Run each test project separately, plus `nevo-specflow docs check` for `docs/development/coding-conventions.md`:
```bash
dotnet build
dotnet test tests/NEvo.Transactions.Tests
dotnet test tests/NEvo.Transactions.Independence.Tests
dotnet test tests/NEvo.Messaging.Tests
dotnet test tests/NEvo.Messaging.Ddd.Tests
dotnet test tests/NEvo.Ddd.EntityFramework.Tests
dotnet test tests/NEvo.Ddd.EventSourcing.Tests
dotnet test tests/NEvo.Messaging.EntityFramework.Tests
nevo-specflow docs check
```
(Note: if `OutboxDeliveryWorkerTests.ADatabaseThatGoesAwayAndComesBack_OnSqlServer` fails only under heavy concurrent CPU load, re-run `dotnet test tests/NEvo.Messaging.EntityFramework.Tests` standalone per note `46921c2f`.)
