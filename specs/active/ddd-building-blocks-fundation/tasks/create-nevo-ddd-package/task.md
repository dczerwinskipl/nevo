# Create NEvo.Ddd package and move shared aggregate contracts

## Goal

Create the zero-dependency `NEvo.Ddd` package containing the core domain modeling primitives, and move `IAggregateRoot<TId>` (and replace `IProjectable<TId>` with `IEntity<TId>`) from `NEvo.Ddd.EventSourcing` into `NEvo.Ddd` as a pure move with no event-sourcing behavior changes yet (R1, R2, R9, R18, D2, D14, D24, D26, D29).

## Scope

### Owns
- `src/NEvo.Ddd/NEvo.Ddd.csproj` (new; added to `NEvo.sln`)
- `src/NEvo.Ddd/`:
  - `IDomainEvent.cs`
  - `IEntity.cs` (`IEntity<TId> where TId : notnull`)
  - `IAggregateRoot.cs` (`IAggregateRoot<TId> : IEntity<TId> where TId : notnull`)
  - `IDomainEventSource.cs` (`DomainEvents`, `TakeDomainEvents()`)
  - `AggregateRoot.cs` (`AggregateRoot<TId> : IAggregateRoot<TId>, IDomainEventSource`, parameterless + `(TId id)` protected constructors, `[NotMapped]` from `System.ComponentModel.DataAnnotations.Schema` on `DomainEvents`, explicit interface implementation of `TakeDomainEvents()`, protected `Raise(IDomainEvent)`)
  - `ITypedId.cs` (`ITypedId<TSelf, TValue> : IFormattable` with default `IFormattable.ToString` delegating to `Value` and `static abstract TSelf From(TValue value)`)
  - `Refusal.cs` (`public sealed record Refusal(string Code, string Message);`)
  - `DomainEventConfigurationException.cs` (`public sealed class DomainEventConfigurationException(string message) : InvalidOperationException(message);` — D29/F20)
  - Internal marker interface for check registration (D18), exposed via `InternalsVisibleTo` to `NEvo.Messaging.Ddd`, `NEvo.Ddd.EntityFramework`, and `NEvo.Ddd.Tests`.
- `src/NEvo.Ddd.EventSourcing/`:
  - Add `ProjectReference` to `NEvo.Ddd`.
  - Remove `IAggregateRoot.cs` and `IProjectable.cs` (D14).
  - Update imports/references to use `NEvo.Ddd.IAggregateRoot<TId>` and `NEvo.Ddd.IEntity<TId>`.
  - **Do not** change event-sourcing event types, publishing, or executor behavior in this Task (that happens in `migrate-event-sourcing-to-ddd`).
- `examples/EventSourcing/`, `tests/NEvo.Ddd.EventSourcing.Tests/`, `tests/NEvo.EventSourcingExample.Tests/`: update `using NEvo.Ddd;` only where required to compile after the move.
- `tests/NEvo.Ddd.Tests/` (new; added to `NEvo.sln`).

### Out of scope
- Messaging/dispatcher integration (`NEvo.Messaging.Ddd`).
- EF Core integration (`NEvo.Ddd.EntityFramework`).
- Event sourcing behavior migration (`migrate-event-sourcing-to-ddd`).
- Base classes or marker interfaces for entities, value objects, domain services, policies, factories, repositories, or specifications (R23, D9).

## Requirements & Contracts

1. **Zero dependencies (D24, R18)**: `NEvo.Ddd.csproj` must have **no** `ProjectReference`, **no** `PackageReference` (not even `LanguageExt.Core`), and **no** `FrameworkReference`.
2. **`AggregateRoot<TId>`**:
   - Preserves raised events in exact raise order.
   - Rejects null domain events (`ArgumentNullException`).
   - `TakeDomainEvents()` is implemented explicitly on `IDomainEventSource`, returns a snapshot of waiting events in order, and clears the internal list so subsequent calls return empty.
   - `[NotMapped]` on `DomainEvents` uses `System.ComponentModel.DataAnnotations.Schema` from the .NET BCL.
3. **`ITypedId<TSelf, TValue>` (D26, AC17)**:
   - Default `IFormattable.ToString(string?, IFormatProvider?)` returns the plain string representation of `Value` (so string interpolation `$"..."`, audit `ChangeCapture`, and outbox `OrderKey` format the plain value).
   - Document in XML comments that concrete `readonly record struct` implementations should override `ToString() => Value.ToString()!` and that `ITypedId` does not implement `IComparable` (sort in-memory collections by `.Value` — F22).
4. **`DomainEventConfigurationException` (D29/F20)**: lives in `NEvo.Ddd` so both `NEvo.Messaging.Ddd` and `NEvo.Ddd.EntityFramework` throw the same public exception type without referencing each other.

## Testing & Verification

- In `tests/NEvo.Ddd.Tests/`, follow R8 / AC13 (`UnitOfWork_StateUnderTest_ExpectedBehavior`, visible Arrange-Act-Assert phases) and include an automated reflection test asserting all `[Fact]`/`[Theory]` names in `NEvo.Ddd.Tests` follow the three-part naming rule.
- Cover:
  - `AggregateRoot<TId>`: raise order, `DomainEvents` snapshot/read-only view, explicit `TakeDomainEvents` clearing, null event guard, parameterless + id constructors.
  - `ITypedId<TSelf, TValue>`: `From`, `Value`, equality, `IFormattable.ToString` formatting (including interpolation `$"maintenance:{id}"` and `IFormattable` direct call).
  - `Refusal`: value equality, code and message properties.
  - `DomainEventConfigurationException`: inherits `InvalidOperationException`, preserves message.
  - Package boundary test verifying `src/NEvo.Ddd/NEvo.Ddd.csproj` has zero project, package, and framework references (AC1, R18).
- Confirm all existing `NEvo.Ddd.EventSourcing.Tests` and `NEvo.EventSourcingExample.Tests` continue passing unchanged in behavior.

### Verification commands
Run each test project separately (`dotnet test` accepts a single project per invocation):
```bash
dotnet build
dotnet test tests/NEvo.Ddd.Tests
dotnet test tests/NEvo.Ddd.EventSourcing.Tests
dotnet test tests/NEvo.EventSourcingExample.Tests
dotnet test tests/NEvo.Authorization.Tests
```
