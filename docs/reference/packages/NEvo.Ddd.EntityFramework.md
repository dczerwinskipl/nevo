---
id: packages.nevo-ddd-entityframework
type: reference
title: NEvo.Ddd.EntityFramework
status: current
dependencies:
  - NEvo.Ddd
  - NEvo.EntityFramework
summary: >
  EF Core support for NEvo.Ddd: a check that fails a transaction when an aggregate still has
  domain events, and a model convention that stores typed ids as their plain values.
read_when:
  - storing aggregates or typed ids with EF Core
  - inspecting the check for undispatched domain events
---

# NEvo.Ddd.EntityFramework

## Purpose

Find forgotten domain events before they are lost: before a NEvo transaction commits, no aggregate it saved, and none a
checked context of it tracks, may still have events. It also maps typed ids to columns.

## Responsibilities

- The [`ITransactionValidator`](NEvo.Transactions.md#validators-before-a-commit) for aggregates stored with EF Core.
- Noting the aggregates a context saves: a deleted one leaves the change tracker at that moment.
- Start-up validation of the contexts the check would not see.
- The typed id convention.

## When to use

When a `DbContext` stores aggregates that collect domain events, or entities with typed ids.

## When not to use

For aggregates in another store, write your own check and register it with
[`AddCustomDomainEventCheck`](NEvo.Messaging.Ddd.md#a-check-of-your-own). Event-sourced aggregates need no check.

## Dependencies

`NEvo.Ddd` and `NEvo.EntityFramework` (`src/NEvo.Ddd.EntityFramework/NEvo.Ddd.EntityFramework.csproj`). It references no
messaging package.

## Public surface

```csharp
// Microsoft.Extensions.DependencyInjection
public static IServiceCollection AddDomainEventCheck<TDbContext>(this IServiceCollection services)
    where TDbContext : DbContext;

// Microsoft.EntityFrameworkCore
public static ModelConfigurationBuilder ConvertTypedIds(this ModelConfigurationBuilder builder, Assembly assembly);
```

The check fails with `UndispatchedDomainEventsException`, and the start-up validation with
`DomainEventConfigurationException`. Both types are in [`NEvo.Ddd`](NEvo.Ddd.md), not in this package.

`ConvertTypedIds` stores every [`ITypedId<TSelf, TValue>`](NEvo.Ddd.md#public-surface) of the assembly as its plain value, so
the column is the one a property of `TValue` would have:

```csharp
protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    => configurationBuilder.ConvertTypedIds(typeof(OrderId).Assembly);
```

Compare typed ids in a query as a whole; `id.Value` inside a `Where` fails at run time.

## Configuration

```csharp
services.AddTransactionalDbContext<ShopDbContext>(/* … */);
services.AddDomainEventCheck<ShopDbContext>();
```

Call `AddDomainEventCheck` for **every** context that stores aggregates that collect events. Calling it again does nothing. A
Generic Host does not start when a context has the check but takes part in no NEvo transaction, or when a context in NEvo
transactions stores such aggregates without the check. This package finds such a context once at least one context has the
check. A host with `AddDomainEvents()` finds it also when no context has one and only
[a check of your own](NEvo.Messaging.Ddd.md#a-check-of-your-own) is registered, unless it sets
`RequireUndispatchedEventCheck = false`.

The check runs after open changes are saved and only asks: it changes no data. When the transaction rolls back, the waiting
events of the noted and tracked aggregates are discarded, because their changes never happened.

## Limitations

The check does not see:

- an aggregate that no checked context tracks or has saved, for example one loaded with `AsNoTracking`,
- work outside a NEvo transaction, or a transaction opened directly on the EF coordinator,
- pooled `DbContext` types, which are not supported.

## Related packages

- [`NEvo.Ddd`](NEvo.Ddd.md), [`NEvo.EntityFramework`](NEvo.EntityFramework.md): the two dependencies.
- [`NEvo.Messaging.Ddd`](NEvo.Messaging.Ddd.md): dispatches the events; it looks for a registered check.

## Examples and tests

- `tests/NEvo.Ddd.EntityFramework.Tests`: the check on SQLite and SQL Server, start-up validation and typed ids.
- `examples/BookingSystem`: the contexts of Reservations and Availability.
