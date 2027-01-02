---
id: guides.commands
type: product
title: Commands
status: current
summary: >
  Dispatching a command via ICommandDispatcher and writing a command handler, using
  existing NEvo.Messaging.Cqrs extension points.
read_when:
  - defining and dispatching commands with NEvo.Messaging.Cqrs
---

# Commands

## Goal

Write and register a handler for your own command, and dispatch it — either directly
via `ICommandDispatcher` or from an HTTP endpoint.

## Prerequisites

- [`NEvo.Messaging.Cqrs`](../reference/packages/NEvo.Messaging.Cqrs.md) referenced and
  registered (`AddMessages()` + `AddCommands()`) — see [Quick start](quick-start.md) if
  you haven't done this yet.

## Steps

### 1. Define a command

A command without a return value is a `record` deriving from `Command`:

```csharp
public record CreateOrder(string CustomerId) : Command;
```

When the caller needs what the command produced (such as a created id or a new version), derive from `Command<TResult>`:

```csharp
public record CreateOrder(string CustomerId) : Command<Guid>;
```

### 2. Write a handler

For a command without a result:

```csharp
public class CreateOrderHandler : ICommandHandler<CreateOrder>
{
    public Task<Either<Exception, Unit>> HandleAsync(CreateOrder message, IMessageContext context, CancellationToken cancellationToken)
        => UnitExt.DefaultEitherTask; // NEvo.Core
}
```

For a command with a result, implement `ICommandHandler<TCommand, TResult>`:

```csharp
public class CreateOrderHandler : ICommandHandler<CreateOrder, Guid>
{
    public Task<Either<Exception, Guid>> HandleAsync(CreateOrder command, IMessageContext context, CancellationToken cancellationToken)
        => Task.FromResult<Either<Exception, Guid>>(Guid.NewGuid());
}
```

Handler discovery is reflection-based — register the handler type in `MessageHandlerExtractorConfiguration.Handlers`,
with no extra registration call; `AddCommands()` registers the adapters for both `ICommandHandler<TMessage>` and
`ICommandHandler<TCommand, TResult>`.

If your handler needs a permission check, put `[RequirePermission<T>]` on the command or the
handler method; see [Authorization](authorization.md).

### 3. Dispatch it

Directly, via `ICommandDispatcher`:

```csharp
await commandDispatcher.DispatchAsync(new CreateOrder("customer-1"), cancellationToken);
```

When the command derives from `Command<TResult>`, `DispatchAsync<TResult>` returns `Task<Either<Exception, TResult>>`.
Dispatching a `Command<TResult>` through the base `DispatchAsync(Command, CancellationToken)` overload runs the handler
and drops its result (`Unit`).

Or over HTTP, via `NEvo.Messaging.Web`'s `MapCommandEndpoint<TCommand>` (200 with `{}`) or
`MapCommandEndpoint<TCommand, TResult>` (200 with the result as JSON) — see [Quick
start](quick-start.md) step 5 for the full example.

Transaction defaults (`Required`), retries, permissions, `[Audited]` and `AuditAllCommands` apply to `Command<TResult>`
the same way as to `Command`. The inbox leaves `Command<TResult>` out (like every `IMessage<TResult>`), and dispatching
a `Command<TResult>` to another host via `AddRestMessageDispatcher` is not supported.

### 4. Commit local changes with the command

After registering the context, enable transactions at startup.

```csharp
services.AddMessages().AddCommands();
services.AddTransactionalMessaging();
services.AddEntityFrameworkMessageTransactions<AppDbContext>();
```

Commands default to `Required` with this setup. Modify the enlisted context and
return `Right` on success. The coordinator flushes before a joining nested dispatch
and before commit. Propagate a nested `Left`. A shared failure marks the transaction
rollback-only even if the outer command returns success. Keep external sends in
the [outbox](inbox-outbox.md).

### 5. Refuse a command

Return `MessageRefusedException` for an expected business "no", with a stable code and a message:

```csharp
return new MessageRefusedException("room.not-available", "The room is taken in this period.");
```

The HTTP endpoints of `NEvo.Messaging.Web` answer it with 409 and send the code as `nevoCode` in the problem details (see
[status mapping](../reference/packages/NEvo.Messaging.Web.md)). Callers compare the code. A refusal is still a `Left`: it rolls
back a shared transaction.

## Constraints and failure modes

Command handler resolution requires exactly one handler for a given command type —
`MoreThanOneHandlerFoundException` if multiple are registered. If you need multiple
independent reactions to the same trigger, use an event instead — see
[Events](events.md).

## Verification

`dotnet build` confirms your handler satisfies `ICommandHandler<TMessage>`; dispatching
the command and observing a `Right` result (or your handler's own side effect, e.g. a
`Console.WriteLine` during development) confirms it's wired up and discovered
correctly.

## Next steps

[Events](events.md) — for multi-handler, fire-and-react scenarios instead of a single
command handler. [Queries](queries.md) — for read-side operations that return a typed
result instead of `Unit`.
