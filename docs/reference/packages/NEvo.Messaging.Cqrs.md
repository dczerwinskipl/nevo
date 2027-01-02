---
id: packages.nevo-messaging-cqrs
type: reference
title: NEvo.Messaging.Cqrs
status: current
dependencies:
  - NEvo.Messaging
summary: >
  CQRS command and query sides on top of NEvo.Messaging: Command/Query base types,
  ICommandHandler/IQueryHandler, ICommandDispatcher/IQueryDispatcher.
read_when:
  - inspecting NEvo.Messaging.Cqrs command and query dispatchers and handlers
---

# NEvo.Messaging.Cqrs

## Purpose

`NEvo.Messaging.Cqrs` adds command- and query-oriented types and dispatch on top of
[`NEvo.Messaging`](NEvo.Messaging.md)'s generic message pipeline: `Command`/`Query<TResult>`
base types, `ICommandHandler<TMessage>`/`IQueryHandler<TQuery, TResult>`, and
`ICommandDispatcher`/`IQueryDispatcher` for explicit (non-reflection-triggered) dispatch.

## When to use

Whenever you're dispatching commands (single-handler, write-side operations) or queries
(single-handler, typed-result read-side operations) — this is the standard way to add
CQRS support to a NEvo-based service. See `docs/usage/commands.md` and
`docs/usage/queries.md` for the task-oriented walkthroughs.

## When not to use

If you only need events (multi-handler, no result), `NEvo.Messaging`'s own event
support (`AddEvents()`) doesn't require this package.

## Responsibilities

- Define the `Command` and `Query<TResult>` message types (`Message`/`Message<TResult>`
  subclasses, per [`NEvo.Messaging.md`](NEvo.Messaging.md)'s `IMessage` contract).
- Provide `ICommandHandler<TMessage>`/`IQueryHandler<TQuery, TResult>` for handlers and
  adapt them into the generic `IMessageHandler` pipeline
  (`CommandHandlerAdapterFactory`/`QueryHandlerAdapterFactory`, both constructing the
  shared `MessageHandlerAdapter` from [`NEvo.Messaging.md`](NEvo.Messaging.md)).
- Provide `ICommandDispatcher`/`IQueryDispatcher` for dispatching directly
  (resolving/creating message context and delegating to the configured dispatch
  strategy; a query stays in this host unless its type is listed as external).
- Register the single-handler `CommandProcessingStrategy` and the single-handler,
  typed-result `QueryProcessingStrategy` used by
  [`NEvo.Messaging.md`](NEvo.Messaging.md)'s processing-strategy selection.

## Dependencies

Depends only on `NEvo.Messaging` — see
`src/NEvo.Messaging.Cqrs/NEvo.Messaging.Cqrs.csproj`'s single `ProjectReference`.

## Public surface

Grounded directly in `src/NEvo.Messaging.Cqrs/Commands/*.cs` and
`src/NEvo.Messaging.Cqrs/Queries/*.cs`.

```csharp
public record Command : Message
{
    public Command();
    public Command(Guid id, DateTime createdAt);
}

public abstract record Command<TResult> : Command, IMessage<TResult>
{
    public Command();
    public Command(Guid id, DateTime createdAt);
}

public interface ICommandHandler<in TMessage> where TMessage : Command
{
    Task<Either<Exception, Unit>> HandleAsync(TMessage message, IMessageContext messageContext, CancellationToken cancellationToken);
}

public interface ICommandHandler<in TCommand, TResult> where TCommand : Command<TResult>
{
    Task<Either<Exception, TResult>> HandleAsync(TCommand command, IMessageContext messageContext, CancellationToken cancellationToken);
}

public interface ICommandDispatcher
{
    Task<Either<Exception, Unit>> DispatchAsync(Command command, CancellationToken cancellationToken);
    Task<Either<Exception, TResult>> DispatchAsync<TResult>(Command<TResult> command, CancellationToken cancellationToken);
}

public abstract record Query<TResult> : Message<TResult>, IQuery
{
    public Query();
    public Query(Guid id, DateTime createdAt);
}

public interface IQueryHandler<in TQuery, TResult> where TQuery : Query<TResult>
{
    Task<Either<Exception, TResult>> HandleAsync(TQuery query, IMessageContext messageContext, CancellationToken cancellationToken);
}

public interface IQueryDispatcher
{
    Task<Either<Exception, TResult>> DispatchAsync<TResult>(Query<TResult> query, CancellationToken cancellationToken);
}

public record QueryDispatchStrategyConfiguration
{
    public HashSet<Type> ExternalTypes { get; }
}
```

`CommandDispatcher` (the default `ICommandDispatcher`) resolves the current
`IMessageContext` via `IMessageContextAccessor` (creating one via
`IMessageContextProvider` if none is set yet), then delegates to
`IMessageDispatchStrategyFactory<Command>` for both `Command` and `Command<TResult>`.
Dispatching a `Command<TResult>` through the base `DispatchAsync(Command, CancellationToken)`
overload runs the handler and drops the result (`Unit`). `QueryDispatcher` (the default
`IQueryDispatcher`) resolves/creates the context the same way. A query type in
`QueryDispatchStrategyConfiguration.ExternalTypes` goes to the registered
`IExternalMessageDispatchStrategy` that applies to it, so another host answers it. Every
other query, also a listed one without such a strategy, is processed in this host with
`IMessageProcessor.ProcessMessageAsync<TResult>`. This package holds no transport and no
HTTP reference: [`NEvo.Messaging.Web`](NEvo.Messaging.Web.md) brings REST and fills the
list.

### Breaking change: `ICommandDispatcher` adds `DispatchAsync<TResult>`

`ICommandDispatcher` adds `Task<Either<Exception, TResult>> DispatchAsync<TResult>(Command<TResult> command, CancellationToken cancellationToken)`.
Callers that only inject `ICommandDispatcher` and handlers implementing `ICommandHandler<TCommand>` are unaffected.
Any custom implementer, decorator or test double of `ICommandDispatcher` must implement the new overload.

`BREAKING CHANGE`: `ICommandDispatcher` now defines `DispatchAsync<TResult>(Command<TResult>, CancellationToken)`; update custom implementations and decorators to delegate or handle typed result commands.

## Configuration

```csharp
builder.Services.AddMessages();   // NEvo.Messaging
builder.Services.AddCommands();   // this package
builder.Services.AddQueries();    // this package — independent of AddCommands()
```

`AddCommands()` registers `IMessageHandlerFactory` for both `ICommandHandler<>` and
`ICommandHandler<,>`, `IMessageProcessingStrategy` and `IMessageProcessingStrategyWithResult`
→ `CommandProcessingStrategy`, `ICommandDispatcher` →
`CommandDispatcher`, and `IMessageDispatchStrategyFactory<Command>` →
`DefaultCommandDispatchStrategyFactory`. `AddQueries()` registers
`IMessageHandlerFactory` → `QueryHandlerAdapterFactory`,
`IMessageProcessingStrategyWithResult` → `QueryProcessingStrategy` (one shared instance
serves every `Query<TResult>` regardless of `TResult`), and `IQueryDispatcher` →
`QueryDispatcher`. Both `AddCommands()` and `AddQueries()` are idempotent
(`TryAdd*`/`TryAddEnumerable`-based) — a repeated call is a no-op, not a crash or a
duplicate registration.

Both helpers register `IMessageTransactionPolicyContributor` implementations.
With `AddTransactionalMessaging`, commands (including `Command<TResult>`) default to `Required` and `IQuery`
to `Supports`. To customize `CqrsTransactionPolicyOptions`, import `NEvo.Messaging.Cqrs`,
`NEvo.Messaging.Transactions` and `NEvo.Transactions` (for `TransactionPropagation`) and configure the transaction registration.

```csharp
services.AddTransactionalMessaging(o => o.ConfigureCqrs(c =>
    c.DefaultQueryPropagation = TransactionPropagation.Suppress));
```

The contributors alone enable no transactions and introduce no EF dependency.

## Limitations

- Command/Query handler resolution follows `NEvo.Messaging`'s single-handler rule (see
  [`NEvo.Messaging.md`](NEvo.Messaging.md) § Limitations). There is no multi-handler
  Query semantics.
- Commands with a result (`Command<TResult>`) are excluded from the inbox like every
  `IMessage<TResult>`, and cannot be dispatched to another host via
  [`NEvo.Messaging.Web`](NEvo.Messaging.Web.md)'s `AddRestMessageDispatcher`.

## Related packages

- [`NEvo.Messaging`](NEvo.Messaging.md) — the package this one extends.
- [`NEvo.Messaging.Web`](NEvo.Messaging.Web.md) depends on this package (for
  `Command`/`ICommandDispatcher` in its route-mapping helpers).

## Examples and tests

`tests/NEvo.Messaging.Cqrs.Tests/` is this package's dedicated test project —
characterization tests for the Command adapter/factory/strategy/dispatcher, Query
abstraction/discovery/dispatch tests (including end-to-end DI resolution, middleware
ordering, and cancellation propagation), and registration-idempotency tests for
`AddCommands()`/`AddEvents()`/`AddQueries()`.
