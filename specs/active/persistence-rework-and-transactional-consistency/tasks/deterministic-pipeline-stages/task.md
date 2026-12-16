# Deterministic middleware ordering and pipeline stages

## Goal
Implement registration-order-independent pipeline staging (architecture §1, api-draft §1–2 "Pipeline stages").

## Scope
- `NEvo.Core`: optional `int Order = 0` on `MiddlewareConfig<TInput, TResult>`; `MiddlewareHandler` stably sorts by `Order` ascending (ties keep registration order). Backward compatible.
- `NEvo.Messaging`: `MessageProcessingStage` and `MessageProcessingHandlerStage` constants; `MessageProcessingMiddlewareConfig` / `MessageProcessingHandlerMiddlewareConfig` accept `order` (default `Custom`); `AddMessageProcessingMiddleware<T>(order)` / `AddMessageProcessingHandlerMiddleware<T>(order)` overloads; built-in middlewares registered by `AddMessages()` get their stage orders (Correlation 100, Causation 110, Logging 200, Telemetry 210 / handler Telemetry 100, etc.).
- Update characterization tests from the previous Task where ordering behavior intentionally changes.
- **NEvo-shipped middleware that consumers register themselves** reach their approved stage through the approved `order` overloads with stage constants (no new registration helper; adding one to `NEvo.Messaging.Authorization` would be a public API change needing owner approval):
  - `AddMessageProcessingMiddleware<LoggingMessageProcessingMiddleware>(MessageProcessingStage.Observability)` (200)
  - `AddMessageProcessingMiddleware<UserContextMiddleware<...>>(MessageProcessingStage.Authorization)` (300)
  - `AddMessageProcessingHandlerMiddleware<ValidatePermissionMiddleware<...>>(MessageProcessingHandlerStage.Authorization)` (200)
  - `AddMessageProcessingHandlerMiddleware<PollyPolicyMessageProcessingMiddleware>(MessageProcessingHandlerStage.Resilience)` (500)
  - XML docs on these middleware types state the stage to register them at.
- Update example registrations accordingly in this Task: `NEvo.ExampleApp.ServiceA.Api/Program.cs` (Logging, UserContext, ValidatePermission), `ServiceB.Api/Program.cs` (Logging), `Documents.Api/Program.cs` (Logging) and `Documents.Api/ServiceCollectionExtensions.cs` (UserContext, ValidatePermission). Existing `TransactionScope`/`Inbox` example registrations stay at default order until later Tasks replace them.

## Acceptance criteria
- Middleware with equal order executes in registration order; lower order runs outermost.
- Registering middleware in a different order yields the same stage-ordered execution.
- Existing `NEvo.Messaging.Cqrs.Tests` middleware-ordering tests still pass (or are updated with justification).
- A test shows Logging/UserContext/ValidatePermission registered with their stage constants run outside middleware at `Custom` regardless of registration order.
- The full solution including `examples/ExampleApp` builds.

## Verification
- `dotnet build`
- `dotnet test`
