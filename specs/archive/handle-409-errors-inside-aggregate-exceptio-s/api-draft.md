# Public API draft

New and changed public API. The owner approves it with the design.

## New: `ConcurrencyConflictException`

Package and namespace `NEvo.Transactions`.

```csharp
/// <summary>Somebody else changed the same data first. NEvo.Messaging.Web answers it with 409.</summary>
public class ConcurrencyConflictException(string? message = null, Exception? innerException = null)
    : InvalidOperationException(message ?? "The data was changed meanwhile. Look again and repeat.", innerException)
{
    /// <summary>The code of every conflict in an HTTP answer. A derived type cannot change it.</summary>
    public const string Code = "concurrency-conflict";

    /// <summary>
    /// The conflict that decides the answer to <paramref name="exception"/>, or null. Looks through causes and through an
    /// AggregateException with exactly one error.
    /// </summary>
    public static ConcurrencyConflictException? Find(Exception? exception);
}
```

An application may throw or return it for a store that NEvo does not know, and may derive from it. A derived type is never
retried by a transaction.

## New member: `ITransactionProvider.TranslateConflict`

Namespace `NEvo.Transactions.Extensibility`, for authors of storage adapters.

```csharp
/// <summary>
/// Returns a <see cref="ConcurrencyConflictException"/> for the conflict exception of the store, with the original as its inner
/// exception, and any other exception unchanged. Called when an error leaves a message handler.
/// </summary>
Exception TranslateConflict(Exception exception) => exception;
```

The default keeps existing implementations compiling. A class that wraps another provider should forward the call. Without it, a
publisher sees the exception of the store.

## Changed base types

| Type | Base type today | New base type |
|---|---|---|
| `IamConcurrencyConflictException` | `InvalidOperationException` | `ConcurrencyConflictException`, so still an `InvalidOperationException` |
| `AggregateConcurrencyException` | `Exception` | `ConcurrencyConflictException`, so now also an `InvalidOperationException` |

Constructors, properties and messages stay.

## Usage

A module writes nothing. An own endpoint that does not use the mapping of NEvo can do the same:

```csharp
return result.Match(
    Right: value => Results.Ok(value),
    Left: error => ConcurrencyConflictException.Find(error) is { } conflict
        ? Results.Problem(conflict.Message, statusCode: 409)
        : Results.Problem(error.Message, statusCode: 500));
```

A publisher that wants to know why the event failed:

```csharp
var published = await events.PublishAsync(new RoomDeactivated(id), cancellationToken);
var lostConflict = published.Match(Right: _ => false, Left: error => ConcurrencyConflictException.Find(error) is not null);
```
