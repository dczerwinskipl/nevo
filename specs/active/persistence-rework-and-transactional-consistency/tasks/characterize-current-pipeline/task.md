# Characterize current messaging pipeline behavior

## Goal
Capture the current behavior of the subsystems this Specification changes **before** any behavior change (per `development.testing` "Characterization tests"), so later Tasks change behavior deliberately and visibly.

## Scope (tests only — no production code changes)
- `tests/NEvo.Core.Tests`: `MiddlewareHandler<TInput, TResult>` executes middleware in registration order; `ShouldApply` filtering.
- `tests/NEvo.Messaging.Tests`:
  - `MessageContextAccessor`: setting a new context clears the previous holder (documents the current AsyncLocal clearing defect described in `architecture.md` §3).
  - `MessageHandlerAdapter`: thrown handler exceptions become `Left`.
  - Event strategy selection via `ThreadingOptions.SingleThread` (`SequentialEventProcessingStrategy` vs `ParallelEventProcessingStrategy`), aggregation of handler failures into `AggregateException`, all handlers invoked after a failure.
  - `InboxMessageProcessingMiddleware` (extend existing tests): check → execute → register, skip on already processed, `ForceSingleThread()` side effect.
  - `TransactionScopeMessageProcessingMiddleware` (extend existing tests): completes scope only on `Right`, forces single thread.
  - `OutboxMessagePublishStrategy` maps envelope and calls `SaveMessageAsync`.
- `tests/NEvo.Messaging.Cqrs.Tests`: dispatchers reuse `IMessageContextAccessor.MessageContext` (`??=`) so nested dispatch in one DI scope shares one `IMessageContext`.

## Acceptance criteria
- New tests pass against the unchanged production code.
- Each test name describes behavior (`development.testing` conventions); tests that capture behavior later Tasks intentionally change are grouped/commented so those Tasks know to update them.

## Verification
- `dotnet build`
- `dotnet test`

## Out of scope
Any production code change.
