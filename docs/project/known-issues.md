---
id: project.known-issues
type: reference
title: Known issues
status: current
summary: >
  Central, scannable list of confirmed defects and gaps across NEvo packages. Every
  entry was previously documented only inside an individual package doc's Limitations
  section; this document consolidates them into one place.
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

## Outbox publishing and relational test coverage

`AddEntityFrameworkOutbox<TDbContext>()` now registers the EF store and message
headers survive a JSON round-trip. Three delivery features remain deferred.

- **Locking.** Concurrent readers can select the same row. Coordinate consumers externally.
- **Partition assignment.** Writes use partition zero even when a partition key is present.
- **Background publisher.** Supply a worker to poll and deliver stored envelopes.
  `AddOutbox()` selects the publishing strategy that stores them.

Relational transaction tests run on SQLite. SQL Server container tests remain deferred.
Review provider-specific migrations and clustered indexes against your target database.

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

## A failed HTTP response's body is discarded

- **Affected feature:** `NEvo.Web`'s `HttpClientServiceBase.SendAsync`.
- **Current behavior:** The error branch has a `// TOOD: add some extractor for details
  of error` comment — a non-success response's body is discarded; only the status code
  reaches the resulting `HttpRequestException` message.
- **Practical consequence:** Callers cannot see the failed response's body (e.g. a
  downstream API's structured error details) through this wrapper.
- **Intended behavior:** Extract and surface the response body's error detail.
- **Severity / usage recommendation:** If you need the failed response body, don't rely
  on `HttpClientServiceBase.SendAsync`'s error wrapping alone.
- **Source:** `NEvo.Web`.
- **Related spec/task:** First documented by the archived `nevo-documentation-foundation` change.

## Client-credentials authentication configured through options hangs the client

- **Affected feature:** `NEvo.Web`'s `HttpClientServiceConfiguration.AuthenticationStrategy` with
  `OAuthAuthenticationStrategy`.
- **Current behavior:** Setting the strategy in an options configuration that resolves `IHttpClientServiceFactory` makes
  the factory wait for itself, so the first command of the host hangs without an error. The strategy also requests a new
  token for every message and sends no scope.
- **Practical consequence:** Resolve the factory when a message is sent, as
  `examples/ExampleApp/NEvo.ExampleApp.ServiceA.Api/ServiceBDispatch.cs` does.
- **Intended behavior:** A registration method for client credentials.
- **Severity / usage recommendation:** Follow the example's shape.
- **Source:** `NEvo.Web`.

## An `[Audited]` handler without a default store key fails with an unclear error

- **Affected feature:** `NEvo.Messaging.Audit`'s audited message handlers.
- **Current behavior:** When the handler's transaction policy has no store key (no default
  store key and no explicit `StoreKey`), `AuditedHandlerSelector.Select` returns `null`
  from `Match`. LanguageExt rejects that with `ResultIsNullException` instead of the
  documented `AuditConfigurationException`. The same applies to the command handlers that
  `AuditAllCommands` selects.
- **Practical consequence:** The handler is not run, and the error does not say that a
  store key is missing.
- **Intended behavior:** `Left(AuditConfigurationException)`, as the
  [audit guide](../usage/audit.md) describes.
- **Severity / usage recommendation:** Name the store and make it the default store.
- **Source:** `NEvo.Messaging.Audit` (`MessageAudit.cs`).
- **Related spec/task:** Found during the `update-example-app-to-real-business-case`
  specification, which does not repair it.
