---
id: development.processing-model
type: architecture
title: Processing model
status: current
read_when:
  - adding a new message type
  - changing dispatch strategy
  - modifying handler resolution
summary: >
  Describes how NEvo selects a processing strategy for a given message and how handlers
  are resolved. Strategy pattern with factory, predicate-filtered selection.
related:
  - development.messaging-pipeline
---

# Processing model

## Strategy pattern

The factory selects the first registered strategy whose `ShouldApply` matches
the message and context. Commands and events use `IMessageProcessingStrategy`.
Queries use `IMessageProcessingStrategyWithResult` and its generic
`ProcessMessageWithResultAsync<TResult>` method. Strategy selection order is
independent of [middleware stage ordering](messaging-pipeline.md).

## Built-in strategies

| Strategy | Applies to | Behavior |
|---|---|---|
| `CommandProcessingStrategy` | `Command` and `Command<TResult>` (from `NEvo.Messaging.Cqrs`) | Resolves one handler; returns `Unit` for `Command` or `TResult` for `Command<TResult>` |
| `QueryProcessingStrategy` | `Query<TResult>` | Resolves one handler and returns its typed result |
| `SequentialEventProcessingStrategy` | Events (default) | Resolves all handlers, runs them in sequence |
| `ParallelEventProcessingStrategy` | Events (opt-in) | Resolves all handlers, runs them in parallel |

Commands that implement `IRepeatableMessage` use the same `CommandProcessingStrategy` and handler resolution;
idempotency is handled orthogonally by the stage-350 operation middlewares (see
[Operation stages](messaging-pipeline.md#operation-stages)). A registered handler for an `IRepeatableMessage`
without `AddOperations()` fails startup validation (`ValidateOnStart`) and runtime dispatch.

The old `ForceSingleThread()` switch was removed. NEvo resolves
`EventExecutionMode` from `EventProcessingOptions.ForEvent<TEvent>`, then
`[EventExecution]` on the event type, then `DefaultExecutionMode` (`Sequential`).

Each parallel handler gets its own DI scope, child message context and handler
middleware chain. Parallel handlers use `Suppress` or `RequiresNew`.
Sequential handlers inherit the event boundary by default. See
[failure semantics](failure-semantics.md) for short-circuiting and partial success.

The envelope of a domain event is processed by `SequentialEventProcessingStrategy` regardless of these options and stops at
its first failing handler, see [the in-process message](messaging-pipeline.md#the-in-process-message).

There is no `ICommand`/`ICommand<TResult>` interface in NEvo — commands are modeled as
the concrete `Command` record type (a `Message` subclass) provided by
`NEvo.Messaging.Cqrs`, not an interface.

## Handler resolution

`IMessageHandlerRegistry` maps message types to handler instances:

```csharp
Either<Exception, IMessageHandler> GetMessageHandler(IMessage)          // single
IEnumerable<IMessageHandler> GetMessageHandlers(IMessage)               // multiple
```

Errors:
- `NoHandlerFoundException` — no handler registered for this message type
- `MoreThanOneHandlerFoundException` — multiple handlers found when only one is allowed

Handler adapters (`IMessageHandlerFactory`) create typed wrappers from registered DI types,
normalizing `ICommandHandler<T>`, `IEventHandler<T>` etc. into the common
`IMessageHandler` interface. `AddQueries()` registers `QueryHandlerAdapterFactory` for
`IQueryHandler<TQuery, TResult>`.

## Intended extension points

New strategies can be registered by implementing `IMessageProcessingStrategy` and adding
to the factory. The factory selection is ordered — strategy registration order matters.

New handler types require a corresponding `IMessageHandlerFactory` adapter — see
`docs/development/extension-points.md` for the contract a third-party handler-type
author must implement.
