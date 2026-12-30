---
id: development.coding-conventions
type: engineering
title: Coding conventions
status: current
read_when:
  - writing new code in any NEvo package
  - reviewing a pull request
  - deciding how to signal a failure
summary: >
  Standing rules a contributor follows regardless of what they're building: the
  Either<Exception, T> error convention, dependency-direction, DI registration shape,
  and constructor null-checking. Cross-links the extension workflow rather than
  duplicating it.
related:
  - development.testing
---

# Coding conventions

This document covers **standing rules** — patterns you follow no matter what you're
building. For the step-by-step process of adding a new transport or persistence
mechanism to NEvo itself, see [Transport development](transport-development.md) and
[Persistence development](persistence-development.md); for writing a handler or event
type as a consumer, see `docs/usage/commands.md` and `docs/usage/events.md` — this page
doesn't repeat that content.

## The `Either<Exception, T>` convention

Every fallible operation across the messaging pipeline returns `LanguageExt.Either
<Exception, T>` rather than throwing — this is deliberate and repository-wide, not
incidental (see [`docs/development/architecture-overview.md`](architecture-overview.md) §
"Design philosophy" and [`NEvo.Core`](../reference/packages/NEvo.Core.md) § "The
`Either<Exception, T>` convention" for the supporting helpers:
`EitherExtensions.Do`, `UnitExt.DefaultEitherTask`).

Concretely:

- A handler, middleware, dispatch strategy, or repository method that can fail returns
  `Task<Either<Exception, T>>` (or the synchronous/`EitherAsync` equivalent), not a
  thrown exception and not a nullable/default value.
- Reserve actual `throw` for programmer-error preconditions checked at the boundary of
  a method — `NEvo.Core`'s `Check.Null`/`Check.NullOrEmpty`/`Check.Default` are the
  established way to do this (see below), not a case for `Either`.
- Don't mix the two: a method whose contract is "returns `Either`" should not also
  throw for a *runtime* failure (a failed HTTP call, a validation failure, a database
  error) — wrap it as `Left`, following the pattern in, e.g.,
  `HttpClientServiceBase.SendAsync` (catches and wraps) or
  `RestClientServiceBase`'s `GetAsync`/`PostAsync` (same).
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

## Constructor null-checking

Guard constructor-injected dependencies with `NEvo.Core`'s `Check.Null(value)` — it
throws `ArgumentNullException` naming the parameter automatically via
`[CallerArgumentExpression]`, so you don't pass the parameter name by hand:

```csharp
private readonly IMyDependency _dependency = Check.Null(dependency);
```

This is the established pattern throughout the codebase (seen in, among others,
`OrchestrationRunner`, `OrchestrationManager` and `PersistentStepExecutor`) — prefer it
over a hand-rolled `?? throw new ArgumentNullException(...)`.

## Dependency direction between packages

Dependencies between NEvo packages flow **downward only** — see
[Package boundaries](package-boundaries.md) (`development.
package-boundaries`) for the full rule set and current dependency graph; this document
doesn't restate it. If you're adding a new package or a new cross-package reference,
read that document first — package-boundary changes are an architectural decision
requiring owner approval (see `.nevo/agent-instructions.md`).

## DI registration shape

Every package that registers services follows the same shape, established across
`NEvo.Messaging` (`AddMessages`), `NEvo.Messaging.Cqrs` (`AddCommands`),
`NEvo.Messaging.Web` (`AddRestMessageDispatcher`), `NEvo.Authorization`
(`AddNevoAuthorization`), `NEvo.EntityFramework` (`AddMigrationWorker`), and others:

- A `static class ServiceCollectionExtensions` in the `Microsoft.Extensions.
  DependencyInjection` namespace (**not** the package's own namespace) — so a consumer
  never needs an extra `using` to find `AddXxx()`.
- An `AddXxx(this IServiceCollection services)` extension method as the entry point.
- Default registrations use `TryAddScoped`/`TryAddSingleton` (not the plain
  `Add*` methods) so a consumer can override any default by registering their own
  implementation first — this is load-bearing, not stylistic: several packages'
  documented "how to override the default" instructions rely on it (e.g.
  [`NEvo.Ddd.EventSourcing`](../reference/packages/NEvo.Ddd.EventSourcing.md)'s `IEventStreamStore`).

Not every package follows this consistently — see each package's own doc for gaps.
Follow the shape above for anything new regardless.

## Message, command, and event types

Commands and events are `record` types — see
[`NEvo.Messaging.Cqrs`](../reference/packages/NEvo.Messaging.Cqrs.md)'s `Command` and
`NEvo.Messaging`'s `Event` (`NEvo.Messaging.Events` namespace). Prefer a `record`
over a `class` for any new message type, consistent with every existing one in the
codebase.
