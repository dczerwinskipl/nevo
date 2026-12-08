# Async inbox/outbox contracts, inbox options, and EF outbox header round-trip

## Goal
Align inbox/outbox with NEvo conventions and fix outbox persistence (R2, R3, D10, api-draft "Async-first IMessageInbox & IMessageOutbox"). This Task covers the **non-transactional** behavior; transactional enlistment is added by the EF messaging adapter Task.

## Scope
- `NEvo.Messaging`: new `IMessageInbox` / `IMessageOutbox` signatures (async, `CancellationToken`, `Either<Exception, T>`); `InboxOptions` (`EnableMessageLevel = true`, `EnableHandlerLevel = false`, `RequireTransaction = true`, `ParallelEventMode = HandlerLevelOnly`), `ParallelEventInboxMode`; `AddInbox(Action<InboxOptions>?)` registering `InboxMessageProcessingMiddleware` at `MessageProcessingStage.Inbox` / `MessageProcessingHandlerStage.Inbox`; `AddOutbox()`.
- `InboxMessageProcessingMiddleware`: async, propagates `Left` from inbox calls, skips result-returning messages (`IMessage<TResult>`), honors options (message-level skipped for parallel events; handler-level automatically on for parallel events when `HandlerLevelOnly`).
- `OutboxMessagePublishStrategy` uses the new outbox contract with cancellation.
- `NEvo.Messaging.EntityFramework`: `EntityFrameworkMessageInbox` (`IsAlreadyProcessedAsync` with async EF queries) and `EntityFrameworkMessageOutbox` (JSON `Headers` serialize/deserialize; blank legacy headers → empty; malformed → `Left`; `Status == Created` (+ partition) `.OrderBy(Order).ThenBy(MessageId).Take(count)`), immediate `SaveChangesAsync` when no transaction is active. `AddEntityFrameworkInbox<TDbContext>()` / new `AddEntityFrameworkOutbox<TDbContext>()` with `TryAddScoped`.
- Examples: replace the manual `AddMessageProcessingMiddleware<InboxMessageProcessingMiddleware>()` + `AddMessageProcessingHandlerMiddleware<InboxMessageProcessingMiddleware>()` registrations in `ServiceA.Api/Program.cs` and `ServiceB.Api/Program.cs` with `AddInbox(o => o.EnableHandlerLevel = true)` (preserving their current message- and handler-level inbox behavior) and add `AddEntityFrameworkOutbox<ExampleDbContext>()` where the outbox is used.
- Tests: update inbox middleware tests; SQLite tests in `NEvo.Messaging.EntityFramework.Tests` for AC3 header round-trip and ordering, inbox detection/registration.

## Acceptance criteria
- AC2 (contracts part) and AC3 met.
- Commands do not get duplicate handler-level inbox writes by default.
- The full solution including `examples/ExampleApp` builds.

## Verification
- `dotnet build`
- `dotnet test`
