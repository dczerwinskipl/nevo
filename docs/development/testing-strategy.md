---
id: development.testing
type: engineering
title: Testing strategy
status: current
read_when:
  - writing tests
  - choosing a test approach
  - adding a test project
  - changing a subsystem and figuring out what to run
summary: >
  Test stack, project structure, coverage expectations, conventions, and which tests
  are required when changing each documented subsystem. Includes relational scenario tests and SQLite limits.
related:
  - development.local-setup
  - development.contributing
---

# Testing strategy

## Stack

| Tool | Role |
|---|---|
| xUnit | Test framework |
| FluentAssertions | Assertions |
| FluentAssertions.LanguageExt | LanguageExt Either/Option assertions |
| Moq | Mocking |
| coverlet | Code coverage collection |

## Test projects

```
tests/
  NEvo.Core.Tests              Middleware ordering, guard clauses, functional extensions
  NEvo.Messaging.Tests         Message processing pipeline mechanics
  NEvo.Messaging.Cqrs.Tests    Command/Query adapter, factory, strategy, dispatcher, and registration behavior
  NEvo.EntityFramework.Tests   Local transactions, shared connections and migrations
  NEvo.Messaging.EntityFramework.Tests  Inbox, outbox and transactional dispatch scenarios
  NEvo.Messaging.Authorization.Tests    Permission checks and middleware stage ordering
  NEvo.Ddd.EventSourcing.Tests Aggregate reconstruction, event folding
  NEvo.Orchestrating.Tests     Step execution, compensation on failure
  NEvo.Web.Authorization.Tests Claims-based auth middleware
```

## Relational coverage and limits

Run `dotnet test` without Docker. The SQLite `TransactionScenarioTests` exercise
real dispatch and handlers. Verify durable rows in a fresh scope after success
and failure. The suite includes nested reads, shared rollback after swallowed
checkpoint and handler inbox errors, and isolated event handlers. Outbox
storage tests do not establish end-to-end external delivery or HTTP behavior.

### SQL Server tests

SQLite serializes writers, so it cannot show races between concurrent transactions. `NEvo.Iam.Tests` runs those on SQL
Server, and `NEvo.Iam.Identity.Tests` runs protocol flows, revocation, pruning and two uses of one MFA enrollment code at once
(`MfaRecoveryTests`, H11) there too, with the trait `Category=SqlServer`, a new database per test, dropped afterwards:

```bash
dotnet test tests/NEvo.Iam.Tests --filter Category=SqlServer
dotnet test tests/NEvo.Iam.Identity.Tests --filter Category=SqlServer
```

The server is the one named by `NEVO_TEST_SQLSERVER` (a connection string of a server that may create databases),
otherwise LocalDB when it is installed. With neither, the tests are reported as skipped with the reason, and a skipped
test verifies nothing. When the variable is set, an unreachable server fails them. CI sets it, with a SQL Server service
container in `.github/workflows/dotnet.yml`, so they run on every pull request. `SqlServerDatabase` is reusable by tests
that need several hosts on one database (role concurrency, and IAM hosts starting together). Operations are ordered by
signals, never by delays: a `SaveChangesInterceptor` barrier holds every host at the first save of a kind until all have read
the old state.

See [Behaviors not verified by SQLite](../../tests/NEvo.EntityFramework.Tests/README.md#behaviors-not-verified-by-sqlite).
Outside IAM role concurrency and startup synchronization (above), SQL Server locking and RCSI, deadlock victim error
1205, identity-generated outbox order, schema enforcement and real provider
execution strategy retries need separate integration tests.

## Required tests per subsystem

Which tests to run — or add, per "Characterization tests" below — when changing each
subsystem documented under `docs/development/`:

| Subsystem | Existing coverage | Notes |
|---|---|---|
| Messaging pipeline / dispatch | `NEvo.Core.Tests`, `NEvo.Messaging.Tests`, `NEvo.Messaging.EntityFramework.Tests` | Check stage order, context isolation, event fan-out and nested dispatch. |
| CQRS command/query dispatch | `NEvo.Messaging.Cqrs.Tests` | Cover adapters, strategy selection, registration, cancellation and transaction defaults. |
| Authorization | `NEvo.Web.Authorization.Tests`, `NEvo.Messaging.Authorization.Tests` | Cover claims, permission checks and stage ordering. |
| Inbox/outbox | `NEvo.Messaging.EntityFramework.Tests` | Verify duplicate handling, header round trips and atomicity with business writes. |
| Persistence / transactions | `NEvo.EntityFramework.Tests`, `NEvo.Messaging.Tests`, `NEvo.Messaging.EntityFramework.Tests` | Check enlistment, checkpoints, visibility, rollback, cancellation, retry and commit outcomes. |
| Orchestration (`docs/development/orchestration.md`) | `tests/NEvo.Orchestrating.Tests` (full-success and fail-then-compensate scenarios) | No test project for `NEvo.Orchestrating.EntityFramework` (which currently has no real implementation to test — see that doc's "Persistence"). |
| Event sourcing (`docs/development/event-sourcing.md`) | `tests/NEvo.Ddd.EventSourcing.Tests` (aggregate reconstruction, event folding) | Experimental — protect with characterization tests before any change, per that doc's own guidance. |

## Conventions

- Test class names: `<SubjectClass>Tests`
- Test method names: describe the behavior, not the implementation — e.g.,
  `ExecutesMiddlewaresInCorrectOrder`, not `Test_Run_Order`
- Arrange/Act/Assert structure (no explicit comments needed)
- Use `FluentAssertions` for all assertions
- Use `Either<Exception, T>` assertion extensions from `FluentAssertions.LanguageExt`
  when testing pipeline results

## Characterization tests

Before modifying any subsystem, add characterization tests that capture current behavior.
This is especially important for the messaging pipeline, inbox/outbox, and persistence layer.
Do not change behavior and write tests simultaneously.
