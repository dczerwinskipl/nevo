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
  - development.iam-frontend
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
  NEvo.EntityFramework.Tests   Local transactions, shared connections, migrations and entity versions (SQLite and SQL Server)
  NEvo.Messaging.EntityFramework.Tests  Inbox, outbox and transactional dispatch scenarios
  NEvo.Messaging.Authorization.Tests    Permission checks and middleware stage ordering
  NEvo.Ddd.Tests               Aggregate base class, typed ids, refusals, no references
  NEvo.Messaging.Ddd.Tests     Domain event dispatch and failures, mappings and mappers, start-up rules, in-process message
  NEvo.Ddd.EntityFramework.Tests  Check for forgotten events (SQLite and SQL Server), typed ids
  NEvo.Ddd.EventSourcing.Tests Aggregate reconstruction, event folding
  NEvo.Orchestrating.Tests     Step execution, compensation on failure
  NEvo.Web.Authorization.Tests HTTP identity and endpoint permission policies
  NEvo.Messaging.Web.Tests     HTTP messaging endpoints
  NEvo.Authorization.Tests     Permission model, grant algebra, query filtering, package boundaries
  NEvo.Authorization.EntityFramework.Tests  Scoped queries against a relational database
  NEvo.Transactions.Tests / NEvo.Transactions.Independence.Tests  Transaction engine, without Messaging too
  NEvo.Audit.Tests / NEvo.Audit.EntityFramework.Tests / NEvo.Audit.Independence.Tests  Audit mechanism
  NEvo.Messaging.Audit.Tests   Audit of commands dispatched through the pipeline
  NEvo.Iam.Tests               IAM management, persistence boundary, bootstrap, role concurrency
  NEvo.Iam.Web.Tests           IAM HTTP endpoints
  NEvo.Iam.Identity.Tests      Sign-in, MFA, OpenIddict flows, revocation
  NEvo.Iam.AdminUi.Tests       How the compiled admin console is served; not in NEvo.sln, needs `npm run build` in web/iam
  NEvo.Booking.Tests           The booking system: rules of the domain models; the example identity host:
                               own profile, password mail, sign-in on SQL Server; the monolith
                               and the split services: the same scenarios over HTTP, started from the real launch
                               profiles in embedded-iam, local-roles and claims-roles; module references,
                               /dispatch, a stopped service, migrations and overlaps on SQL Server
  NEvo.EventSourcingExample.Tests  The event-sourcing example (Documents.Api): approval in both authorization modes
  NEvo.Examples.Concepts.Tests  The concept examples under examples/Concepts that the usage guides link to
```

The front end in `web/iam` has its own tests, run with `npm test`; see [IAM front end](iam-frontend.md#tests).

`NEvo.Authorization.TestExecutor` under `tests/` is a helper project, not a test suite.

All demonstration code lives under `examples/`. Show a capability in an application first (`BookingSystem`,
`EventSourcing`, `IamConsole`). Add to `examples/Concepts/NEvo.Examples.Concepts` only an independent concept that no
application shows naturally, and test it in `tests/NEvo.Examples.Concepts.Tests`. An integration event contract of an example takes no type
of the domain.

The examples have architecture checks by types and project files: no example takes a file or a project of another one
(`ExampleArchitectureTests` in `NEvo.Examples.Concepts.Tests`), handlers are registered, module signatures take no
`IServiceProvider`, permissions, scopes and bindings stand in `Authorization/` and `Domain/` takes nothing of messaging,
persistence or authorization: of the example it knows only its own `Domain/`, and the aggregate of EventSourcing also the
command and the identity of the caller. Each example is checked in its test project; the host of the IAM console in
`NEvo.Iam.AdminUi.Tests`.

## Relational coverage and limits

Run `dotnet test` without Docker. The SQLite `TransactionScenarioTests` exercise
real dispatch and handlers. Verify durable rows in a fresh scope after success
and failure. The suite includes nested reads, shared rollback after swallowed
checkpoint and handler inbox errors, and isolated event handlers. Outbox
storage tests do not establish end-to-end external delivery or HTTP behavior.

### SQL Server tests

SQLite serializes writers, so it cannot show races between concurrent transactions. `NEvo.Iam.Tests` runs those on SQL
Server, and `NEvo.Iam.Identity.Tests` runs protocol flows, revocation, pruning and two uses of one MFA enrollment code at once
(`MfaRecoveryTests`, H11) there too. `ExampleHostTests` in `NEvo.Booking.Tests` signs in at the example identity host with
its own SQL Server composition. `NEvo.Messaging.EntityFramework.Tests` runs there the outbox: the order of publishing and the
upgrade of the table (`OutboxTableTests`), leases taken at the same time (`OutboxDeliveryStoreTests`), the worker
(`OutboxDeliveryWorkerTests`), delivery over REST (`OutboxOverRestTests`) and isolated event handlers. All have the trait `Category=SqlServer` and a new database per test, dropped afterwards. The races include role concurrency, startup synchronization and the system-role upgrade
(`SystemRoleUpgradeSqlServerTests`). `NEvo.Ddd.EntityFramework.Tests` runs the check for forgotten events there too, and `NEvo.EntityFramework.Tests` runs
concurrent entity-version writes and retries (`EntityVersionsSqlServerTests`):

```bash
dotnet test tests/NEvo.Iam.Tests --filter Category=SqlServer
dotnet test tests/NEvo.Iam.Identity.Tests --filter Category=SqlServer
dotnet test tests/NEvo.Booking.Tests --filter Category=SqlServer      # ExampleHostTests, MonolithSqlServer*Tests, ServicesSqlServerTests
dotnet test tests/NEvo.EntityFramework.Tests --filter Category=SqlServer
dotnet test tests/NEvo.Messaging.EntityFramework.Tests --filter Category=SqlServer
dotnet test tests/NEvo.Ddd.EntityFramework.Tests --filter Category=SqlServer
```

EF Core's `ManyServiceProvidersCreatedWarning` is an error after more than twenty internal service providers in one process,
so a test process that starts many hosts ignores it in each of them, `ExampleHostTests` included. IAM accepts context options
only from `IamBuilder.UseDbContext`, so a test cannot add this setting to a host that `Program.cs` composes.
`ExampleHostTests` therefore composes the identity host itself, through `AddExampleIdentity` and the host's own SQL Server
settings, and does not run `Program.cs`. The booking monolith is composed by `Program.cs` in its tests, so its `IamDatabase`
has a place for the extra options of a test (`Additionally`).

The server is the one named by `NEVO_TEST_SQLSERVER` (a connection string of a server that may create databases),
otherwise LocalDB when it is installed. With neither, the tests are reported as skipped with the reason, and a skipped
test verifies nothing. When the variable is set, an unreachable server fails them. CI sets it, with a SQL Server service
container in `.github/workflows/dotnet.yml`, so they run on every pull request. `SqlServerDatabase` is reusable by tests
that need several hosts on one database (role concurrency, and IAM hosts starting together). Operations are ordered by
signals, never by delays: a `SaveChangesInterceptor` barrier holds every host at the first save of a kind until all have read
the old state.

`MonolithSqlServerTests` in `NEvo.Booking.Tests` runs what the booking monolith cannot show on SQLite: the migrations of
its contexts and two changes of one room that overlap. `MonolithSqlServerClaimTests` adds simultaneous holds, confirmations
and maintenance on one room in Availability. `MonolithSqlServerReservationTests` and `ServicesSqlServerTests` run a second
operation on a reservation while its confirmation is slow. The same two classes of the reservation tests also reserve one room
twice at once. In half of the rounds both wait at their save of the room until both have
read it. The other tests of the monolith start the same host on SQLite, where
the tables are created from the models, context by context. The scenario tests (`Scenarios/`) know the system only through HTTP
addresses, users, the audit log, a clock that the test moves and saves that it fails or holds back, so the monolith
(`Monolith/`) and the split services (`Services/`, once in `local-roles` and once in `claims-roles`) run them unchanged. The
monolith's users get their roles through IAM; their tokens are signed with a key of the test in the place of the identity
host's. `EmbeddedIamTests` and `EmbeddedIamProductionTests` use the tokens of the identity host itself. The services listen on real ports, call each other over REST and take their tokens from the identity host in the test process; a step that
waits for an event polls for a short time. `ModuleReferenceTests` reads the project files and checks that no module project
reaches a host or a transport package, and that a service hosts one module.

Many hosts run in these tests, so `NEvo.Booking.Tests` runs at most four collections at once (`xunit.runner.json`) and starts
with a larger thread pool (`ThreadPoolMinThreads`): SQLite calls block threads, and a pool that grows too slowly makes calls
miss the time limits between services. A token can still take more than the two seconds a service allows on a loaded machine,
so the test hosts give tokens and calls 30 seconds; a test of a limit turns the service's own on (`ProductTokenLimit` and
`ProductCallLimits` of `ServiceSettings`).

What a failure does is tested per setup, in `MonolithFailureTests` and `ServicesFailureTests`, and what a message that arrives
twice does in `ServicesRepeatedMessageTests`, which counts the rows of the inbox. A `DispatchProbe` makes a module fail after
another one has done its work; a crash is that failure with the cleanup skipped. Between services, a handler in the HTTP client
loses an answer only after the receiver has handled the message.

See [Behaviors not verified by SQLite](../../tests/NEvo.EntityFramework.Tests/README.md#behaviors-not-verified-by-sqlite).
`OutboxOverRestTests.ADeadlockInAnEventHandler_DefersTheEventOnlyWithARule_OnSqlServer` makes an event handler the victim of a
real deadlock (error 1205), with and without a rule of `TreatAsTransient`.

Outside the SQL Server tests above, locking and RCSI inside the shared transaction of a message, a transaction retry after a
deadlock and retries of the real provider execution strategy need separate integration tests.

## Required tests per subsystem

Which tests to run — or add, per "Characterization tests" below — when changing each
subsystem documented under `docs/development/`:

| Subsystem | Existing coverage | Notes |
|---|---|---|
| Messaging pipeline / dispatch | `NEvo.Core.Tests`, `NEvo.Messaging.Tests`, `NEvo.Messaging.EntityFramework.Tests` | Check stage order, context isolation, event fan-out and nested dispatch. |
| CQRS command/query dispatch | `NEvo.Messaging.Cqrs.Tests` | Cover adapters, strategy selection, registration, cancellation and transaction defaults. |
| Authorization | `NEvo.Authorization.Tests`, `NEvo.Authorization.EntityFramework.Tests`, `NEvo.Messaging.Authorization.Tests`, `NEvo.Web.Authorization.Tests` | Cover grants and scopes, query filtering, message checks, stage ordering and HTTP identity. `PackageBoundaryTests` in `NEvo.Authorization.Tests` guards which packages reference what. |
| Audit | `NEvo.Audit.Tests`, `NEvo.Audit.EntityFramework.Tests`, `NEvo.Audit.Independence.Tests`, `NEvo.Messaging.Audit.Tests` | Verify success and failure records, admission of writes and rollback. |
| IAM | `NEvo.Iam.Tests`, `NEvo.Iam.Web.Tests`, `NEvo.Iam.Identity.Tests`, `NEvo.Booking.Tests` | Verify durable state from a fresh scope; run the SQL Server tests for concurrency changes. |
| IAM login pages and admin console (`web/iam`) | `npm test` in `web/iam`, `NEvo.Iam.AdminUi.Tests` | Rules, saves and refusals, allowed dependencies between features; see [IAM front end](iam-frontend.md#tests). |
| Booking screens (`examples/BookingSystem/NEvo.Booking.Ui`) | [Front-end checks](booking-frontend.md#commands) including `npm test` | Check feature dependencies, panel navigation, retries and expired holds. Use the [running example](../usage/example-app-walkthrough.md#try-the-screens) for real sign-in, service failures and browser Back on desktop and phone. The .NET suite does not exercise the screens. |
| Domain events and aggregates | `NEvo.Ddd.Tests`, `NEvo.Messaging.Ddd.Tests`, `NEvo.Ddd.EntityFramework.Tests` | Verify order, failures and rollback, mappings, start-up refusals and the check before the commit; run the SQL Server tests for changes of the check. A change of the in-process message also needs `NEvo.Messaging.Tests`. |
| Inbox/outbox | `NEvo.Messaging.EntityFramework.Tests` | Verify duplicate handling, header round trips and atomicity with business writes; run the SQL Server tests for changes of the outbox. |
| Persistence / transactions | `NEvo.EntityFramework.Tests`, `NEvo.Messaging.Tests`, `NEvo.Messaging.EntityFramework.Tests` | Check enlistment, checkpoints, visibility, rollback, cancellation, retry and commit outcomes. |
| Orchestration (`docs/development/orchestration.md`) | `tests/NEvo.Orchestrating.Tests` (full-success and fail-then-compensate scenarios) | No test project for `NEvo.Orchestrating.EntityFramework` (which currently has no real implementation to test — see that doc's "Persistence"). |
| Event sourcing (`docs/development/event-sourcing.md`) | `tests/NEvo.Ddd.EventSourcing.Tests` (aggregate reconstruction, event folding) | Experimental — protect with characterization tests before any change, per that doc's own guidance. |

## Conventions

- Test class names: `<SubjectClass>Tests`
- Test method names have three parts, `UnitOfWork_StateUnderTest_ExpectedBehavior`: what is called, in which situation and
  what happens, for example `Dispatch_HandlerDispatchesTheSameAggregate_ReturnsAtOnceAndTheOuterDispatchHandles`. They
  describe behavior, not implementation
- The phases Arrange, Act and Assert (or Given, When, Then) are visible in every test: separate them by blank lines or
  comments, so that a reader sees where the setup ends and what is called
- The naming and phase rules apply to new tests, to the tests of the examples (`NEvo.Booking.Tests`,
  `NEvo.EventSourcingExample.Tests`, `NEvo.Examples.Concepts.Tests`) and to the tests of the DDD packages; older tests of
  other projects follow them when somebody works on them
- Use `FluentAssertions` for all assertions
- Use `Either<Exception, T>` assertion extensions from `FluentAssertions.LanguageExt`
  when testing pipeline results

## Characterization tests

For examples, preserve scenarios and guarantees when rewriting tests. Name each test for what runs, when and the expected outcome.
Exercise one behaviour through the host API or test a domain rule directly. Observe a failure for the intended reason
with a controlled fault, then verify the passing case. An integration test may inspect stored state when persistence,
security, audit or recovery is itself the guarantee. See the [example review questions](coding-conventions.md#reviewing-net-reference-examples).

Before modifying any subsystem, add characterization tests that capture current behavior.
This is especially important for the messaging pipeline, inbox/outbox, and persistence layer.
Do not change behavior and write tests simultaneously.
