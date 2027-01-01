---
id: development.coding-conventions
type: engineering
title: Coding conventions
status: current
read_when:
  - writing new code in any NEvo package
  - laying out a module under examples, or deciding between its domain and a handler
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

## Layout of a module

Every module under `examples` is laid out the same way, so that a reader knows where to look without searching.

```
<Module>/
  <Module>Module.cs       Add<Module>(): registration only
  <Module>Endpoints.cs    Map<Module>(): addresses only
  Authorization/          <Module>Permissions.cs, <Module>Scopes.cs, <Module>Bindings.cs
  Domain/                 aggregates and entities, ids, refusals, domain events
    Services/             a rule of several aggregates that belongs to none of them
    Policies/             a rule that varies: an interface with its variants
  UseCases/               one file for each operation: message, result, handler. What several share stands beside them
  Integration/            mappings to integration events, handlers of the events of other modules
  Contracts/              what other modules may use: integration events, and messages they may send
  Persistence/            DbContext, mapping, reading through the permission, migrations
```

1. The names are fixed. A module leaves out a folder it does not need, and never names it differently. `Services` and
   `Policies` are there only when the module has one.
2. A folder is used for one file too.
3. The namespace follows the folder.
4. `Domain`, `Contracts` and the endpoints may be projects of their own, as in Booking (`.Domain`, `.Contracts`, `.Api`).
   The part keeps its name and its contents.
5. The composition of a host stands in the host, never in a module. A permission that a host defines itself stands in an
   `Authorization/` folder of the host.
6. `Domain/` takes nothing from messaging, persistence or authorization.

What several operations share keeps the name of what it is (`RoomHolds.cs`), not of its kind (`Helpers.cs`).

**A difference that stays.** In EventSourcing the methods of the aggregate take the command, and may take the identity of
the caller: that is the convention of `NEvo.Ddd.EventSourcing` and what the example shows. Rule 6 has this one exception.

**Where it applies.** All modules under `examples`. `src` is not covered, because a namespace of a package is public API.
Moving files changes no behaviour, no address and no code, and a moved migration keeps its id. Modules written before this
rule are moved one by one, so not every example follows it yet.

- **Good:** [`Authorization/DocumentPermissions.cs`](../../examples/EventSourcing/NEvo.EventSourcingExample.Documents.Api/Authorization/DocumentPermissions.cs)
  of EventSourcing holds permissions only, in the folder and the namespace of that name.
- **Bad:** [`RefundsModule.cs`](../../examples/Concepts/NEvo.Examples.Concepts/Refunds/RefundsModule.cs) of Concepts holds
  the scope, the permission, the bindings, the registration and the endpoints. The first three belong in `Authorization/`,
  the endpoints in `RefundsEndpoints.cs`.

### Domain and handler

**The domain decides, the handler puts the steps in order.**

| | Domain: aggregate, service, policy | Application: handler of the use case |
|---|---|---|
| Decides | whether the change is allowed, and what it changes | in which order the steps run |
| Knows | the aggregates and values it is given | `DbContext`, permission, version the user saw, other modules, clock, settings |
| Does | checks the rules, changes the state, raises domain events | loads, calls the domain, saves, dispatches the events, returns the result |
| Answers | `Either<Refusal, T>` | `Either<Exception, T>`; turns a `Refusal` into the exception |

To find the place of a piece of code, ask in this order:

1. Would the rule still hold without a database, HTTP and a second module? Then it is domain.
2. Does it concern one aggregate? It stands on the aggregate. Several? A domain service. Does it vary by configuration or
   customer? A policy.
3. Is it about the order of steps, repeating, cleaning up, or asking another module? It is application: in the handler, or
   beside the use cases when several need it.

A domain service that changes several aggregates means one transaction over all of them, so it stays inside one module;
between modules use an integration event or a command. A `*Service` that loads and saves is a handler with another name.

- **Good:** in [`TransferMoney`](../../examples/Concepts/NEvo.Examples.Concepts/Patterns/TransferMoney.cs) the handler
  loads two wallets and calls the domain service
  [`MoneyTransfer`](../../examples/Concepts/NEvo.Examples.Concepts/Patterns/MoneyTransfer.cs), which asks
  `ITransferFeePolicy` for the fee.
- **Bad, as a domain service:** [`RoomHolds`](../../examples/BookingSystem/NEvo.Booking.Reservations/UseCases/RoomHolds.cs) looks
  like one and is none, because it asks Availability. It belongs in `UseCases/`, not in `Domain/Services/`.

## Reviewing .NET reference examples

For .NET reference examples and the APIs they teach, answer each applicable question yes or no with evidence. An unanswered question or a no without a written reason blocks approval. Explain exceptions by the guarantee or teaching goal they serve. Follow the [examples below](#evidence-for-the-answers).

1. Does every type exist or have a definition in the draft, with real dependency, parameter and return types, including callbacks and nested results?
2. Can a consumer reproduce a complete representative path from registration and endpoint through dispatch, handler and persistence to success and refusal? Show helper bodies and infrastructure costs.
3. Does a table show how the current NEvo pipeline and packages handle each step and exactly where they fall short?
4. Are there two viable alternatives including one with no new abstraction, with costs and reasons for the choice?
5. Can each type or helper justify its existence in one sentence independent of its caller? Compare sibling operations side by side for repeated orchestration and independently constructed keys or rules.
6. Does pre-dispatch code only read the request, leaving permission, audit, transactions and error mapping to their proper stages? Trace each check through retries. Compare the endpoint with the framework implementation for duplicated work and identify any missing public API.
7. Are dependencies explicit constructor or method parameters, with IServiceProvider confined to host composition or opening a scope?
8. Do expected failures remain Either to the endpoint without throwing, unsafe extraction, null or sentinel values?
9. Does the handler return what it produced directly, without a side channel?
10. Do outcomes requiring different responses have distinct types, with no branching on text codes?
11. Is the domain free of identifiers and versions needed solely for replay or storage?
12. Is each operation together in one file named for it, with shared rules owned once?
13. Does each test demonstrate one behaviour with visible preparation, action and verification, and was it seen to fail for the right reason?
14. Does every part of a module stand in the folder that has its name, with its namespace?
15. Does the domain hold every business rule without loading, saving or calling another module, and does the handler only put the steps in order?

### Evidence for the answers

- **1–4.** For a create operation show the actual options binding at startup, registrations, message, handler signature, result and HTTP mapping. Expand an inferred callback into its full signature and body. Compare the same scenario across options.

  | Step | Existing pipeline, no new abstraction | Alternative and cost |
  |---|---|---|
  | Write a change and audit it | Use a NEvo command endpoint, an audited handler and a transactional context. This already covers atomic success. | A separate executor must coordinate rollback and failure records. Reject it unless a concrete missing guarantee warrants it. |

- **5–6.** Follow two related writes. Mark who builds each identity, authorizes each attempt and records each outcome. Give a repeated formula one owner. Remove a wrapper that merely renames dispatch. A test of a wrapper cannot justify it.
  Use NEvo command and query endpoints. ASP.NET checks request shape. Put `[RequirePermission]` on a message with a bound scope and filter reads with `authorizer.For<T>().Query(…)`. Explain deviations such as checking a permission in a handler when only loading the resource reveals its scope.
- **7–8.** Register with `AddTransactionalDbContext` and inject the concrete context into the handler. Avoid a repository that just forwards calls. Propagate a refused operation as `Left` through composition. A missing required startup setting can fail host startup.
- **9–10.** Return the created id as the command result. Distinguish stale edits from retryable races by type so the endpoint can ask for a refresh only for the former.
- **11–12.** Keep a reservation's state transitions and business validation on its aggregate. Map internal domain events to integration events at the module boundary. Use a plain entity for simple room data. Keep client version checks in persistence and replay identity in application infrastructure. Put the message, handler and operation-specific logic together in `ConfirmReservation.cs`.
- **13.** Test an invalid transition on the aggregate and an HTTP refusal through the host. See [testing conventions](testing-strategy.md#conventions).
- **14.** Name each part of the module with its folder and namespace, against the [layout](#layout-of-a-module). "No" for
  `Refunds/` in Concepts: its files lie flat, so `ApproveRefund.cs` would stand in `UseCases/` and `RefundsDbContext.cs` in
  `Persistence/`.
- **15.** For each rule name where it is decided, and for each load, save and call who makes it
  ([domain and handler](#domain-and-handler)). "Yes" for `TransferMoney` with `MoneyTransfer`: the handler loads, the
  service decides, the transaction of the command saves.

### Limits of automation

In the module and example migrations, use type and reference checks for provider exposure in module and endpoint signatures (7), missing handler registrations and forbidden example references. Require a failing counterexample and a clean repository run for each. These checks can compare actual types, registrations and dependency edges.
Review scope ownership and hidden lookups manually. Signatures cannot establish consumer completeness or alternative costs (1–4), purpose or execution order (5–6), failure and result semantics (8–10), business ownership or slice cohesion (11–12), or the behaviour a test protects and its observed failure (13).
Types and references can check part of the layout: that permissions, scopes and bindings are in an `*.Authorization`
namespace (14), and that the domain references nothing of messaging, persistence or authorization and calls no other module
through them (15). Whether the other parts stand where their name says, and whether a rule is in the domain or in a handler,
is reviewed. Text searches and size thresholds misclassify legitimate exceptions.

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
