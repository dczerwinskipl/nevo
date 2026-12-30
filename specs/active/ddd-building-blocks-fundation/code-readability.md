# Readable code: review and proposed changes

The owner asked for a review of the code written so far, for better examples, and for a plan to fix it. `ReservationEventMapper.Map` was one example; this document covers all of
the changed code. The principles and the way to announce events are decided in [D30 to D38](decisions.md#approved-decision--basis).

**State.** Nothing in the repository is fixed yet. Every "after" below was applied to a copy of the repository, which builds and passes its tests. The cleanup needs no change to a test. The new way to
announce events does; the [tests that change](#tests-that-change) are named. See [Evidence](#evidence).

## What we found

The code is correct, but four habits make it slow to read:

| Habit | Where it hurts most |
|---|---|
| A business decision hidden in one expression (LINQ + pattern + ternary) | Mapper of Reservations, sorting of the waiting list |
| Pipelines inside pipelines, and callbacks passed to helpers | `ChangeReservationPeriod`, `DomainEventDispatcher` |
| `Map(_ => { … })` around a method body, only to check a condition first | Four methods of `Reservation` |
| One method with several jobs | Check at start, `TransactionEngine.OpenAsync` |

One cause is our own guideline. `docs/development/coding-conventions.md` prefers functional composition over branching and says nothing about when to stop.

## The principles

This text replaces the last bullet of "The `Either<Exception, T>` convention" in `docs/development/coding-conventions.md`, and adds the section below it.

```markdown
- Compose steps that can fail with `.Bind`, `.Map`, `.BindAsync`, `.MapAsync` when they run one after another and each
  needs the success of the one before. Such a chain is easier to read than checking `IsLeft` after every step. For
  everything else, see "Readable code".

## Readable code

Write a business rule so that a reader who knows the business, but not LINQ or LanguageExt, can follow it.

These are principles, not limits on syntax. Nobody counts lambdas or lines. Choose the form that shows the intent best,
and depart from a principle when the code reads better that way. In a review the question is "can I follow this without
decoding it?", not "which rule does it break?". Code that already reads well stays as it is.

1. **Make decisions visible.** When each element of a list needs its own decision, a `foreach` with a `switch` or an `if`
   usually shows it best. LINQ is good for filtering, sorting and projection.
2. **Keep an expression small enough to read at once.** A ternary is good for choosing between two simple values. A nested
   one, a `throw` inside it, or a pattern around a whole query is a sign that statements or a name would help.
3. **Prefer a name to more nesting.** When a pipeline stands inside another one, a private method that says what the inner
   part does usually reads better.
4. **Refuse early.** A check that gives no value is easiest to read as an early return. Use `Bind` and `Map` where a value
   or an error really flows through.
5. **Show the order of the steps.** Let the steps of a class call each other directly. A delegate is natural for something
   that surrounds an operation, such as a transaction.
6. **Name what needs explaining.** A condition that needs a comment often needs a name instead.
7. **Keep queries free of surprises.** A side effect or a `throw` inside `Select` or `Where` runs when the reader does not
   expect it.
8. **One method, one job.** Parts of a method that need a heading are good candidates for methods of their own.
```

## Examples: before and after

### 1. Announcing events: the simple case

**What the owner decided** ([D32 to D36](decisions.md#approved-decision--basis)):

- One domain event in, one integration event out is the basis. It must cost one line.
- In the examples every domain event is announced, unless there is a business reason to leave it out or to join it. A comment says the reason.
- An event is never dropped because another one is in the same group.
- What leaves the domain is a domain decision. It stands in the module, in the slice it belongs to, and the module registers itself as a whole.

Before, in Booking: a class with one expression that hides the decision, and that throws `HoldGivenUp` away when `Cancelled` is in the group.

```csharp
public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) =>
    raised.OfType<Cancelled>().SingleOrDefault() is { } cancelled
        ? [new ReservationCancelled(cancelled.Reservation.Value)]
        : raised.OfType<HoldGivenUp>().Select(given => new PeriodGivenUp(given.Reservation.Value, given.Hold.Value));
```

After: no class, no loop. What is left is the decision itself, in `ReservationIntegrationEvents.cs`. `AddReservations()` calls it, so a host still registers the whole module with one call. Each line reads: of this aggregate, from this
event, to that event.

```csharp
internal static class ReservationIntegrationEvents
{
    public static IServiceCollection AddReservationIntegrationEvents(this IServiceCollection services) => services
        .AddIntegrationEventMapping<Reservation, HoldGivenUp, PeriodGivenUp>(e => new(e.Reservation.Value, e.Hold.Value))
        .AddIntegrationEventMapping<Reservation, Cancelled, ReservationCancelled>(e => new(e.Reservation.Value));
}
```

`Cancel()` now raises only `Cancelled`, because "cancelled" already says that every hold is given up. Other modules hear exactly what they hear today: one `ReservationCancelled`, whose handler
frees all claims of the reservation.

Leaving events out looks the same: what has no line stays private. In Documents:

```csharp
internal static class DocumentIntegrationEvents
{
    // Others may rely on an approved document only, so a draft and its changes are not announced.
    public static IServiceCollection AddDocumentIntegrationEvents(this IServiceCollection services) => services
        .AddIntegrationEventMapping<Document, DocumentApproved, DocumentWasApproved>(e => new(e.DocumentId));
}
```

Copying the data by hand is on purpose. This is where a typed id becomes a `Guid` and where somebody decides what others may see. Copying by property name would need reflection, which the
owner ruled out.

### 2. Announcing events: when one line is not enough

An aggregate can have **any number of mappings and mappers**, each independent of the others. These examples go into `samples`, with a shop as the domain.

| I need | I use |
|---|---|
| One event becomes one | A mapping |
| One event becomes several, of different types | A mapping for each. They can stand in different slices |
| The integration event needs data that the event does not carry | A mapping that also gets the aggregate |
| Several events become one: a header with its lines, a summary, the last value | A mapper class |
| One event becomes several of the same type; a condition; a service is needed | A mapper class |
| Something only for one kind of aggregate | A mapping or mapper of the derived class. Those of the base class still apply. In event sourcing a derived class is a state: register for the aggregate |
| A fixed order between two integration events of one dispatch | One mapper class that announces both. Otherwise those of mappings come before those of mappers |

One event, two results, no class. The second mapping asks for the aggregate:

```csharp
/// <summary>For everyone: the order is off.</summary>
public sealed record OrderWasCancelled(Guid OrderId) : Event;

/// <summary>For the warehouse: these goods can go back on the shelf.</summary>
public sealed record GoodsReleased(Guid OrderId, IReadOnlyList<OrderLine> Lines) : Event;

internal static class CancelOrder
{
    // Two independent mappings of one event. The second needs the lines, which the event does not carry.
    public static IServiceCollection AddCancelOrder(this IServiceCollection services) => services
        .AddIntegrationEventMapping<Order, OrderCancelled, OrderWasCancelled>(e => new(e.Order))
        .AddIntegrationEventMapping<Order, OrderCancelled, GoodsReleased>((order, e) => new(e.Order, [.. order.Lines]));
}
```

The aggregate is seen as it is after the handlers of its events, not as it was when the event was raised. When the value of that moment matters, it belongs into the domain event.

When the result depends on several events, write a mapper. It sees all events of one dispatch and is an ordinary class: it can join, sum up, take the last one, or use services from its constructor.

A header with its lines:

```csharp
/// <summary>A header with its lines: the warehouse can pack only a complete order, so it gets one event and not one per line.</summary>
internal sealed class OrderWithLinesMapper : IIntegrationEventMapper<Order>
{
    public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised)
    {
        var lines = raised.OfType<LineAdded>().Select(line => new OrderLine(line.Product, line.Quantity)).ToList();
        foreach (var placed in raised.OfType<OrderPlaced>())
        {
            yield return new OrderWasPlaced(placed.Order, placed.Customer, lines);
        }
    }
}
```

A summary instead of twenty events:

```csharp
/// <summary>Twenty moves in one delivery are one change for others, so that they do not calculate twenty times.</summary>
internal sealed class StockSummaryMapper : IIntegrationEventMapper<Product>
{
    public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised)
    {
        var moves = raised.OfType<StockMoved>().ToList();
        if (moves.Count > 0)
        {
            var last = moves[^1];
            yield return new StockLevelChanged(last.Product, moves.Sum(move => move.Quantity), last.NewLevel);
        }
    }
}
```

Each slice registers what it announces, also when several slices add to the same aggregate, as `CancelOrder` above and `PlaceOrder` here. The module puts them together:

```csharp
// PlaceOrder.cs
internal static class PlaceOrder
{
    public static IServiceCollection AddPlaceOrder(this IServiceCollection services) => services
        .AddIntegrationEventMapper<Order, OrderWithLinesMapper>();
}

// OrderingModule.cs
public static class OrderingModule
{
    /// <summary>The whole domain. The host calls only this; each slice registers what it announces.</summary>
    public static IServiceCollection AddOrdering(this IServiceCollection services) => services
        .AddDomainEvents()
        .AddPlaceOrder()
        .AddCancelOrder()
        .AddMoveStock();
}
```

**Mistakes that are caught.** Two mappings with the same three types, or the same mapper twice, stop the registration, also when one is for a base class and one for a derived class: the event would be published twice. The
usual cause is a module that is registered twice. A mapping for a state of an event-sourced aggregate, which would never run, stops the start. A mapping that returns null fails the dispatch before anything is published.

**The limit is one dispatch.** "The last reading of a sensor in every hour" crosses many commands, so no mapper sees it. There a domain event handler collects the readings in a state of its own, and a
job or a command announces the result. That is application code; the guide says so.

*Considered and rejected:*

| Idea | Why not |
|---|---|
| A base class with `Publish<T>(…)` in its constructor | Still a class and a registration, so it saves little |
| A mapping that returns a list | Hides whether an event becomes none, one or many. A mapping per result, or a mapper, says it |
| A setting or method that replaces the mappings of a base class | Brings back the silent loss. Who needs a difference registers for the derived classes |
| `foreach` with `yield return` in every module | Fine for two events, but 17 lines around the same two decisions. It stays possible: it is a mapper |
| `Cancel()` stays, and every event is announced | Other modules get two or three messages instead of one. A test of repeated delivery between the services fails, because it counts the messages (*run*) |

### 3. Rules of an aggregate

Before, in `ProposePeriod`, `Confirm`, `WithdrawProposal` and `Cancel`:

```csharp
public Either<Refusal, Unit> WithdrawProposal() =>
    EnsureNotCancelled().Map(_ =>
    {
        if (Proposal is { } proposal)
        {
            Raise(new HoldGivenUp(Id, proposal.HoldId));
            Proposal = null;
            Version++;
        }

        return unit;
    });
```

After: the refusals come first, as `Room` already does it. `EnsureNotCancelled` is no longer needed.

```csharp
public Either<Refusal, Unit> WithdrawProposal()
{
    if (Status == ReservationStatus.Cancelled)
    {
        return Refusals.ReservationCancelled;
    }

    if (Proposal is { } proposal)
    {
        Raise(new HoldGivenUp(Id, proposal.HoldId));
        Proposal = null;
        Version++;
    }

    return unit;
}
```

In `ProposePeriod` one refusal came from the wrapper and one from inside. Now both stand at the top:

```csharp
public Either<Refusal, Unit> ProposePeriod(Period period, HoldId holdId, TimeSpan timeToConfirm, DateTimeOffset now)
{
    if (Status == ReservationStatus.Cancelled)
    {
        return Refusals.ReservationCancelled;
    }

    if (!period.StartsAfter(now))
    {
        return Refusals.PeriodNotInFuture;
    }

    if (Proposal is { } earlier)
    {
        Raise(new HoldGivenUp(Id, earlier.HoldId));
    }

    Proposal = new ProposedPeriod(period, holdId, now + timeToConfirm);
    Version++;
    return unit;
}
```

`Room.FindPlanned(...).Map(maintenance => …)` stays: here a value flows.

### 4. Changing a period

Before: four levels of lambdas, a seven-argument message in the middle, and a callback that decides what "holding" includes. `ReserveRoom` has to pass a callback that does nothing.

```csharp
return authorizer.LoadForChangeAsync(db, new ReservationId(command.ReservationId), cancellationToken)
    .BindAsync(reservation => Period.Create(command.Start, command.End)
        .Bind(period => reservation.ProposePeriod(period, holdId, timeToConfirm, clock.GetUtcNow()))
        .MapLeft(RefusalExtensions.ToException)
        .BindAsync(_ => db.SaveReservationAsync(cancellationToken)
            .BindAsync(_ => commands.HoldAsync(
                new HoldRoom(
                    holdId.Value, reservation.Id.Value, reservation.HotelId.Value, reservation.RoomId.Value,
                    command.Start, command.End, timeToConfirm),
                () => domainEvents.DispatchAsync(reservation, cancellationToken),
                cancellationToken))));
```

After: three named steps. The pipelines stay, each small enough to read at once.

```csharp
public Task<Either<Exception, Unit>> HandleAsync(ChangeReservationPeriod command, IMessageContext context, CancellationToken cancellationToken) =>
    authorizer.LoadForChangeAsync(db, new ReservationId(command.ReservationId), cancellationToken)
        .BindAsync(reservation => Period.Create(command.Start, command.End)
            .MapLeft(RefusalExtensions.ToException)
            .BindAsync(period => ProposeAsync(reservation, period, cancellationToken)));

private Task<Either<Exception, Unit>> ProposeAsync(Reservation reservation, Period period, CancellationToken cancellationToken)
{
    var holdId = new HoldId(Guid.NewGuid());
    var timeToConfirm = options.Value.TimeToConfirm;
    var hold = reservation.AskToHold(holdId, period, timeToConfirm);

    return reservation.ProposePeriod(period, holdId, timeToConfirm, clock.GetUtcNow())
        .MapLeft(RefusalExtensions.ToException)
        .BindAsync(_ => db.SaveReservationAsync(cancellationToken))
        .BindAsync(_ => HoldAndGiveUpEarlierAsync(hold, reservation, cancellationToken));
}

// The new period is held before an earlier proposal is given up. The other way round, a proposal that shares a day with the
// earlier one would be accepted in one host and refused between services.
private Task<Either<Exception, Unit>> HoldAndGiveUpEarlierAsync(
    HoldRoom hold, Reservation reservation, CancellationToken cancellationToken) =>
    commands.DispatchAsync(hold, cancellationToken)
        .BindAsync(_ => domainEvents.DispatchAsync(reservation, cancellationToken))
        .ReleaseOnFailureAsync(hold, commands);
```

The helper no longer takes a callback. What stands before it in the pipeline is what it covers:

```csharp
/// <summary>What Availability is asked, so that nobody else gets the room in this period.</summary>
public static HoldRoom AskToHold(this Reservation reservation, HoldId holdId, Period period, TimeSpan duration) => new(
    holdId.Value, reservation.Id.Value, reservation.HotelId.Value, reservation.RoomId.Value, period.Start, period.End, duration);

/// <summary>
/// Releases the hold when it, or what followed it, failed, also when no answer says whether there is one. The failure is
/// returned unchanged. A release that fails changes nothing: the hold ends by itself.
/// </summary>
public static async Task<Either<Exception, Unit>> ReleaseOnFailureAsync(
    this Task<Either<Exception, Unit>> holding, HoldRoom hold, ICommandDispatcher commands)
{
    var result = await holding;
    if (result.IsLeft)
    {
        using var cleanup = new CancellationTokenSource(CleanupTime);
        await commands.DispatchAsync(new ReleaseHold(hold.HoldId), cleanup.Token);
    }

    return result;
}
```

`ReserveRoom` ends with its own named step:

```csharp
private async Task<Either<Exception, Unit>> SaveAndHoldAsync(
    Reservation reservation, TimeSpan timeToConfirm, CancellationToken cancellationToken)
{
    db.Reservations.Add(reservation);
    await db.SaveChangesAsync(cancellationToken);

    // The other module is asked last.
    var hold = reservation.AskToHold(reservation.HoldId, reservation.Period, timeToConfirm);
    return await commands.DispatchAsync(hold, cancellationToken)
        .ReleaseOnFailureAsync(hold, commands);
}
```

**Must stay:** save before the hold; hold before the dispatch; release only when the hold or the dispatch failed, not when loading, the domain or the save failed; five seconds of its own for
the release; "not found" before "invalid period".

### 5. The waiting list

Before, the order needs a comment, because it sorts by negative ticks:

```csharp
.OrderBy(waiting => waiting.ConfirmBy <= now)
// Ascending for those that still have time, descending for those that ran out.
.ThenBy(waiting => waiting.ConfirmBy <= now ? -waiting.ConfirmBy.UtcTicks : waiting.ConfirmBy.UtcTicks)
```

After, two named lists. The list in memory is read twice, which is the clearer way here.

```csharp
var stillHaveTime = open.Where(reservation => WaitsUntil(reservation) > now)
    .OrderBy(WaitsUntil)
    .ThenBy(reservation => reservation.Id.Value);
var ranOut = open.Where(reservation => WaitsUntil(reservation) <= now)
    .OrderByDescending(WaitsUntil)
    .ThenBy(reservation => reservation.Id.Value);

var page = stillHaveTime.Concat(ranOut)
    .Skip(Math.Max(query.Skip, 0))
    .Take(ReservationList.PageSize(query.Take))
    .ToList();
```

### 6. The dispatcher

The hardest class to read. Before: `RunAsync` takes the callbacks `take` and `mapped`; a local function `StopTracking` runs in two places, guarded by a flag; an error is marked in eight places
through `Doom` and `Doomed`; the second `DispatchAsync` builds a fake queue so that it fits.

After: the phases are plain calls, tracking is one `try`/`finally` around handling and mapping, and the transaction is marked in one place. An error is returned, not thrown.

```csharp
public Task<Either<Exception, Unit>> DispatchAsync(IDomainEventSource aggregate, CancellationToken cancellationToken)
    => RollBackOnFailureAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(aggregate);
        if (startupValidator.Error is { } configurationError)
        {
            return configurationError;
        }

        if (RequiresTransaction && Transaction is null)
        {
            return new DomainEventConfigurationException(
                $"The domain events of '{aggregate.GetType().FullName}' are dispatched without a transaction. "
                + "Run the command in one, or set DomainEventOptions.RequireTransaction = false.");
        }

        // A handler dispatches the aggregate that is being handled: the running dispatch takes its new events.
        if (_handling.Contains(aggregate))
        {
            return Unit.Default;
        }

        return await HandleAndMapAsync(aggregate, cancellationToken)
            .BindAsync(integrationEvents => PublishAsync(integrationEvents, cancellationToken));
    });

public Task<Either<Exception, Unit>> DispatchAsync<TAggregate>(IEnumerable<IDomainEvent> events, CancellationToken cancellationToken)
    => RollBackOnFailureAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(events);
        if (startupValidator.Error is { } configurationError)
        {
            return configurationError;
        }

        var raised = events.ToArray();
        return await HandleAllAsync(raised, cancellationToken)
            .BindAsync(_ => PublishAsync(mappings.Map(services, typeof(TAggregate), aggregate: null, raised), cancellationToken));
    });

/// <summary>No dispatch throws, and after a failed one the transaction can only roll back, also when the caller goes on.</summary>
private async Task<Either<Exception, Unit>> RollBackOnFailureAsync(Func<Task<Either<Exception, Unit>>> dispatch)
{
    Either<Exception, Unit> result;
    try
    {
        result = await dispatch();
    }
    catch (Exception exception)
    {
        result = exception;
    }

    result.IfLeft(error => Transaction?.MarkRollbackOnly(error));
    return result;
}

/// <summary>
/// Handles the waiting events and returns what they mean for others. While this runs, a dispatch of the same aggregate joins
/// it; when the result is published, it no longer does.
/// </summary>
private async Task<Either<Exception, Event[]>> HandleAndMapAsync(IDomainEventSource aggregate, CancellationToken cancellationToken)
{
    _handling.Add(aggregate);
    try
    {
        var raised = new List<IDomainEvent>();
        return await HandleUntilNoneWaitsAsync(aggregate, raised, cancellationToken)
            .MapAsync(_ => mappings.Map(services, aggregate.GetType(), aggregate, raised));
    }
    finally
    {
        _handling.Remove(aggregate);
    }
}

/// <summary>Handles the events of the aggregate, and those its handlers raise on it, and adds them to <paramref name="raised"/>.</summary>
private async Task<Either<Exception, Unit>> HandleUntilNoneWaitsAsync(
    IDomainEventSource aggregate, List<IDomainEvent> raised, CancellationToken cancellationToken)
{
    var rounds = 0;
    while (aggregate.TakeDomainEvents() is { Count: > 0 } events)
    {
        rounds++;
        if (rounds > MaxRounds)
        {
            return new InvalidOperationException(
                $"The handlers of the domain events of '{aggregate.GetType().FullName}' still raise new ones after {MaxRounds} rounds.");
        }

        var handled = await HandleAllAsync(events, cancellationToken);
        if (handled.IsLeft)
        {
            return handled;
        }

        raised.AddRange(events);
    }

    return Unit.Default;
}
```

The rest are small methods: `HandleAllAsync` (refuses an event that derives from `Event`, then handles in order until the first failure), `HandleAsync` (one event, error unwrapped),
`PublishAsync` (errors unchanged). Which mappings apply and in which order is a question of its own, so it has a class of its own, `IntegrationEventMappings`:

```csharp
/// <summary>First the mappings, in the order the events were raised; then the result of each mapper.</summary>
/// <param name="scope">The scope of the dispatch: the mappers come from it.</param>
/// <param name="aggregateType">The class of the aggregate.</param>
/// <param name="aggregate">The aggregate as it is now; null when the caller has only its events.</param>
/// <param name="raised">All events of one dispatch.</param>
public Event[] Map(IServiceProvider scope, Type aggregateType, IDomainEventSource? aggregate, IReadOnlyList<IDomainEvent> raised)
{
    if (raised.Count == 0)
    {
        return [];
    }

    var announced = new List<Event>();
    var ofAggregate = For(mappings, aggregateType).ToLookup(mapping => mapping.DomainEvent);
    foreach (var domainEvent in raised)
    {
        foreach (var mapping in ofAggregate[domainEvent.GetType()])
        {
            announced.Add(mapping.Map(aggregate, domainEvent) ?? throw new DomainEventConfigurationException(
                $"The mapping of '{mapping.DomainEvent.FullName}' to '{mapping.IntegrationEvent.FullName}' returned null. "
                + "A mapping always announces its event; use a mapper class for a condition."));
        }
    }

    foreach (var mapper in For(mappers, aggregateType))
    {
        foreach (var integrationEvent in mapper.Map(scope, raised))
        {
            announced.Add(integrationEvent ?? throw new DomainEventConfigurationException(
                $"The mapper '{mapper.Mapper.FullName}' returned null as an integration event. Leave the event out instead."));
        }
    }

    return [.. announced];
}

// The sort keeps the order of registration within a class.
private static IEnumerable<T> For<T>(IEnumerable<T> registrations, Type aggregateType)
    where T : IntegrationEventRegistration
    => registrations
        .Where(registration => registration.AppliesTo(aggregateType))
        .OrderBy(registration => NumberOfBaseClasses(registration.Aggregate));

private static int NumberOfBaseClasses(Type type) => type.BaseType is { } parent ? 1 + NumberOfBaseClasses(parent) : 0;
```

**Must stay:** rules I1 to I8. A dispatch of the same aggregate joins only until the mapper has finished (D21). Errors of the publisher are not unwrapped (D27). A lazy result of the mapper is read
inside the mapper phase. After 32 rounds there is an error. An empty group calls no mapper.

### 7. The checks at start

`DomainEventStartupValidator.FindErrors` is one method of about 60 lines with a `continue` in the middle, an array of two nullable values and four different checks. After, one method lists
what is checked, and each check has a name:

```csharp
private static DomainEventConfigurationException? FindError(
    IEnumerable<IMessageHandlerProvider> handlerProviders,
    DomainEventOptions options,
    IServiceProviderIsService registeredServices,
    IServiceProvider services)
{
    var transactions = services.GetService<TransactionalMessagingOptions>();
    var routes = services.GetService<IOptions<OutboxDeliveryOptions>>()?.Value.Routes.Keys ?? [];

    var errors = new List<string>();
    foreach (var handler in RegisteredHandlers(handlerProviders))
    {
        errors.AddRange(FindErrors(handler, transactions));
    }

    errors.AddRange(FindRouteErrors(routes));
    if (IsCheckMissing(options, registeredServices))
    {
        errors.Add("There is no check for undispatched domain events: call AddDomainEventCheck<TDbContext>() "
                   + "(NEvo.Ddd.EntityFramework) or AddCustomDomainEventCheck<TValidator>(), or set DomainEventOptions.RequireUndispatchedEventCheck = false.");
    }

    return errors.Count == 0
        ? null
        : new DomainEventConfigurationException(string.Join(Environment.NewLine, errors.Distinct()));
}
```

`DomainEventOf(messageType)` answers "which domain event does this message carry", `RequestedPropagations(handler, …)` returns what the attribute and the host ask for. The texts and their order stay; only the last one also names the new method (N-4).

### 8. Validators around the body of a transaction

`TransactionEngine.OpenAsync` has a lambda of 35 lines with its own `try`/`catch`/`finally`. It becomes a method, and the lambda only attaches and detaches:

```csharp
private async Task<Either<Exception, T>> RunAndValidateAsync<T>(
    ITransactionBoundary boundary, IServiceProvider services, Func<Task<Either<Exception, T>>> body, CancellationToken cancellationToken)
{
    ITransactionValidator[] validators = [];
    try
    {
        validators = services.GetServices<ITransactionValidator>().ToArray();
        var outcome = await body();
        if (validators.Length == 0 || outcome.IsLeft || boundary.IsRollbackOnly)
        {
            return Complete(boundary, outcome);
        }

        var validation = await ValidateAsync(boundary, validators, cancellationToken);
        return Complete(boundary, validation.Bind(_ => outcome));
    }
    catch (Exception exception)
    {
        boundary.MarkRollbackOnly(exception);
        return exception;
    }
    finally
    {
        if (boundary.IsRollbackOnly)
        {
            Abandon(boundary, validators);
        }
    }
}
```

**Must stay:** `Abandon` runs before `holder.Detach()`.

## All changes

| # | File | Principle | Change |
|---|---|---|---|
| **Mapping API and the refinements around it** | | | |
| N-1 | `src/NEvo.Messaging.Ddd/ServiceCollectionExtensions.cs`, `IntegrationEventRegistration.cs` (new, internal, instead of `IntegrationEventMapperRegistration.cs`) | – | `AddIntegrationEventMapping<TAggregate, TDomainEvent, TIntegrationEvent>`, with the event alone or with the aggregate. Any number of mappings and mappers; duplicates are refused, also across base and derived class |
| N-2 | `IntegrationEventMappings.cs` (new, internal), `DomainEventDispatcher.cs` | – | Everything registered for the class and its base classes applies, in the fixed order. Null is refused before anything is published. The dispatcher no longer looks for one mapper |
| N-3 | `samples/NEvo.Documentation.Samples/Ordering/` (new) | – | Example 2, with tests |
| N-4 | `ServiceCollectionExtensions.cs`, `CustomDomainEventCheckMarker.cs` (new, internal), text in `DomainEventStartupValidator.cs`; `UndispatchedDomainEventsException` from `NEvo.Ddd.EntityFramework` to `NEvo.Ddd` | – | `AddCustomDomainEventCheck<TValidator>()`, the extension point for stores without EF Core |
| N-5 | `src/NEvo.Transactions/Extensibility/ITransactionValidator.cs` | – | The comments say: validation only, rollback is local, `Abandon` is no compensation. No change of code |
| N-6 | `src/NEvo.Ddd.EventSourcing/EventSourcingStartupValidator.cs` | – | The host does not start when a mapping or mapper is registered for a state of an event-sourced aggregate |
| **Framework** | | | |
| F-1 | `src/NEvo.Messaging.Ddd/DomainEventDispatcher.cs` | 4, 5, 8 | Example 6 |
| F-2 | `src/NEvo.Messaging.Ddd/DomainEventStartupValidator.cs` | 2, 8 | Example 7. `Validate` throws from an `if`, not from a ternary |
| F-3 | `src/NEvo.Messaging.Ddd/ServiceCollectionExtensions.cs` | 6, 8 | `DomainEventOptions()` → `GetDomainEventOptions()`: a method must not have the name of its type. The refusals of N-1 get names from the start: `ThrowIfNoAggregate`, `IsAggregate`, `Meets` |
| F-4 | `src/NEvo.Ddd.EntityFramework/UndispatchedDomainEventsValidator.cs` | 4, 8 | Early return instead of a variable `result` that is changed in a nested `if`. `DescribeForgottenEvents` collects the texts with two plain loops |
| F-5 | `src/NEvo.Ddd.EntityFramework/DomainEventCheckStartupValidator.cs` | 1, 2 | `transactional` / `@checked` → `contextsInTransactions` / `contextsWithCheck`, compared with `Except`. `Unchecked`, which yields one text or none, → `AggregatesThatCollectEvents`, which returns names. `throw` from an `if` |
| F-6 | `src/NEvo.Ddd.EntityFramework/TypedIdConventions.cs` | 6, 8 | `FindValueType(type)` returns the type of the plain value, or null. `ConvertTypedIds` is then a loop with one `if` |
| F-7 | `src/NEvo.Ddd.EventSourcing/MessageEvents.cs`, `Deciding/AggregateDeciderExtractor.cs`, `Evolving/AggregateEvolverExtractor.cs` | 2, 7 | Deciders threw from a ternary inside `Select`, evolvers from an `if`. Both now pass their methods through `MessageEvents.ThrowOnMessageEvent()`, a `foreach` with an `if`. For deciders it stays **before** the filter on the command, so the same methods are refused with the same exception (*run*, also for a method without a command and with the command in second place) |
| F-8 | `src/NEvo.Messaging/Events/SequentialEventProcessingStrategy.cs` | 6 | The condition with `&&` and <code>&#124;&#124;</code> becomes `stopsOnFailure` |
| F-9 | `src/NEvo.Transactions/Engine/TransactionEngine.cs` | 8 | Example 8 |
| **Examples** | | | |
| B-1 | `NEvo.Booking.Reservations/ReservationEventMapper.cs` → `ReservationIntegrationEvents.cs`; `Cancel()` in `Reservation.cs` | 1, 2 | Example 1. `Cancel()` raises only `Cancelled` |
| B-2 | `NEvo.Booking.Reservations.Domain/Reservation.cs` | 4 | Example 3, four methods; `EnsureNotCancelled` is removed |
| B-3 | `NEvo.Booking.Reservations/ReservationCommands.cs` | 3, 5 | Example 4 |
| B-4 | `NEvo.Booking.Reservations/ScreenReservationQueries.cs` | 1, 2 | Example 5 |
| B-5 | `NEvo.Booking.Availability/MaintenanceCommands.cs` | 3, 6 | The `async` lambda with a query and a pipeline in `PlanMaintenanceHandler` becomes `PlanAsync(room, command, ct)`; the query result is named `isUsedElsewhere` |
| B-6 | `NEvo.Booking.Availability/ClaimHandlers.cs` | 2 | `HoldRoomHandler`: the three ids get names before the call. `FindRoomOfHoldAsync`: early return instead of a ternary with a pattern around the query |
| B-7 | `examples/EventSourcing/…/Domain/DocumentIntegrationEvents.cs` | 1 | Example 1. The class `DocumentEventMapper` goes, the reason for the private events is a comment |

F-1 to F-9 and B-2 to B-6 change no public type, signature, message text, log entry, event, HTTP answer or table. N-1 and N-4 add public methods and move one exception, N-1 and N-2 allow what was refused before,
and N-2 lets a derived aggregate use the mappers of its base class too; no aggregate in this repository has both. N-6 refuses a start that was accepted before; nothing in this repository registers for a state. B-1 changes the domain
events of `Cancel()`. In all of them the messages between the modules of Booking and those of Documents stay the same.

### Tests that change

| Test | Why |
|---|---|
| `ReservationTests.Cancel_EndsTheReservationAndItsProposal`, `Cancel_WithoutAProposal_GivesUpItsOneHold` | `Cancel()` raises only `Cancelled` |
| `IntegrationEventMapperTests.Dispatch_DerivedAggregate_UsesItsOwnMapperElseTheOneOfItsBase` | It expects the old rule that D36 replaces. Now: `Dispatch_DerivedAggregate_UsesTheMapperOfItsBaseAndItsOwn` |
| `ReservationEventMapperTests` (3 tests) | The class is gone. `ReservationIntegrationEventTests` replaces it: it dispatches both events through `AddReservations()` and reads what is published |

New tests: `IntegrationEventMappingTests` (one and several mappings of an event, with the aggregate, events without the aggregate, base and derived class in both orders, mappers next to mappings, a mapping that throws,
null from a mapping and a mapper, every refused registration), `MappingInheritanceTests` in the tests of event sourcing (base class and aggregate, a state refused), `CustomDomainEventCheckTests` (a store without EF Core, with public types only), the samples, and the two cases of F-7. No other test changes.

Helpers without tests that may change too: `TestHost.cs` (a switch for its default mapper) and `TestDomain.cs` (one more event with its handler, a name for `Room`) in `NEvo.Messaging.Ddd.Tests`.

### Looked at and kept

| Code | Why it stays |
|---|---|
| Handlers with one level: `WithdrawPeriodChange`, `ConfirmReservation`, `CancelReservation`, change, complete and cancel of maintenance | "Load, change, save, dispatch" reads from top to bottom. This is where composition helps |
| `ConfirmClaimAsync` with `Match` | Short, and it existed before this work |
| `MaintenanceAuditTrail` | One line per event, one shared method |
| `TransactionAggregates` (`ConditionalWeakTable` and a lock) | The difficulty is in the problem; the comments explain it |
| `AggregateSaveInterceptor`, the typed ids, `EventSourcedCommandExecutor` | Short, one job each |
| The new framework tests | Clear phases. Names and phases of the Booking tests belong to R8 and their own Task |

## Preparing the fix

### Tasks

For the breakdown. Finished Tasks stay as they are; these come after the review of `migrate-event-sourcing-to-ddd` and before `standardize-booking-tests`, in this order:

| Task | Contains | Proof |
|---|---|---|
| **New A: mapping API and custom check** | N-1, N-2, N-4, N-5, N-6 | New `IntegrationEventMappingTests`, `CustomDomainEventCheckTests`, `MappingInheritanceTests`; `NEvo.Messaging.Ddd.Tests`, `NEvo.Ddd.EntityFramework.Tests`, `NEvo.Ddd.EventSourcing.Tests`, `NEvo.Transactions.Tests` |
| **New B: readable framework code and the guideline** | F-1 to F-9, and the new text of `docs/development/coding-conventions.md` | The tests of A, `NEvo.Messaging.Tests`, `NEvo.Messaging.EntityFramework.Tests`: existing tests unchanged, new ones for F-7 |
| **New C: readable Booking and Documents, with the new mappings** | B-1 to B-7 | `NEvo.Booking.Tests` with `Category=SqlServer`, `NEvo.EventSourcingExample.Tests`: only the [named tests](#tests-that-change) change |

A comes first because it adds what C uses, and because A and B both change the dispatcher. Existing Tasks that change:

| Task | Change |
|---|---|
| `add-ddd-documentation-samples` | N-3 replaces its optional "mapper snippet": the shop with one event to one, one to several, with the aggregate, a header with lines, a summary |
| `write-ddd-usage-guides-and-walkthroughs` | The guide goes from one line per event, through leaving events out and several results of one event, to a mapper. New: the table "I need / I use", inheritance and states, the order between mappings and mappers, the custom check and that it does not cover EF Core, validation is no compensation. The split example is `StockMoved`, because Booking no longer joins events |
| `update-framework-architecture-docs` | `AddIntegrationEventMapping` and `AddCustomDomainEventCheck` in the reference of `NEvo.Messaging.Ddd`; the refusal of mappings for states in the one of `NEvo.Ddd.EventSourcing`; both exceptions in the one of `NEvo.Ddd`; `ITransactionValidator` validates only, local rollback and compensation are different things |

- Only the named tests and helpers may change in A to C. If another one has to, behaviour changed: stop and report it.
- Code written later (samples, guide, walkthroughs) is written in the spirit of the principles.

### Checklist for the final review

The final review answers these questions one by one, with the place in the code or the test that shows it.

| # | Mapping API |
|---|---|
| 1 | Is the simplest case one line, and does it read "from, to"? |
| 2 | Can one domain event become several integration events from two slices, without a shared class? |
| 3 | Does a derived aggregate announce what its base class registered, also when both have registrations, and in the documented order whichever is registered first? Does a mapping for a state of an event-sourced aggregate stop the start? |
| 4 | Is the same mapping or mapper refused, with an error that names both places, while different mappings of one event are allowed? |
| 5 | Is it documented what a mapping with the aggregate sees, that event sourcing cannot use it, and that mappers announce after mappings? |
| 6 | Does a host without EF Core start and find a forgotten event with its own check, with public types only? Do comment and guide say that this check does not cover a `DbContext`? |
| 7 | Do code comments and documents say that a validator only validates, and that rollback is local? |

| # | Readability |
|---|---|
| 8 | Is every change F-1 to F-9 and B-1 to B-7 made, or is there a reason why not? |
| 9 | Did only the named tests and helpers change? |
| 10 | Can a reader follow each changed method without decoding it? A departure from a principle that reads well is fine |
| 11 | Does `coding-conventions.md` present principles, without limits to count? |
| 12 | Does every example announce its domain events, or say in a comment why not? |

## Evidence

On 2026-12-30, on a copy of the code of commit `58bf77fb` with all changes above (*run*):

| Tests | Passed |
|---|---|
| `NEvo.Booking.Tests`, SQL Server included (416 before; 3 removed, 1 added) | 414 |
| `NEvo.Messaging.EntityFramework.Tests`, SQL Server included | 267 |
| `NEvo.Messaging.Tests` | 226 |
| `NEvo.Transactions.Tests`, `NEvo.Transactions.Independence.Tests` | 123, 3 |
| `NEvo.Messaging.Cqrs.Tests`, `NEvo.Messaging.Audit.Tests` | 109, 15 |
| `NEvo.Ddd.EventSourcing.Tests` (87 + 7 new), `NEvo.EventSourcingExample.Tests` | 94, 12 |
| `NEvo.Messaging.Ddd.Tests` (73 + 24 new), `NEvo.Ddd.EntityFramework.Tests`, `NEvo.Ddd.Tests` | 97, 59, 23 |
| `NEvo.EntityFramework.Tests`, `NEvo.Core.Tests`, `NEvo.Documentation.Samples.Tests` (18 + 3 new) | 29, 24, 21 |
| `NEvo.Messaging.Web.Tests`, `NEvo.Messaging.Authorization.Tests`, `NEvo.Web.Authorization.Tests` | 238, 29, 25 |
| `NEvo.Authorization.Tests`, `NEvo.Authorization.EntityFramework.Tests`, `NEvo.Orchestrating.Tests` | 209, 39, 5 |
| `NEvo.Audit.Tests`, `NEvo.Audit.EntityFramework.Tests`, `NEvo.Audit.Independence.Tests` | 30, 51, 2 |

No test was skipped. One test is sensitive to load: `OutboxDeliveryWorkerTests.ADatabaseThatGoesAwayAndComesBack_OnSqlServer` failed twice, both times while five test processes ran at the same time: a condition was not
met within its limit of one minute. The repeated run of the whole project passed each time, and no code of the outbox changed.
A mapping that asks for the aggregate `Document`, which is event-sourced, was tried and does not compile (`CS0311`).
The two new tests of F-7 also pass on today's code, so nothing changed there. The projects for IAM were built but their tests did not run: no code they use changed, except the dispatch and transaction code tested above.
