# Deterministic middleware ordering and pipeline stages

## Goal
Implement registration-order-independent pipeline staging (architecture §1, api-draft §1–2 "Pipeline stages").

## Scope
- `NEvo.Core`: optional `int Order = 0` on `MiddlewareConfig<TInput, TResult>`; `MiddlewareHandler` stably sorts by `Order` ascending (ties keep registration order). Backward compatible.
- `NEvo.Messaging`: `MessageProcessingStage` and `MessageProcessingHandlerStage` constants; `MessageProcessingMiddlewareConfig` / `MessageProcessingHandlerMiddlewareConfig` accept `order` (default `Custom`); `AddMessageProcessingMiddleware<T>(order)` / `AddMessageProcessingHandlerMiddleware<T>(order)` overloads; built-in middlewares registered by `AddMessages()` get their stage orders (Correlation 100, Causation 110, Logging 200, Telemetry 210 / handler Telemetry 100, etc.).
- Update characterization tests from the previous Task where ordering behavior intentionally changes.

## Acceptance criteria
- Middleware with equal order executes in registration order; lower order runs outermost.
- Registering middleware in a different order yields the same stage-ordered execution.
- Existing `NEvo.Messaging.Cqrs.Tests` middleware-ordering tests still pass (or are updated with justification).

## Verification
- `dotnet build`
- `dotnet test`
