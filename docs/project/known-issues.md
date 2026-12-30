---
id: project.known-issues
type: reference
title: Known issues
status: current
summary: >
  Central, scannable list of confirmed defects and gaps across NEvo packages.
read_when:
  - checking known defects, gaps, and limitations across NEvo packages
---

# Known issues

Each entry: affected feature, current behavior, practical consequence, intended
behavior (if known), severity/usage recommendation, source location, and related
spec/task where applicable. This is a documentation-accuracy list, not a
code-fix backlog.

## The default event store is not durable

- **Affected feature:** `NEvo.Ddd.EventSourcing`'s `AddEventSourcing()` DI registration.
- **Current behavior:** The default `IEventStreamStore` registered is `FakeEventStore`, a
  working in-memory store with an expected-version check.
- **Practical consequence:** Every event is lost when the process ends, and processes do
  not share streams.
- **Intended behavior:** A consumer is expected to register a durable `IEventStreamStore`
  implementation (the registration uses `TryAddSingleton`, so a store registered first is
  kept) — but no durable implementation ships anywhere in this repository today.
- **Severity / usage recommendation:** Use `AddEventSourcing()`'s default store for tests
  and examples only. Register your own `IEventStreamStore` before using event sourcing for
  real persistence.
- **Source:** `NEvo.Ddd.EventSourcing`.
- **Related spec/task:** First documented by the archived `nevo-documentation-foundation` change.

## No orchestration-state persistence implementation exists

- **Affected feature:** `NEvo.Orchestrating`'s `IOrchestratorStateRepository` /
  `PersistentStepExecutor` resumability mechanism.
- **Current behavior:** No class anywhere in this repository implements
  `IOrchestratorStateRepository`. `NEvo.Orchestrating.EntityFramework` provides only an
  EF entity shape and a table configuration, not a working repository.
  `OrchestrationManager.RunAsync`'s call to save initial state, and `CompleteAsync`'s
  fetch of prior state, are both commented out / stubbed in source.
- **Practical consequence:** `PersistentStepExecutor` cannot make orchestration progress
  resumable today; `OrchestrationManager.CompleteAsync` throws a
  `NullReferenceException` if called as written.
- **Intended behavior:** A real EF-backed (or other) `IOrchestratorStateRepository`
  implementation, wired into both the initial-save and resumption paths.
- **Severity / usage recommendation:** Do not use `PersistentStepExecutor` or
  `OrchestrationManager.CompleteAsync` expecting working persistence — write your own
  `IOrchestratorStateRepository` implementation first.
- **Source:** `NEvo.Orchestrating`, `NEvo.Orchestrating.EntityFramework`.
- **Related spec/task:** First documented by the archived `nevo-documentation-foundation` change.

## `OrchestratorStateTypeConfiguration` configures the wrong entity type

- **Affected feature:** `NEvo.Orchestrating.EntityFramework`'s EF model configuration.
- **Current behavior:** `OrchestratorStateTypeConfiguration` implements
  `IEntityTypeConfiguration<OrchestratorState>` (`NEvo.Orchestrating`'s own non-generic
  base class), not `IEntityTypeConfiguration<OrchestratorStateEf>` (this package's own
  EF-mapped entity). Nothing in the package maps between the two shapes.
- **Practical consequence:** Applying this configuration does not configure
  `OrchestratorStateEf`, the type this package actually intends to persist — the
  configuration and the entity are disconnected.
- **Intended behavior:** A single, correctly-typed EF configuration for
  `OrchestratorStateEf`.
- **Severity / usage recommendation:** Do not assume applying
  `OrchestratorStateTypeConfiguration` gives you working EF mapping for orchestrator
  state — see "No orchestration-state persistence implementation exists" above; this is
  part of the same overall gap.
- **Source:** `NEvo.Orchestrating.EntityFramework`.
- **Related spec/task:** First documented by the archived `nevo-documentation-foundation` change.

## `PersistentStepExecutor` does not record a failed or finished orchestration

- **Affected feature:** `NEvo.Orchestrating`'s `PersistentStepExecutor` and
  `OrchestrationRunner`.
- **Current behavior:** `PersistentStepExecutor` chains the lock, the step and `SaveAsync`
  with `BindAsync`, so a step that returns `Left` skips `SaveAsync`, although the comment
  below says that partial state is committed. `OrchestrationRunner` sets `Failed` and
  `Completed` after the executor has returned, and nothing saves the state then.
- **Practical consequence:** Applies once an `IOrchestratorStateRepository` exists (see "No
  orchestration-state persistence implementation exists" above). An orchestration that
  stops after a failed step and before a compensation step is saved is still `Running` in
  the store, so resuming it repeats the failed step instead of compensating. An
  orchestration that finished successfully also stays `Running`.
- **Intended behavior:** The repository holds the failed and the finished status.
- **Severity / usage recommendation:** Do not rely on the stored status to resume an
  orchestration.
- **Source:** `NEvo.Orchestrating` (`PersistentStepExecutor.cs`, `OrchestrationRunner.cs`).
- **Related spec/task:** Found during the `update-example-app-to-real-business-case`
  specification, which does not repair it.

## Limits of the outbox

- **Affected feature:** `NEvo.Messaging.EntityFramework`'s outbox and outbox delivery.
- **Current behavior:** Partitions are not assigned: rows are written with partition zero also when they have a partition
  key. Published and discarded rows are never deleted. With `AddOutbox()` alone nothing sends the rows and concurrent readers
  can select the same one. The delivery keeps the order of publishing, which depends on the clocks of the instances.
- **Practical consequence:** The table grows. A publisher of your own has to be coordinated.
- **Intended behavior:** Not specified.
- **Severity / usage recommendation:** Remove old rows yourself, use the delivery or coordinate your readers, and review
  migrations and clustered indexes against your database. See the [limits of the delivery](../usage/inbox-outbox.md#limits).
- **Source:** `NEvo.Messaging`, `NEvo.Messaging.EntityFramework`.
- **Related spec/task:** `update-example-app-to-real-business-case`.

## `RestClientServiceBase.GetAsync` puts query parameters in the request body

- **Affected feature:** `NEvo.Web`'s `RestClientServiceBase.GetAsync<TResponse>`.
- **Current behavior:** `GetAsync` puts `queryParams` in the request body via
  `FormUrlEncodedContent`, not the URL query string. `PostAsync` correctly uses
  `QueryHelpers.AddQueryString` for the same parameter.
- **Practical consequence:** A `GetAsync` call with `queryParams` will not produce the
  query string a caller likely expects — an HTTP GET request with a body is also
  non-standard and may be rejected or stripped by some servers/proxies.
- **Intended behavior:** `GetAsync` should place `queryParams` in the URL query string,
  matching `PostAsync`'s approach.
- **Severity / usage recommendation:** Likely unintentional — confirm this is what you
  want before relying on `GetAsync` with query parameters.
- **Source:** `NEvo.Web`.
- **Related spec/task:** First documented by the archived `nevo-documentation-foundation` change.

## A persistently failing migration takes the whole host down

- **Affected feature:** `NEvo.EntityFramework`'s `MigrationBackgroundService<TDbContext>`.
- **Current behavior:** On startup, migrations are retried up to 10 times with linear
  backoff (1-10s). If all 10 attempts fail, the exception propagates out of
  `ExecuteAsync` uncaught — for a `BackgroundService`, this stops the whole host (default
  ASP.NET Core/.NET Generic Host behavior since .NET 6).
- **Practical consequence:** A persistently failing migration takes the application
  down; there is no configurable "log and continue" mode.
- **Intended behavior:** Not specified — this may be the intended fail-fast behavior for
  a framework this early, but it's not stated as a deliberate design choice anywhere.
- **Severity / usage recommendation:** Be aware that a migration failure is fatal to
  startup, not a background warning, when relying on `AddMigrationWorker<TDbContext>()`.
- **Source:** `NEvo.EntityFramework`.
- **Related spec/task:** First documented by the archived `nevo-documentation-foundation` change.

## Client-credentials authentication configured through options hangs the client

- **Affected feature:** `NEvo.Web`'s `HttpClientServiceConfiguration.AuthenticationStrategy` with
  `OAuthAuthenticationStrategy`.
- **Current behavior:** Setting the strategy in an options configuration that resolves `IHttpClientServiceFactory` makes
  the factory wait for itself, so the first command of the host hangs without an error. The strategy also sends no scope.
- **Practical consequence:** Create the strategy when the first message is sent and reuse it, so that it keeps its token,
  as `examples/BookingSystem/NEvo.Booking.ServiceHosting/ServiceCalls.cs` does.
- **Intended behavior:** A registration method for client credentials.
- **Severity / usage recommendation:** Follow the example's shape.
- **Source:** `NEvo.Web`.

## `/dispatch` accepts messages marked `[PrivateMessage]`

- **Affected feature:** `NEvo.Messaging.Web`'s `/dispatch` endpoint.
- **Current behavior:** `[PrivateMessage]` keeps a command or event inside the process only on the sending side. `/dispatch`
  does not look at it: a `[PrivateMessage]` event sent by a caller with access is answered with 200 and its handler runs.
  Only the envelope of a [domain event](../development/messaging-pipeline.md#the-in-process-message) is refused.
- **Practical consequence:** Access to `/dispatch` is access to the handlers of private messages too.
- **Intended behavior:** Not decided. It was left open so that hosts without DDD do not change. A future fix must refuse only
  types that are **explicitly** marked: `DefaultCommandDispatchStrategyFactory` treats a command without any visibility
  attribute as private, so refusing unmarked commands would break calls between services such as `HoldRoom`,
  `ConfirmClaim` and `ReleaseHold`.
- **Severity / usage recommendation:** Do not rely on `[PrivateMessage]` as protection; restrict who can call `/dispatch`.
- **Source:** `NEvo.Messaging.Web` (`RoutesExtensions.cs`), `NEvo.Messaging.Cqrs`
  (`DefaultCommandDispatchStrategyFactory.cs`).
- **Related spec/task:** Found during the `ddd-building-blocks-fundation` specification.

## A dispatcher leaves its message context in the caller's flow

- **Affected feature:** `ICommandDispatcher`, `IEventPublisher` and `IQueryDispatcher`.
- **Current behavior:** `CommandDispatcher.DispatchAsync`, `EventPublisher.PublishAsync` and `QueryDispatcher.DispatchAsync`
  are not `async` methods and set `messageContextAccessor.MessageContext ??= …CreateContext()`. The accessor is a static
  `AsyncLocal`, so the context stays in the flow of the caller.
- **Practical consequence:** When one async flow dispatches from two DI scopes or two hosts one after the other, without a
  context of its own, the second dispatch uses the context of the first, and with it its service provider. This mainly
  affects tests and tools that run several hosts.
- **Intended behavior:** Not decided.
- **Severity / usage recommendation:** Isolate each host or scope in its own `Task.Run`, or use
  `IMessageContextAccessor.BeginScope`.
- **Source:** `NEvo.Messaging`, `NEvo.Messaging.Cqrs`.
- **Related spec/task:** Found during the `ddd-building-blocks-fundation` specification, which does not repair it.

## An `[Audited]` domain event handler is recorded under an internal name

- **Affected feature:** `NEvo.Messaging.Audit` with `IDomainEventHandler<T>`.
- **Current behavior:** `[Audited]` without an operation name records the operation ``DomainEventMessage`1``, the internal
  envelope, not the event type. `AuditedHandlerSelector.Select` uses `message.GetType().Name`, and `NEvo.Messaging.Audit`
  has no access to the internal in-process message.
- **Practical consequence:** Audit records of different domain event handlers have the same operation name.
- **Intended behavior:** Not decided.
- **Severity / usage recommendation:** Name the operation, for example `[Audited("room.moved")]`.
- **Source:** `NEvo.Messaging.Audit` (`MessageAudit.cs`).
- **Related spec/task:** Found during the `ddd-building-blocks-fundation` specification, which does not repair it.

## `MapQueryEndpoint` cannot take a query without parameters

- **Affected feature:** `NEvo.Messaging.Web`'s `MapQueryEndpoint<TQuery, TResult>`.
- **Current behavior:** The query is bound with `[AsParameters]`. For a query record without parameters, ASP.NET binds the
  id and the creation time of the message from the address, so a request without them is answered with `400`.
  `ToHttpResult`, which turns a failure into `403`, `404` or `409`, is internal.
- **Practical consequence:** Such a query needs a route of its own that dispatches the message, and that route cannot
  translate errors in the same way. Two places work around it: `src/NEvo.Iam.Web/IamEndpointRouteBuilderExtensions.cs`
  (inside the repository it can use `ToHttpResult`), and the `my-rights` routes of the booking system
  (`examples/BookingSystem`), where a failure is thrown and becomes `500`.
- **Intended behavior:** Not decided. Both creating a query without parameters in `MapQueryEndpoint` and making the
  translation public change the public API of the package.
- **Severity / usage recommendation:** Map such a query with `MapGet` and `IQueryDispatcher`.
- **Source:** `NEvo.Messaging.Web` (`RoutesExtensions.cs`).
- **Related spec/task:** Found during the `ui-for-booking-system-example` specification, which does not repair it.

## An `[Audited]` handler without a default store key fails with an unclear error

- **Affected feature:** `NEvo.Messaging.Audit`'s audited message handlers.
- **Current behavior:** When the handler's transaction policy has no store key (no default
  store key and no explicit `StoreKey`), `AuditedHandlerSelector.Select` returns `null`
  from `Match`. LanguageExt rejects that with `ResultIsNullException` instead of
  `AuditConfigurationException`. The same applies to the command handlers that
  `AuditAllCommands` selects.
- **Practical consequence:** The handler is not run, and the error does not say that a
  store key is missing.
- **Intended behavior:** Not decided: either support a store without a name, as `IAuditedExecutor` does, or return
  `Left(AuditConfigurationException)` everywhere. See the [audit guide](../usage/audit.md#without-a-default-store).
- **Severity / usage recommendation:** Name the store and make it the default store.
- **Source:** `NEvo.Messaging.Audit` (`MessageAudit.cs`).
- **Related spec/task:** Found during the `update-example-app-to-real-business-case`
  specification, which does not repair it.
