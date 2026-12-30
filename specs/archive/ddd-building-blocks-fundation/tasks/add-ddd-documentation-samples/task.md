# Add compiled DDD pattern samples to NEvo.Documentation.Samples

## Goal

Add independent, compiled, and unit-tested examples of the evaluated DDD patterns (domain service, domain policy, factory, specification, value object, and minimal state-based aggregate/mapper/typed-id usage) to `samples/NEvo.Documentation.Samples` and `tests/NEvo.Documentation.Samples.Tests` so the DDD usage guide links to verified, real code (R4, R23, D9, AC12, AC13).

## Scope

### Owns
- `samples/NEvo.Documentation.Samples/`:
  - Reference `NEvo.Ddd` (and `NEvo.Messaging.Ddd` / `NEvo.Ddd.EntityFramework` as needed by the sample).
  - Add clean, concise, independent sample types (not depending on Booking) demonstrating each pattern that gets an "application code" verdict under R4 / R23:
    - **Value object** (plain C# `readonly record struct` / `sealed record` with invariant factory returning `Either<Refusal, T>`).
    - **Domain service** (plain stateless class/function coordinating rules across two aggregates or domain concepts, no framework base class or marker interface).
    - **Domain policy** (plain interface/strategy or pure rule object encapsulating variable business rules, no framework base class).
    - **Factory** (static factory method or dedicated factory class constructing a valid aggregate/entity with invariants).
    - **Specification** (plain predicate/expression helper in application code, no framework base class — matching non-goal & R23).
    - **Repository** (short example showing how an application uses `DbContext` + `IAuthorizer` directly or a thin module-local query/load extension without bypassing authorization).
    - Minimal state-based aggregate + `IIntegrationEventMapper` snippet illustrating single vs split dispatch grouping (R24) if helpful alongside Booking links.
- `tests/NEvo.Documentation.Samples.Tests/`:
  - Add unit tests verifying every new DDD sample behaves as documented.

### Out of scope
- Adding framework base classes or marker interfaces for these patterns (R23, D9).
- Writing the prose guide (`write-ddd-usage-guides-and-walkthroughs`).

## Requirements & Contracts

1. **No framework ceremony (R23, D9)**: domain services, policies, factories, specifications, and value objects use plain C# features (`record`, `readonly record struct`, `Either<Refusal, T>`, static factories, expressions) with zero unnecessary abstractions.
2. **Test naming standard (R8, AC13)**: all new tests in `tests/NEvo.Documentation.Samples.Tests` follow `UnitOfWork_StateUnderTest_ExpectedBehavior` with visible Arrange-Act-Assert phases.

## Testing & Verification

### Verification commands
```bash
dotnet build
dotnet test tests/NEvo.Documentation.Samples.Tests
```
