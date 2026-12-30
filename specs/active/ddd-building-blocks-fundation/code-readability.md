# Readable code: review and proposed changes

The owner asked for a review of the code written so far, for better examples, and for a plan to fix it. `ReservationEventMapper.Map` was one example; this document covers all of
the changed code. The rules are decided in [D30 to D32](decisions.md#approved-decision--basis).

**State.** Nothing in the repository is fixed yet. Every "after" below was applied to a copy of the repository, which builds, and the existing tests pass there **without a change to any
test**. See [Evidence](#evidence).

## What we found

The code is correct, but four habits make it slow to read:

| Habit | Where it hurts most |
|---|---|
| A business decision hidden in one expression (LINQ + pattern + ternary) | Mapper of Reservations, sorting of the waiting list |
| Pipelines inside pipelines, and callbacks passed to helpers | `ChangeReservationPeriod`, `DomainEventDispatcher` |
| `Map(_ => { … })` around a method body, only to check a condition first | Four methods of `Reservation` |
| One method with several jobs | Check at start, `TransactionEngine.OpenAsync` |

One cause is our own guideline. `docs/development/coding-conventions.md` prefers functional composition over branching and says nothing about when to stop.

## The rules

This text replaces the last bullet of "The `Either<Exception, T>` convention" in `docs/development/coding-conventions.md`, and adds the section below it.

```markdown
- Compose steps that can fail with `.Bind`, `.Map`, `.BindAsync`, `.MapAsync` when they run one after another and each
  needs the success of the one before. A chain of one level is easier to read than checking `IsLeft` after every step.
  For everything else, see "Readable code".

## Readable code

Write a business rule so that a reader who knows the business, but not LINQ or LanguageExt, can follow it.

1. **Decide with statements.** When each element of a list needs its own decision, write one `foreach` with a `switch` or
   an `if`. LINQ is for plain filtering, sorting and projection. Read a list once, unless two named passes are clearer.
2. **A ternary chooses between two simple values.** No nesting, no `throw`, and no pattern that
   declares a variable around a LINQ query.
3. **At most one lambda inside another.** Otherwise give the inner pipeline a name: a private method that says what it does.
4. **A check without a value is an early return.** `if (cancelled) { return Refusals.ReservationCancelled; }`, not
   `EnsureNotCancelled().Map(_ => { … })`. Use `Bind` and `Map` when a value or an error really flows through.
5. **No callbacks between steps of one class.** Call the steps one after another. A delegate is fine for one thing that
   surrounds an operation, such as a transaction or a `try`/`catch`.
6. **Name a condition** that combines `&&` with `||`, or that needs a comment.
7. **No side effect and no `throw` inside `Select` or `Where`.**
8. **One method, one job.** When a method has parts that need a heading, make them methods.

The goal is not fewer lines. `foreach` is often longer, and that is fine.
```

## Examples: before and after

### 1. The mapper of Reservations

Before: the reader has to know that `SingleOrDefault() is { } x ? … : …` means "if there is one", and the list is read twice.

```csharp
public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) =>
    raised.OfType<Cancelled>().SingleOrDefault() is { } cancelled
        ? [new ReservationCancelled(cancelled.Reservation.Value)]
        : raised.OfType<HoldGivenUp>().Select(given => new PeriodGivenUp(given.Reservation.Value, given.Hold.Value));
```

After: one `case` per domain event. A new event is one more `case`.

```csharp
public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised)
{
    var published = new List<Event>();
    foreach (var domainEvent in raised)
    {
        switch (domainEvent)
        {
            case HoldGivenUp givenUp:
                published.Add(new PeriodGivenUp(givenUp.Reservation.Value, givenUp.Hold.Value));
                break;

            case Cancelled cancelled:
                // Says everything: whoever hears it gives up all periods of the reservation.
                return [new ReservationCancelled(cancelled.Reservation.Value)];
        }
    }

    return published;
}
```

*One difference that cannot be reached:* two `Cancelled` events in one group threw before; now the first one counts. A reservation is cancelled only once, because `Cancel()` refuses the
second time.

*Considered and rejected:* `Cancel()` could raise only `Cancelled`, and the mapper would need no special case. It would change the approved events, and Booking would lose its example of
several domain events that become one integration event (R10, AC4).

### 2. The mapper of Documents

The one-liner was readable, but every reader copies it, and it does not grow to a second event. After:

```csharp
public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised)
{
    foreach (var domainEvent in raised)
    {
        if (domainEvent is DocumentApproved approved)
        {
            yield return new DocumentWasApproved(approved.DocumentId);
        }
    }
}
```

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

After: three named steps. The pipelines stay, with at most one lambda inside another.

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

After: the three phases are three calls, tracking is a plain `try`/`finally` around the first two, and the transaction is marked in one place.

```csharp
public Task<Either<Exception, Unit>> DispatchAsync(IDomainEventSource aggregate, CancellationToken cancellationToken)
    => RollBackOnFailureAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(aggregate);
        ThrowIfMisconfigured();
        ThrowIfTransactionIsMissing(aggregate);

        // A handler dispatches the aggregate that is being handled: the running dispatch takes its new events.
        if (_handling.Contains(aggregate))
        {
            return Unit.Default;
        }

        return await HandleWaitingEventsAsync(aggregate, cancellationToken)
            .BindAsync(integrationEvents => PublishAsync(integrationEvents, cancellationToken));
    });

public Task<Either<Exception, Unit>> DispatchAsync<TAggregate>(IEnumerable<IDomainEvent> events, CancellationToken cancellationToken)
    => RollBackOnFailureAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(events);
        ThrowIfMisconfigured();

        var raised = events.ToArray();
        return await HandleAllAsync(raised, cancellationToken)
            .BindAsync(_ => PublishAsync(MapToIntegrationEvents(typeof(TAggregate), raised), cancellationToken));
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
/// Handles the events of the aggregate, and those its handlers raise on it, until none waits. Returns what they mean for
/// others. While this runs, a dispatch of the same aggregate joins it; when the result is published, it no longer does.
/// </summary>
private async Task<Either<Exception, Event[]>> HandleWaitingEventsAsync(
    IDomainEventSource aggregate, CancellationToken cancellationToken)
{
    _handling.Add(aggregate);
    try
    {
        var raised = new List<IDomainEvent>();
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
            if (handled.Case is Exception error)
            {
                return error;
            }

            raised.AddRange(events);
        }

        return MapToIntegrationEvents(aggregate.GetType(), raised);
    }
    finally
    {
        _handling.Remove(aggregate);
    }
}
```

The rest are small methods: `HandleAllAsync` (refuses an event that derives from `Event`, then handles in order until the first failure), `HandleAsync` (one event, error unwrapped),
`MapToIntegrationEvents` (mapper of the class, else of its base class), `PublishAsync` (errors unchanged), `ThrowIfMisconfigured`, `ThrowIfTransactionIsMissing`.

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
                   + "(NEvo.Ddd.EntityFramework), or set DomainEventOptions.RequireUndispatchedEventCheck = false.");
    }

    return errors.Count == 0
        ? null
        : new DomainEventConfigurationException(string.Join(Environment.NewLine, errors.Distinct()));
}
```

`DomainEventOf(messageType)` answers "which domain event does this message carry", `RequestedPropagations(handler, …)` returns what the attribute and the host ask for. The texts and their order stay.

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

| # | File | Rule | Change |
|---|---|---|---|
| **Framework** | | | |
| F-1 | `src/NEvo.Messaging.Ddd/DomainEventDispatcher.cs` | 5, 8 | Example 6 |
| F-2 | `src/NEvo.Messaging.Ddd/DomainEventStartupValidator.cs` | 2, 8 | Example 7. `Validate` throws from an `if`, not from a ternary |
| F-3 | `src/NEvo.Messaging.Ddd/ServiceCollectionExtensions.cs` | 6, 8 | `DomainEventOptions()` → `GetDomainEventOptions()`: a method must not have the name of its type. The two conditions of `AddIntegrationEventMapper` get names: `IsAggregate(type)`, `hasMapper`. The cast `(…)d.ImplementationInstance!` becomes a type pattern |
| F-4 | `src/NEvo.Ddd.EntityFramework/UndispatchedDomainEventsValidator.cs` | 4, 8 | Early return instead of a variable `result` that is changed in a nested `if`. `DescribeForgottenEvents` collects the texts with two plain loops |
| F-5 | `src/NEvo.Ddd.EntityFramework/DomainEventCheckStartupValidator.cs` | 1, 2 | `transactional` / `@checked` → `contextsInTransactions` / `contextsWithCheck`, compared with `Except`. `Unchecked`, which yields one text or none, → `AggregatesThatCollectEvents`, which returns names. `throw` from an `if` |
| F-6 | `src/NEvo.Ddd.EntityFramework/TypedIdConventions.cs` | 6, 8 | `FindValueType(type)` returns the type of the plain value, or null. `ConvertTypedIds` is then a loop with one `if` |
| F-7 | `src/NEvo.Ddd.EventSourcing/MessageEvents.cs`, `Deciding/AggregateDeciderExtractor.cs`, `Evolving/AggregateEvolverExtractor.cs` | 2, 7 | Deciders threw from a ternary inside `Select`, evolvers from an `if`. Both now call `MessageEvents.ThrowIfUsed(method, eventType)`. `IsMessage` and the text become private |
| F-8 | `src/NEvo.Messaging/Events/SequentialEventProcessingStrategy.cs` | 6 | The condition with `&&` and <code>&#124;&#124;</code> becomes `stopsOnFailure` |
| F-9 | `src/NEvo.Transactions/Engine/TransactionEngine.cs` | 8 | Example 8 |
| **Examples** | | | |
| B-1 | `NEvo.Booking.Reservations/ReservationEventMapper.cs` | 1, 2 | Example 1 |
| B-2 | `NEvo.Booking.Reservations.Domain/Reservation.cs` | 4 | Example 3, four methods; `EnsureNotCancelled` is removed |
| B-3 | `NEvo.Booking.Reservations/ReservationCommands.cs` | 3, 5 | Example 4 |
| B-4 | `NEvo.Booking.Reservations/ScreenReservationQueries.cs` | 1, 2 | Example 5 |
| B-5 | `NEvo.Booking.Availability/MaintenanceCommands.cs` | 3, 6 | The `async` lambda with a query and a pipeline in `PlanMaintenanceHandler` becomes `PlanAsync(room, command, ct)`; the query result is named `isUsedElsewhere` |
| B-6 | `NEvo.Booking.Availability/ClaimHandlers.cs` | 2 | `HoldRoomHandler`: the three ids get names before the call. `FindRoomOfHoldAsync`: early return instead of a ternary with a pattern around the query |
| B-7 | `examples/EventSourcing/…/Domain/DocumentIntegrationEvents.cs` | 1 | Example 2 |

No public type, signature, message text, log entry, event, HTTP answer or table changes.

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

For the breakdown. The work splits into two parts that share no file, so they can run in either order:

| Part | Contains | Proof |
|---|---|---|
| Framework and guideline | F-1 to F-9, and the new text of `docs/development/coding-conventions.md` | `NEvo.Messaging.Ddd.Tests`, `NEvo.Ddd.EntityFramework.Tests`, `NEvo.Ddd.EventSourcing.Tests`, `NEvo.Transactions.Tests`, `NEvo.Messaging.Tests`, `NEvo.Messaging.EntityFramework.Tests`, unchanged |
| Booking and Documents | B-1 to B-7 | `NEvo.Booking.Tests` with `Category=SqlServer`, `NEvo.EventSourcingExample.Tests`, unchanged |

- Both come **after** the review of the event sourcing Task (F-7 and B-7 change its files) and **before** the Tasks for Booking tests, samples and guides, because those quote or copy this code.
- Tests must not change in these two parts. If one has to change, behaviour changed: stop and report it.
- Code written later (samples, guide, walkthroughs) follows the same rules, and the guide shows the mapper of example 1.

## Evidence

On 2026-12-30, on a copy of commit `58bf77fb` with all changes above, no test file changed (*run*):

| Tests | Passed |
|---|---|
| `NEvo.Booking.Tests`, all 416, SQL Server included | 416 |
| `NEvo.Messaging.EntityFramework.Tests`, SQL Server included | 267 |
| `NEvo.Messaging.Tests` | 226 |
| `NEvo.Transactions.Tests`, `NEvo.Transactions.Independence.Tests` | 123, 3 |
| `NEvo.Messaging.Cqrs.Tests`, `NEvo.Messaging.Audit.Tests` | 109, 15 |
| `NEvo.Ddd.EventSourcing.Tests`, `NEvo.EventSourcingExample.Tests` | 87, 12 |
| `NEvo.Messaging.Ddd.Tests`, `NEvo.Ddd.EntityFramework.Tests`, `NEvo.Ddd.Tests` | 73, 59, 23 |
| `NEvo.EntityFramework.Tests`, `NEvo.Core.Tests`, `NEvo.Documentation.Samples.Tests` | 29, 24, 18 |

No test failed or was skipped. After the last edits, in F-2 and F-5 only, the tests of `NEvo.Messaging.Ddd`, `NEvo.Ddd.EntityFramework`, the Documents example and the 26 start and claim tests of Booking ran again and
passed. The projects for IAM, web and authorization were built but their tests did not run: no code they use changed, except the dispatch and transaction code tested above.
