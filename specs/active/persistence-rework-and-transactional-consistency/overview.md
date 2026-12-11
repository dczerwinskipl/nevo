---
id: spec.persistence-rework-and-transactional-consistency
type: change
title: "Persistence Rework and Transactional Consistency"
status: draft
change: persistence-rework-and-transactional-consistency
---

# Persistence Rework and Transactional Consistency

## Context

NEvo's persistence and transaction handling evolved organically across three parallel Entity Framework packages (`NEvo.EntityFramework`, `NEvo.Messaging.EntityFramework`, `NEvo.Orchestrating.EntityFramework`) and the messaging pipeline (`NEvo.Messaging`, `NEvo.Messaging.Cqrs`). A scan of the repository and authoritative documentation (`docs/development/transaction-model.md`, `docs/development/failure-semantics.md`, `docs/project/known-issues.md`) surfaces several structural inconsistencies:

- **Fragmented packages & provider coupling:** `NEvo.EntityFramework` depends on `Microsoft.EntityFrameworkCore.Relational` (provider-agnostic), whereas `NEvo.Messaging.EntityFramework` and `NEvo.Orchestrating.EntityFramework` hardcode `Microsoft.EntityFrameworkCore.SqlServer` and do not reference `NEvo.EntityFramework`. In `Directory.Packages.props`, `Aspire.Microsoft.EntityFrameworkCore.SqlServer` (`8.0.1`) lags behind EF Core and Aspire Hosting (`9.0.0`).
- **Inconsistent abstractions & conventions:** `IDbContext` lives inside `NEvo.Messaging.EntityFramework` rather than a shared persistence package. `AddEntityFrameworkInbox<TDbContext>()` uses `AddScoped` instead of `TryAddScoped`, and no `AddEntityFrameworkOutbox<TDbContext>()` DI helper exists. `IMessageInbox` and `IMessageOutbox` omit `CancellationToken`, do not return `Either<Exception, T>`, and `IMessageInbox.IsAlreadyProcessed` performs synchronous database I/O.
- **Incomplete outbox persistence:** `EntityFrameworkMessageOutbox` discards `MessageContextHeaders` on save (`string.Empty`) and returns empty headers on read, preventing full message and context round-trip deserialization.
- **Hardcoded, ad-hoc transaction boundaries:** `TransactionScopeMessageProcessingMiddleware` unconditionally opens a `TransactionScope` and calls `context.GetThreadingOptions().ForceSingleThread()` for every message — including read-only `Query<TResult>` messages. Middleware registration order is not enforced, inbox/outbox call `SaveChangesAsync()` immediately inline relying on ambient enlistment, and nested modular-monolith chains (`command -> event -> command -> event -> query`) lack explicit transaction propagation rules.
- **No automated persistence or transaction tests:** None of the EF packages or transactional rollback / inbox / outbox flows have automated test coverage; behavior is currently verified only manually via `examples/ExampleApp/`.

## Goal

Unify the persistence layer across the NEvo .NET Framework by aligning dependency versions, architectural concepts, abstractions, and implementation patterns.

Ensure correct, consistent, and predictable transactional behavior with explicitly defined, policy-driven transaction boundaries, guarantee limits, and failure/propagation semantics. Preserve transactional integrity where required (including read-your-own-writes and modular-monolith message chains), fail explicitly when requested atomicity cannot be guaranteed, and deliberately avoid transactions where they are unnecessary or inappropriate (such as standalone non-transactional reads or parallel event execution without a shared transaction).

Eliminate inconsistencies and accidental differences between persistence implementations while keeping intentional differences explicit, justified, and documented, and preserving forward compatibility with future persistence work for experimental modules (`NEvo.Ddd.EventSourcing`, `NEvo.Orchestrating.EntityFramework`).

## Requirements

### Confirmed Requirements

- **R1 — Dependency & provider alignment:**
  - Align persistence-related package versions in `Directory.Packages.props` (including `Aspire.Microsoft.EntityFrameworkCore.SqlServer` with EF Core / Aspire 9.x).
  - Make framework EF persistence packages (`NEvo.EntityFramework`, `NEvo.Messaging.EntityFramework`) database-provider-agnostic (targeting `Microsoft.EntityFrameworkCore.Relational` rather than hardcoding SQL Server), keeping provider-specific packages in consumers, examples, or test projects unless an intentional provider-specific extension is explicitly justified and documented.
- **R2 — Unified persistence abstractions & NEvo convention alignment:**
  - Consolidate shared persistence abstractions (such as `IDbContext` or its replacement) and implementation patterns across `NEvo.EntityFramework` and `NEvo.Messaging.EntityFramework` without introducing speculative generic persistence abstractions beyond concrete NEvo use cases.
  - Align DI registration helpers with `docs/development/coding-conventions.md` (`Microsoft.Extensions.DependencyInjection` namespace, `TryAdd*` defaults so consumers can override), including providing a first-class DI helper for EF outbox alongside EF inbox.
  - Align persistence contracts (`IMessageInbox`, `IMessageOutbox`, and any new/revised persistence abstractions) with NEvo's standing conventions: async-first (eliminating synchronous DB I/O such as `IsAlreadyProcessed`), `CancellationToken` on all async methods, and `Either<Exception, T>` error handling.
- **R3 — Full outbox message & context persistence:**
  - Persist all message envelope data — including `IMessageContext` headers — to the database in the outbox and accurately deserialize the message and its context headers when reading from the outbox.
- **R4 — Policy-driven transaction boundaries, parallelism & propagation:**
  - Replace unconditional hardcoded transaction wrapping with a **configurable, policy-driven** model:
    - **Commands:** transactional by default when transactional processing is enabled.
    - **Queries:** able to participate in a transaction when appropriate (for example, internal queries sharing the same database to guarantee read-your-own-writes consistency, coordinated with `SaveChangesAsync` ownership and persistence checkpoints) while supporting deliberate avoidance of transactions when unnecessary or inappropriate.
    - **Events, execution parallelism & scope isolation:** treat **execution parallelism and transaction boundaries as separate concerns**. Parallel event execution excludes sharing a single ambient transaction across concurrent handlers, but does not preclude independent per-handler transactions with isolated dependency scopes. Replace the current ad-hoc `ForceSingleThread()` propagation mechanism with a clean, explicit policy/propagation design.
  - Support declarative handler- or message-level overrides (e.g., `[Transactional]` annotation/attribute or metadata with scope/propagation options such as joining ambient, forcing a new transaction, or suppressing/opting out).
  - Define clear, predictable transaction propagation rules for nested/chained modular-monolith flows (`command -> event -> command -> event -> query`), including when an ambient transaction is reused, when a new boundary starts, and when the boundary ends (e.g., outbox/async handoff vs. keeping the transaction open).
- **R5 — Transactional integrity, explicit limits & failure semantics:**
  - Guarantee that when a transactional boundary is active, handler state changes, inbox idempotency registration, and in-band outbox message persistence commit or roll back atomically.
  - **Explicit guarantee limits & fail-fast behavior:** Explicitly define the limits of transactional guarantees. Unsupported atomicity requirements must fail explicitly rather than silently degrade to non-atomic execution.
  - **Explicit failure semantics:** Define and enforce predictable behavior for failure propagation, commit failures, cancellation (`CancellationToken`), inbox/outbox persistence failures, and nested transaction failures.
  - Prevent silent transactional misconfiguration caused by accidental middleware registration ordering or unclear `SaveChangesAsync` ownership and persistence checkpoints.
- **R6 — Forward compatibility with experimental modules & non-SQL storage:**
  - Design the persistence and transaction abstractions so they remain compatible with future follow-up specifications for `NEvo.Ddd.EventSourcing` (including potential non-SQL event stores participating in or coordinating with transactions) and `NEvo.Orchestrating.EntityFramework`, without introducing speculative generic persistence abstractions or distributed transaction coordination unless justified by concrete NEvo use cases.

- **R7 — Clarifications confirmed from implementation feedback (2026-12-11, owner-approved):** These refine R4/R5 and the approved architecture/api-draft. Each item names the agent note it answers.
  - **R7.1 — Isolated sequential-handler failures do not doom the shared transaction** (note `753ba70e`): When a sequential event handler running in an isolated boundary (`[Transactional(RequiresNew)]`, or `[Transactional(Suppress)]` while an outer transaction is active) fails, its failure is still reported: the event's result is `Left`, so the publisher sees the error. But a failure that comes **only** from isolated handlers must **not** mark the shared outer transaction `RollbackOnly`. The publisher/caller decides whether to fail, which matches D6 and api-draft Example 10. A failure of a handler that joins the shared transaction (or a shared checkpoint/inbox/outbox failure) still marks it `RollbackOnly` (D6 unchanged).
  - **R7.2 — Explicit `Disabled` retry overrides the global default** (note `aa0c833c`): `ResolvedTransactionPolicy.RetryMode` defaults to `TransactionRetryMode.Default` (not `Disabled`). An explicit `Disabled` from a policy contributor, DI rule or attribute is an explicit choice: it overrides `TransactionalMessagingOptions.DefaultRetryMode`. Only `Default` falls back to the global default. Update the api-draft to match.
  - **R7.3 — `TransactionExecutionContext` is internal** (note `4c8f7d79`): The `IMessageContext` feature that holds the active transaction is not public API. Consumers read the active transaction only through `GetTransactionContext()` / `ITransactionContext`.
  - **R7.4 — Unspecified attribute values do not conflict** (note `73227b47`): For a single-handler `Command` / `Query<TResult>` with `[Transactional]` on both the message and the handler, only two **explicit, different** values conflict (`Left(TransactionConfigurationException)`). An unspecified value (`IsolationLevel` null/`Unspecified`, `StoreKey` null, `Retry = Default`) on one side takes the explicit value from the other side. Explicit `Propagation` values that differ still conflict. Tests pin these rules and the transaction docs describe them.
  - **R7.5 — Sequential handlers inherit the event-level resolved propagation** (note `fb46d166`; already intended by architecture §2 "Inherited / execution-mode baseline"): The baseline for a sequential event handler is the propagation resolved for the event at the message boundary, not `DefaultSequentialEventPropagation`. For example, handlers of an event resolved to `Suppress` run non-transactionally unless the handler explicitly overrides it.

### Draft Requirements

- None. All requirements above are confirmed with the owner.

## Non-goals

- **Experimental module persistence implementations:** Implementing a real `IEventStore` for `NEvo.Ddd.EventSourcing` or fixing/implementing `IOrchestratorStateRepository` in `NEvo.Orchestrating.EntityFramework` is out of scope for this specification (kept in context for forward compatibility only).
- **Outbox runtime scaling features:** Concurrent-reader locking, outbox partition-assignment strategy, and a background outbox publisher worker are deferred to a dedicated follow-up specification.
- **Container-based CI/CD test infrastructure:** Adding Docker/Testcontainers SQL Server integration tests and CI/CD pipeline improvements is deferred to a separate follow-up story.
- **Production database migration deployment strategy:** Deciding whether production services run migrations on startup vs. deployment pipelines remains out of scope beyond keeping `NEvo.EntityFramework` consistent.

## Constraints

- **Opt-in modularity (`docs/development/architecture-overview.md`, `docs/development/package-boundaries.md`):** A service using `NEvo.Core`, `NEvo.Messaging`, or `NEvo.Messaging.Cqrs` must not be forced to depend on Entity Framework Core or any database provider.
- **Downward-only package dependencies:** `NEvo.Core` must remain free of NEvo project dependencies; all package dependency changes must preserve a clean DAG and be approved in the Architecture / Decisions steps.
- **Standing NEvo conventions (`docs/development/coding-conventions.md`):** `Either<Exception, T>` for fallible operations, `Check.Null` constructor guards, async-first with `CancellationToken`, `TryAdd*` DI registration in `Microsoft.Extensions.DependencyInjection`, central package version management via `Directory.Packages.props`.
- **Breaking changes permitted:** Breaking public API and behavioral changes are explicitly allowed across both Pre-alpha (`NEvo.EntityFramework`, `NEvo.Messaging.EntityFramework`) and Stable (`NEvo.Messaging`, `NEvo.Messaging.Cqrs`) packages, provided they are explicit, justified, and documented.
- **Provider-agnostic framework libraries:** Framework persistence libraries must not hardcode SQL Server; relational EF Core abstractions should be used unless an intentional provider-specific split is explicitly justified.
- **Testable without containers — without distorting production architecture:** Automated tests added in this specification must run reliably under `dotnet test` without requiring Docker or an external SQL Server instance; however, limitations of lightweight/in-process test providers (such as SQLite) must **not** dictate or constrain the production architecture.
- **No speculative abstractions or distributed transaction coordination:** Avoid introducing generic persistence abstractions or distributed transaction coordination unless justified by concrete NEvo use cases.

## Affected Areas

### Packages & Files

- `Directory.Packages.props` — align EF Core / Aspire persistence dependency versions and add any approved relational test provider (e.g., SQLite) if selected during design.
- `src/NEvo.EntityFramework/` — shared EF Core persistence foundation, abstractions, migration worker alignment.
- `src/NEvo.Messaging/` — transaction policy, propagation, and middleware abstractions; `IMessageInbox`, `IMessageOutbox`, `InboxMessageProcessingMiddleware`, `OutboxMessagePublishStrategy`, threading/context options.
- `src/NEvo.Messaging.Cqrs/` — integration of `Command` and `Query<TResult>` with the transaction policy defaults/overrides.
- `src/NEvo.Messaging.EntityFramework/` — provider-agnostic EF inbox/outbox implementations, outbox context-header serialization/deserialization, DI registration helpers (`AddEntityFrameworkInbox` / `AddEntityFrameworkOutbox`), alignment with `NEvo.EntityFramework`.
- `examples/ExampleApp/` — update consumer registration and usage to match the reworked persistence and transaction APIs.
- `tests/` — add automated unit and relational EF Core tests (e.g., `NEvo.EntityFramework.Tests`, `NEvo.Messaging.EntityFramework.Tests`, and updates to `NEvo.Messaging.Tests` / `NEvo.Messaging.Cqrs.Tests`).
- `docs/` — update `docs/development/transaction-model.md`, `docs/development/inbox-outbox.md`, `docs/development/failure-semantics.md`, `docs/development/persistence-development.md`, `docs/project/known-issues.md`, package reference docs, and `docs/usage/inbox-outbox.md`.

### Breaking-Change Risks (Approved in Principle)

- Changing `IMessageInbox` and `IMessageOutbox` method signatures (async `IsAlreadyProcessedAsync`, `CancellationToken`, `Either<Exception, T>` return types).
- Moving, renaming, or replacing `IDbContext`, `IInboxDbContext`, `IOutboxDbContext`, or EF model/schema configurations (e.g., outbox headers storage).
- Changing or replacing `TransactionScopeMessageProcessingMiddleware`, middleware registration order/mechanics, and `ThreadingOptions.ForceSingleThread()` propagation behavior.
- Changing DI registration helpers (`AddEntityFrameworkInbox`, new `AddEntityFrameworkOutbox`, transaction middleware/policy registration).
- Adding or changing `ProjectReference` edges between `NEvo.Messaging.EntityFramework` and `NEvo.EntityFramework` (subject to architectural decision).

## Open Questions

### Blocking

None. All scope, policy, provider, compatibility, and verification questions have been resolved with the owner. The owner answered the four semantic questions raised by implementer notes on 2026-12-11 (R7.1–R7.4).

### Non-blocking — implementation feedback to carry into design and planning

Open agent notes that need no owner decision. They need follow-up in architecture/api-draft or in the Tasks:

1. **Documents to update in design (done in `api-and-design` attempt 4; the owner chose a public `IsolatedHandlerException` wrapper and rollback of a root event's shared transaction):** api-draft Example 10 and architecture item 9 (R7.1), the `ResolvedTransactionPolicy` record default (R7.2), the list of public types (R7.3), the fail-fast contradiction table in architecture §2 (R7.4), and the sequential-handler baseline wording (R7.5).
2. **Task updates for planning:** `transactional-pipeline-middleware` must apply R7.1 and R7.5. `messaging-transaction-spi` / `cqrs-transaction-policies` must cover R7.2–R7.4 (these Tasks are already implemented, so this means follow-up changes). Note `ddcdd3e6` (one singleton `TransactionalMessagingOptions` instance + an end-to-end CQRS-override test) is already done in code and was closed on 2026-12-11.
3. **Docs Task ordering:** `docs-persistence-packages-usage` should depend on `configurable-inbox-outbox-schema` so that the `schema` parameter docs are not overwritten (note `9209992a`).

### Non-blocking / Deferred to Solution Design

These design questions are explicitly handed off to `solution-designer` for the **Analyze solution models** and **Design architecture & API** steps (no architectural model is selected prior to comparing alternatives and obtaining owner approval):

1. **Transaction mechanism & guarantee limits:** Evaluate `System.Transactions.TransactionScope` vs. EF Core `IDbContextTransaction` / explicit Unit of Work vs. hybrid/extensible transaction coordinator — explicitly defining the limits of transactional guarantees, how unsupported atomicity requirements fail explicitly rather than silently degrading, EF Core execution strategy / retry compatibility, and avoiding generic persistence abstractions or distributed transaction coordination unless justified by concrete NEvo use cases.
2. **Read-your-own-writes, `SaveChangesAsync` ownership & persistence checkpoints:** Evaluate read-your-own-writes guarantees together with `SaveChangesAsync` ownership and persistence checkpoints (including whether inbox, outbox, and handler writes call `SaveChangesAsync()` individually inside a shared transaction or coordinate through explicit checkpoints).
3. **Execution parallelism, transaction boundaries & scope isolation:** Treat execution parallelism and transaction boundaries as separate concerns; evaluate independent per-handler transactions and dependency/DI scope isolation alongside shared-transaction sequential flows and nested chains.
4. **Failure semantics:** Evaluate and define behavior for failure propagation, commit failures, cancellation, inbox/outbox persistence failures, and nested transaction failures across candidate models.
5. **Package topology:** Decide the exact dependency relationship between `NEvo.EntityFramework` and `NEvo.Messaging.EntityFramework` (and where shared abstractions such as `IDbContext` or transaction primitives live) while preserving opt-in modularity.
6. **Policy, override & middleware ordering API:** Design the concrete API for default transaction policies, handler/message annotations (`[Transactional]` / scope flags), nested chain propagation, and protection against middleware misordering.
7. **Outbox context-header serialization:** Choose the serialization format and EF column/entity mapping for persisting and restoring `IMessageContext` headers.
8. **Migration worker configurability:** Determine whether `MigrationBackgroundService<TDbContext>` retry/failure behavior should be made configurable or kept minimal during this rework.
9. **Production architecture vs. test provider fidelity:** Ensure SQLite testing limitations do not dictate the production architecture, and define how automated tests verify transactional semantics without requiring containers.

## Acceptance Criteria & Verification

1. **Dependency & provider alignment:** `Directory.Packages.props` has aligned EF/Aspire versions, and `NEvo.EntityFramework` / `NEvo.Messaging.EntityFramework` build without referencing `Microsoft.EntityFrameworkCore.SqlServer`.
2. **Unified abstractions & DI conventions:** Shared persistence abstractions and conventions are consistent across `NEvo.EntityFramework` and `NEvo.Messaging.EntityFramework`; both EF inbox and EF outbox provide `TryAdd*`-based DI registration helpers in `Microsoft.Extensions.DependencyInjection`; persistence contracts are async-first with `CancellationToken` and return `Either<Exception, T>`.
3. **Outbox full round-trip:** Saving a message with populated `IMessageContext` headers to the EF outbox and reading it back preserves both the message payload/metadata and the deserialized context headers.
4. **Policy-driven transaction boundaries, parallelism & explicit limits:**
   - Default policies behave as configured (commands transactional by default; queries participate with read-your-own-writes consistency or opt out according to policy; execution parallelism and transaction boundaries are separated cleanly, with parallel execution excluding a shared transaction while supporting evaluated per-handler isolation rules).
   - Declarative handler/message overrides (join ambient, force new transaction, suppress/non-transactional) behave predictably, including across nested modular-monolith chains (`command -> event -> command -> query`).
   - Transactional guarantee limits are explicit, and unsupported atomicity requirements or middleware ordering conflicts fail explicitly rather than silently degrading.
5. **Transactional atomicity & failure semantics:** Automated relational EF Core tests prove that on handler success, handler state, inbox record, and outbox message commit atomically (with read-your-own-writes behavior matching the chosen persistence checkpoint model); and that failure propagation, commit failures, cancellation, inbox/outbox persistence failures, and nested transaction failures behave deterministically and roll back cleanly.
5a. **Implementation-feedback clarifications (R7):** Automated tests prove that:
   - a failing isolated (`RequiresNew` / `Suppress`) sequential event handler yields an event `Left` while the publishing command's shared transaction is not marked `RollbackOnly` and can commit if the publisher returns `Right`;
   - an explicit `Disabled` retry from a contributor overrides `DefaultRetryMode = Enabled`;
   - `TransactionExecutionContext` is not part of the public API;
   - unspecified attribute values do not conflict with explicit ones, while two different explicit values do;
   - sequential handlers of an event resolved to `Suppress` run non-transactionally by default;
   - `AddTransactionalMessaging(o => o.ConfigureCqrs(...))` changes the propagation that the real middleware resolves for commands and queries.
6. **Opt-in modularity preserved:** Consuming `NEvo.Messaging` or `NEvo.Messaging.Cqrs` without persistence packages continues to work with zero EF Core dependency.
7. **Verification & documentation:** `dotnet build` and `dotnet test` pass cleanly without requiring Docker/containers (without letting test-provider limitations distort production architecture); `examples/ExampleApp` compiles against the updated APIs; and repository documentation (`docs/development/`, `docs/reference/packages/`, `docs/usage/`, `docs/project/known-issues.md`) is updated to reflect the new design, guarantee limits, intentional differences, and breaking changes.
