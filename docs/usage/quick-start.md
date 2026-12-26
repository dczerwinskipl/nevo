---
id: guides.quick-start
type: product
title: Quick start
status: current
summary: >
  Minimal working setup using NEvo.Core and NEvo.Messaging: register the pipeline, add
  NEvo.Messaging.Cqrs for a first real handler, expose it over HTTP via
  NEvo.Messaging.Web, then publish and react to an event — the same end-to-end
  "request → command → event → independent handler" shape the example applications
  build on.
read_when:
  - getting started with NEvo for the first time
---

# Quick start

## Goal

Get a message dispatched through NEvo's processing pipeline in a new project, starting
from the two packages every consumer builds on:
[`NEvo.Core`](../reference/packages/NEvo.Core.md) and
[`NEvo.Messaging`](../reference/packages/NEvo.Messaging.md).

## Prerequisites

See [Installation](installation.md) — reference `NEvo.Core` and `NEvo.Messaging` via
`ProjectReference` before continuing.

## Steps

### 1. Register the pipeline

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddMessages();
var app = builder.Build();
```

`WebApplication.CreateBuilder` (not the plain `Host.CreateApplicationBuilder`) is used
from the start because step 5 below exposes the handler over HTTP — this matches how the
hosts in `examples/BookingSystem` are bootstrapped (`Program.cs`).
`AddMessages()` (from `NEvo.Messaging`) registers `IMessageProcessor`, the handler
registry, context accessor, and the default correlation/causation/telemetry middleware
— see [`NEvo.Messaging`](../reference/packages/NEvo.Messaging.md) § Configuration for
the full list of what this registers.

### 2. Define a message

```csharp
public record SayHello(string Name) : IMessage
{
    public Guid Id { get; } = Guid.NewGuid();
    public DateTime CreatedAt { get; } = DateTime.UtcNow;
}
```

`IMessage` (from `NEvo.Messaging`) is the base contract every dispatchable message
implements — see [`NEvo.Messaging`](../reference/packages/NEvo.Messaging.md) § Public
surface.

### 3. Dispatch it manually — and see why that's not the real path

```csharp
var processor = app.Services.GetRequiredService<IMessageProcessor>();
var context = app.Services.GetRequiredService<IMessageContextProvider>().CreateContext();
Either<Exception, Unit> result = await processor.ProcessMessageAsync(new SayHello("world"), context, CancellationToken.None);
```

This runs `SayHello` through the full middleware chain. **It will fail** at this point
with "no handler found" — `NEvo.Core`/`NEvo.Messaging` alone define the pipeline and the
`IMessage`/`IMessageHandler` contracts, but writing a raw `IMessageHandler` by hand
requires manually constructing a `MessageHandlerDescription` and registering it into
`MessageHandlerExtractorConfiguration` yourself. There is no ergonomic handler-authoring
story in these two packages alone — handler discovery is driven entirely by
`IMessageHandlerFactory` implementations keyed by handler interface
(`src/NEvo.Messaging/Handling/MessageHandlerExtractor.cs`), and none ships in
`NEvo.Messaging` itself. Manually resolving `IMessageProcessor` like this is also not
how any real service serves a request — steps 4-5 below replace it with the actual
mechanism the example applications use.

### 4. Add `NEvo.Messaging.Cqrs` for a first real handler

`NEvo.Messaging.Cqrs` is almost always the next package a consumer adds — it's the
thin, ergonomic layer that makes writing and registering a handler practical:

```csharp
builder.Services.AddCommands(); // NEvo.Messaging.Cqrs
builder.Services.Configure<MessageHandlerExtractorConfiguration>(options =>
    options.Handlers.Add(typeof(SayHelloHandler))); // handlers are listed, not scanned

public record SayHello(string Name) : Command;

public class SayHelloHandler : ICommandHandler<SayHello>
{
    public Task<Either<Exception, Unit>> HandleAsync(SayHello message, IMessageContext context, CancellationToken cancellationToken)
    {
        Console.WriteLine($"Hello, {message.Name}!");
        return UnitExt.DefaultEitherTask;
    }
}
```

See [`NEvo.Messaging.Cqrs`](../reference/packages/NEvo.Messaging.Cqrs.md) for how
commands are registered and dispatched (`ICommandDispatcher`). The package has a query
side too (`AddQueries()`), which this guide does not use.

### 5. Expose it over HTTP

Resolving `IMessageProcessor`/`ICommandDispatcher` by hand (step 3) is not how a real
request reaches a handler. The command endpoints of the example applications instead use
[`NEvo.Messaging.Web`](../reference/packages/NEvo.Messaging.Web.md)'s
`MapCommandEndpoint<TCommand>`, which maps an HTTP `POST` straight to
`ICommandDispatcher.DispatchAsync` (`src/NEvo.Messaging.Web/RoutesExtensions.cs`):

```csharp
app.MapCommandEndpoint<SayHello>("/api/say-hello");
```

```bash
curl -X POST https://localhost:<port>/api/say-hello \
  -H "Content-Type: application/json" -d '{"name":"world"}'
```

This now reaches `SayHelloHandler` over HTTP, using the same route mapping as
`POST /api/reservations` in the [booking system](example-app-walkthrough.md)
(unauthenticated here, for simplicity — that endpoint additionally requires a token
and a permission).

### 6. Publish an event, and react to it independently

A command handler can also publish an event that other, independent handlers react to
— this is how side effects are fanned out. Add `AddEvents()` (from `NEvo.Messaging`),
define an event, publish it from the handler, add a second, independent handler that
reacts to it, and list that handler too:

```csharp
builder.Services.AddEvents(); // registers IEventPublisher and event handler discovery
builder.Services.Configure<MessageHandlerExtractorConfiguration>(options =>
    options.Handlers.Add(typeof(GreetedAuditHandler)));

public record Greeted(string Name) : Event;

public class SayHelloHandler(IEventPublisher eventPublisher) : ICommandHandler<SayHello>
{
    public async Task<Either<Exception, Unit>> HandleAsync(SayHello message, IMessageContext context, CancellationToken cancellationToken)
    {
        Console.WriteLine($"Hello, {message.Name}!");
        return await eventPublisher.PublishAsync(new Greeted(message.Name), cancellationToken);
    }
}

public class GreetedAuditHandler : IEventHandler<Greeted>
{
    public Task<Either<Exception, Unit>> HandleAsync(Greeted message, IMessageContext context, CancellationToken cancellationToken)
    {
        Console.WriteLine($"Audit: greeted {message.Name}");
        return UnitExt.DefaultEitherTask;
    }
}
```

Calling `POST /api/say-hello` now prints both the handler's own line and the audit
handler's line — the handler of the command and, apart from it, the handler of the event
it published. The [booking system](example-app-walkthrough.md#command-or-event) shows the
same shape in running code, and when to use a command and when an event.

## Constraints and failure modes

- Step 3's manual dispatch will fail with "no handler found" until a handler is
  registered — this is expected, not a bug; see step 3's explanation.
- Both handlers in step 6 run inside the same event dispatch — if you extend this
  pattern to more handlers, see `docs/development/failure-semantics.md` for what
  happens when one of several handlers for the same event fails.

## Verification

- A successful `HandleAsync` invocation for `SayHelloHandler` (observable via the
  `Console.WriteLine` in step 4, or by asserting on the `Either<Exception, Unit>`
  returned from dispatch) confirms the pipeline, registration, and handler discovery are
  all wired correctly.
- After step 5, `curl`ing `/api/say-hello` returns `200 OK` and prints `Hello, world!` to
  the console.
- After step 6, the same request additionally prints `Audit: greeted world` — confirming
  the published `Greeted` event reached its independent handler.

## Next steps

- [Choosing packages](choosing-packages.md) — which packages to add next based on what
  your service needs (authorization, persistence, HTTP transport, orchestration).
- [Booking system walkthrough](example-app-walkthrough.md) — a full, working example,
  as a monolith and as separate services, combining several of these packages.
