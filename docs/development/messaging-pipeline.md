---
id: development.messaging-pipeline
type: architecture
title: Messaging pipeline
status: current
read_when:
  - modifying message processing
  - adding middleware
  - changing handler resolution
  - adding a new processing strategy
summary: >
  Describes message dispatch, middleware chain execution, processing strategy resolution,
  and handler invocation. Entry point: IMessageProcessor.
related:
  - development.processing-model
  - development.message-context
---

# Messaging pipeline

## Entry point

`IMessageProcessor` — defined in `src/NEvo.Messaging/Handling/IMessageProcessor.cs`.

```csharp
Task<Either<Exception, Unit>> ProcessMessageAsync(IMessage, IMessageContext, CancellationToken)
Task<Either<Exception, TResult>> ProcessMessageAsync<TResult>(IMessage<TResult>, IMessageContext, CancellationToken)
```

## Pipeline execution order

Middleware runs from lower to higher `Order`, outermost first. Registration
order breaks ties only. Both sets of constants live in `NEvo.Messaging.Handling`.
The message chain wraps strategy selection and dispatch. Each selected handler
then runs through its own chain before `HandleAsync`.

| Order | MessageProcessingStage | MessageProcessingHandlerStage |
|---|---|---|
| 100 | Context (correlation at 100, causation at 110) | Observability |
| 200 | Observability (telemetry at 210) | Authorization |
| 300 | Authorization | Transaction |
| 400 | TransactionRetry | Inbox |
| 500 | Transaction | Resilience |
| 600 | Inbox | Custom |
| 700 | Custom | — |

`AddMessages()` supplies correlation, causation and telemetry. Register
[authorization](../usage/authorization.md) at the two Authorization stages.
`AddTransactionalMessaging()` adds message retry, message transaction and
handler transaction middleware. With `InboxOptions.RequireTransaction` enabled,
the transaction middleware rejects an inbox at or before its own order in the
same chain with `TransactionConfigurationException`. Ordering alone cannot
create a transaction under a non-transactional policy.

An isolated continuation resolves the remaining stages from its child scope
and resumes strictly after the current order. Choose distinct orders when
placement matters. `PollyPolicyMessageProcessingMiddleware` at handler
Resilience passes through once in an active transaction. Only the outer
message retry stage can replay a [transaction](transaction-model.md).

## Middleware pattern

Middleware is defined in `src/NEvo.Core/Middlewares/`:

```csharp
interface IMiddleware<TInput, TResult>
{
    Task<TResult> ExecuteAsync(TInput input, Func<Task<TResult>> next, CancellationToken ct);
}
```

`MiddlewareHandler<TInput, TResult>` executes the chain with optional predicate filtering —
a middleware can declare `ShouldApply(input)` to be conditionally skipped.

There are two middleware chains in the pipeline:
- **Message-level** (`IMessageProcessingMiddleware`): cross-cutting concerns before strategy selection
- **Handler-level** (`IMessageProcessingHandlerMiddleware`): per-handler authorization, transaction, inbox and resilience

## Handler registration

Handlers are discovered via reflection at startup through `IMessageHandlerRegistry`.

- Commands and queries: one handler expected — `MoreThanOneHandlerFoundException` if multiple found
- Events: multiple handlers allowed — processed sequentially or in parallel per strategy

Handler adapters, built on the shared `MessageHandlerAdapter`
(`src/NEvo.Messaging/Handling/MessageHandlerAdapter.cs`), normalize different handler
interface signatures into `IMessageHandler`. The contract a third-party handler-type
author must implement is documented in `docs/development/extension-points.md`.

## HTTP edge and inbound headers

`NEvo.Messaging.Web` strips reserved headers from `/dispatch` envelopes and consults
`IInboundHeaderPolicy` before processing (see [Message context](message-context.md)). On
every endpoint a `Left` of `UnauthorizedAccessException` maps to 403, of
`ResourceNotFoundException` to 404 and anything else (including `KeyNotFoundException`) to 500.

## Stable guarantees

- All operations return `Either<Exception, T>`. Exceptions are not thrown through the
  pipeline; they are captured as `Left<Exception>`. Callers must handle both cases.
- `LanguageExt.Core` is a required dependency of `NEvo.Core` and `NEvo.Messaging`. This is
  a deliberate architectural choice, not incidental.

## Telemetry

`TelemetryMessageProcessingMiddleware` creates OpenTelemetry spans:
- Activity source name: `MessageProcessingSource`
- Handler-level: `MessageProcessingHandlerSource`
