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
| 350 | Operation (`AddOperations()`) | Operation (`AddOperations()`) |
| 400 | TransactionRetry | Inbox |
| 500 | Transaction | Resilience |
| 600 | Inbox | Custom |
| 700 | Custom | — |

`AddMessages()` supplies correlation, causation and telemetry. Register
[authorization](../usage/authorization.md) at the two Authorization stages;
`AddMessageAuthorization` (`NEvo.Messaging.Authorization`) does so with
`AuthorizationContextMiddleware` (message 300) and `PermissionEnforcementMiddleware`
(handler 200), see [Authorization stages](#authorization-stages).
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

## Authorization stages

```
message chain:  Authorization 300 → TransactionRetry 400 → Transaction 500 → Inbox 600 → strategy
  strategy → per handler:  Authorization 200 → Transaction 300 → Inbox 400 → [Guard 450] → Resilience 500 → handler
```

- **Message 300, `AuthorizationContextMiddleware`**: establishes the frame, identity and an
  empty snapshot memo. It makes no provider call, so an authenticated message without
  requirements never contacts the access provider. Retry attempts re-run only stages
  above 400 in a child context that inherits the feature.
- **Handler 200, `PermissionEnforcementMiddleware`**: for every handler invocation and
  attempt it pushes a fresh tracker, collects `[RequirePermission<T>]` from the message type
  and the handler method (AND), resolves the snapshot lazily and checks the grant by id and,
  when a `For<TMessage>()` binding exists, the message itself. Without requirements it only
  calls `next()`. A denial or a failed resolution is a `Left`: it sits outside the handler
  transaction and inbox but inside the message transaction, which rolls back together with
  its inbox row. Neither is transient, so neither is retried by default.
- **Handler 450, `ScopedAccessGuardMiddleware`** (opt-in `EnableScopedAccessGuard`, a
  development and test tool): inside the handler transaction (300) and inbox (400), outside
  resilience (500). A duplicate delivery is short-circuited by the inbox before it, so it
  never sees one. After a `Right` from the handler it returns
  `Left(ScopedAccessNotEnforcedException)` when a required scoped permission was neither
  checked against the message nor consulted. The inbox then does not register the handler
  and the transaction rolls back; without an active transaction the message still fails but
  nothing rolls back.

## Audit stages

`NEvo.Messaging.Audit` adds two handler-level middlewares, for audited handlers only (`[Audited]` or
`AuditAllCommands`):

- **Handler 150**, before enforcement (200): allocates the audit operation, so that a permission denial has an
  operation to be recorded against, and so do the handler transaction (300) and inbox (400).
- **Handler 460**, inside the inbox (400) and the guard (450), outside resilience (500): opens the operation's
  execution scope around the handler. A duplicate delivery never reaches it, so it writes no second record.

The audit **outcome** is not decided by a message stage. An observer of the transaction engine
(`IExecutionLifecycleObserver`) classifies each operation from the final outcome, after retries and commit or
rollback, so a message stage cannot report success for work that was rolled back. See
[`NEvo.Messaging.Audit`](../reference/packages/NEvo.Messaging.Audit.md) and [Audit](../usage/audit.md).

## Operation stages

`AddOperations()` (`NEvo.Messaging`) installs two opt-in middlewares at stage **350** for messages implementing
`IRepeatableMessage` (see [Repeatable operations](../usage/repeatable-operations.md)):

- **Message 350 (`MessageProcessingStage.Operation`)**, outside `TransactionRetry` (400) and `Transaction` (500):
  validates the UUIDv7 `OperationId` (rejecting invalid or >1-day-future ids with `MalformedMessageException`
  before any transaction or audit starts), passes nested messages inside an active transaction through as ordinary
  messages, records final refusals (`MessageRefusedException` and `OutdatedVersionException`) in a separate 5-second
  transaction after rollback, and maps exhausted concurrency races or database timeouts to `503 operation.try-again`
  for repeatable messages only.
- **Handler 350 (`MessageProcessingHandlerStage.Operation`)**, inside the transaction and after `AuditEntryMiddleware`
  (150) and `PermissionEnforcementMiddleware` (200): identifies the caller via `IOperationCaller`, checks retention
  (`operation.expired`), claims or replays the operation in `IOperationStore` (detecting `operation.reused` via
  SHA-256 fingerprint), tags `Activity.Current` with `nevo.operation.replayed = true` on replay (signaling audit
  to stay silent), and stores the serialized result in the same transaction on success.

**Stage compatibility:** Stage `350` is newly occupied only when `AddOperations()` is registered. Custom middleware
registered at `350` runs adjacent to it; choose a distinct order when relative placement matters.

The message retry and transaction middlewares are adapters: they resolve the policy and hand the pipeline to the
`NEvo.Transactions` engine, which owns transactions and the retry loop (see the
[transaction model](transaction-model.md)).

## The in-process message

A domain event of [`NEvo.Ddd`](../reference/packages/NEvo.Ddd.md) is not a message. `NEvo.Messaging.Ddd` wraps it in an
envelope that implements the internal `IInProcessMessage` (`src/NEvo.Messaging/IInProcessMessage.cs`): a message that lives
only in the host and the transaction of its publisher. The pipeline treats it differently in seven places, whatever the host
configured:

| Place | Behaviour for an in-process message |
|---|---|
| Choice of the execution mode (`EventProcessingOptions`) | Always sequential |
| `SequentialEventProcessingStrategy` | Stops at the first failing handler, also without a transaction |
| `TransactionPolicyResolver` | Always joins the transaction of its publisher. Without one it opens its own, if the host has transactions, which is never retried |
| Inbox, message and handler level | Skipped |
| `MessageHandlerAdapter` | The handler gets the content, the domain event, not the envelope |
| `MessageEnvelopeMapper`, both directions | Refuses. This covers `/dispatch`, the outbox and REST dispatch |
| Telemetry and execution scope names | Name the type of the content |

The dispatcher calls `IMessageProcessor` directly and never asks for a publish strategy, so a host that sends all events to
an outbox does not send domain events.

The refusal is narrow on purpose: it concerns only in-process messages. Other messages marked `[PrivateMessage]` are still
accepted by `/dispatch`, see [known issues](../project/known-issues.md). The public `[DomainEvent]` attribute
(`DomainEventAttribute`) has been **removed**: mark a message that stays in the host with `[PrivateMessage]`, or make it a
domain event of `NEvo.Ddd`.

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
`IInboundHeaderPolicy` before processing (see [Message context](message-context.md)); with
message authorization installed any `nevo-auth-*` key rejects the request. What
each endpoint answers for a `Left` is the
[status mapping of `NEvo.Messaging.Web`](../reference/packages/NEvo.Messaging.Web.md#inbound-headers-and-status-mapping).

## Stable guarantees

- All operations return `Either<Exception, T>`. Exceptions are not thrown through the
  pipeline; they are captured as `Left<Exception>`. Callers must handle both cases.
- `LanguageExt.Core` is a required dependency of `NEvo.Core` and `NEvo.Messaging`. This is
  a deliberate architectural choice, not incidental.

## Telemetry

`TelemetryMessageProcessingMiddleware` creates OpenTelemetry spans:
- Activity source name: `MessageProcessingSource`
- Handler-level: `MessageProcessingHandlerSource`
