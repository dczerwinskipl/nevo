<!-- GENERATED FILE — do not edit. Run: nevo-specflow docs check --write -->

# Documentation index

Regenerate with `nevo-specflow docs check --write`. Human-authored navigation lives in [`docs/README.md`](README.md).

## Hub

| ID | Title | Status | Summary |
|---|---|---|---|
| `docs.development-readme` | [NEvo maintainer documentation](development/README.md) | current | Maintainer documentation entry point — subsystem internals, invariants, extension points, and the process docs a contributor needs. |
| `docs.readme` | [NEvo documentation](README.md) | current | Thin top-level index into NEvo's documentation, split by audience — distinct from the auto-generated docs/index.generated.md. |
| `docs.usage-readme` | [NEvo usage guides](usage/README.md) | current | Consumer documentation entry point — task-oriented guides for building a service on top of NEvo, from a first working dispatch to authorization, persistence, and cross-service messaging. |

## Architecture

| ID | Title | Status | Summary |
|---|---|---|---|
| `development.architecture-overview` | [NEvo architecture overview](development/architecture-overview.md) | current | High-level overview of NEvo's modular structure, design philosophy, and current maturity status of each module. |
| `development.event-sourcing` | [Event sourcing](development/event-sourcing.md) | current | Maintainer-facing architecture of NEvo.Ddd.EventSourcing: the executor's lifecycle, convention discovery and decision-method parameter injection, Primary/Fallback registration, the store/repository boundary and concurrency model, the authorization ownership split, and the compatibility constraints a future persistence/modeling provider must not violate. |
| `development.extension-points` | [Extension points](development/extension-points.md) | current | The IMessageHandlerFactory contract a third-party handler-type author must implement, and a consolidated list of extension approaches that look plausible but are unsafe or unsupported today. |
| `development.failure-semantics` | [Failure and partial-failure semantics](development/failure-semantics.md) | current | Shared rollback, isolated handler failures, inbox redelivery, retry boundaries, cancellation and uncertain commits. |
| `development.iam-extensibility` | [IAM extensibility and remote access (design only, not built)](development/iam-extensibility.md) | draft | Not built. The direction for extending NEvo authorization and IAM: five separate concepts and the trusted execution context, the requirements an extension of NEvo.Iam has to meet, the remote access contract draft and standalone composition, and the effective-access rule contributors must keep today. |
| `development.inbox-outbox` | [Inbox and outbox](development/inbox-outbox.md) | current | Inbox (idempotency) and outbox (transactional message publishing) abstractions, and the delivery of outbox events: contracts, lease and order. Both are opt-in — not required for basic messaging scenarios. |
| `development.message-context` | [Message context](development/message-context.md) | current | Describes IMessageContext, its propagation via AsyncLocal, header management, and the feature storage mechanism. |
| `development.messaging-pipeline` | [Messaging pipeline](development/messaging-pipeline.md) | current | Describes message dispatch, middleware chain execution, processing strategy resolution, and handler invocation. Entry point: IMessageProcessor. |
| `development.orchestration` | [Orchestration](development/orchestration.md) | current | Experimental saga orchestration implementation. In progress. Decoupled from messaging. Do not use as basis for refactoring other modules. |
| `development.package-boundaries` | [Package boundaries](development/package-boundaries.md) | current | Dependency graph, allowed reference directions, and modularity rules. Core rule: dependencies flow downward only. No upward references. |
| `development.processing-model` | [Processing model](development/processing-model.md) | current | Describes how NEvo selects a processing strategy for a given message and how handlers are resolved. Strategy pattern with factory, predicate-filtered selection. |
| `development.transaction-model` | [Transaction model](development/transaction-model.md) | current | One transaction engine and policy model (NEvo.Transactions) shared by direct execution and Messaging: ownership, propagation, composition, retry in the engine, EF checkpoints, visibility, commit outcomes and lifecycle observers. |

## Adr

| ID | Title | Status | Summary |
|---|---|---|---|
| `adr.0001-conventional-commits` | [Adopt Conventional Commits](decisions/ADR-0001-conventional-commits.md) | current |  |
| `adr.0002-authorization-model` | [Grant-centric authorization model](decisions/ADR-0002-authorization-model.md) | current |  |

## Engineering

| ID | Title | Status | Summary |
|---|---|---|---|
| `development.booking-frontend` | [Booking example front end](development/booking-frontend.md) | current | Conventions of the front end in examples/BookingSystem/web: commands, features, allowed directions between them, the list with a panel and its addresses, and the bar of actions. |
| `development.coding-conventions` | [Coding conventions](development/coding-conventions.md) | current | Standing rules a contributor follows regardless of what they're building: the Either<Exception, T> error convention, dependency-direction, DI registration shape, and constructor null-checking. Cross-links the extension workflow rather than duplicating it. |
| `development.commit-conventions` | [Commit conventions](development/commit-conventions.md) | current | Conventional Commits format adopted for this project. PR title is the squash commit message — it must follow this format. |
| `development.contributing` | [Contributing](development/contributing.md) | current | Thin entry point linking the process documents a contributor needs: coding conventions, commit conventions, git workflow, local setup, pull requests, and testing strategy. |
| `development.git-workflow` | [Git workflow](development/git-workflow.md) | current | Branch naming, PR strategy, merge model, and specs CLI integration for branch lifecycle. |
| `development.iam-frontend` | [IAM front end](development/iam-frontend.md) | current | Conventions of the front end in web/iam: features split by operation, read models, the allowed directions between features and the test that checks them, requests, application start and tests. |
| `development.local-setup` | [Local setup](development/local-setup.md) | current | Prerequisites, .NET build and test commands, running the example applications, and optional Nevo SpecFlow local runtime setup. |
| `development.nevo-ui` | [Using Nevo UI](development/nevo-ui.md) | current | Rules for using the Nevo UI design system as its client: what belongs to it and what to us, which component fits which job, styling with its tokens, what to do when something is missing, and how to take a new version. |
| `development.persistence-development` | [Adding a persistence mechanism](development/persistence-development.md) | current | How to add a new persistence mechanism to NEvo itself, as distinct from a consumer configuring an existing one. Worked example: NEvo.Messaging.EntityFramework. |
| `development.pull-requests` | [Pull requests](development/pull-requests.md) | current | PR format, required fields by change class, and review expectations. |
| `development.react-code` | [React code](development/react-code.md) | current | How React code is divided in every front end of this repository: feature slices by operation, what a hook is for and when not to write one, cohesion, ownership of state, rules as functions, made-up data, and the questions of a review. |
| `development.testing` | [Testing strategy](development/testing-strategy.md) | current | Test stack, project structure, coverage expectations, conventions, and which tests are required when changing each documented subsystem. Includes relational scenario tests and SQLite limits. |
| `development.transport-development` | [Adding a transport](development/transport-development.md) | current | How to add a new transport mechanism to NEvo itself, as distinct from a consumer using an existing one. Worked example: NEvo.Messaging.Web. |
| `development.ui-design` | [Designing a screen](development/ui-design.md) | current | How screens of NEvo applications are designed: the user's question first, information roles, rows, containment, actions, states, texts and terms in two languages, narrow windows, and how a rendered screen is checked. |

## Product

| ID | Title | Status | Summary |
|---|---|---|---|
| `guides.api-addresses` | [Addresses of an HTTP API](usage/api-addresses.md) | current | The recommended convention for the addresses of a NEvo application: one prefix for each module, the same in a modular monolith and in services, Swagger and IAM under /api, and messages between hosts under /internal. With the addresses of the booking system example. |
| `guides.audit` | [Audit](usage/audit.md) | current | Auditing application operations with NEvo.Audit: one success record atomic with the change, one failure record after the final outcome, automatic change events for recorded entities, direct and message-handler use. |
| `guides.authorization` | [Authorization](usage/authorization.md) | current | Permissions, registration, message and handler checks, authorized queries and updates, local roles and embedded IAM, built on the compiled concept examples. |
| `guides.choosing-packages` | [Choosing packages](usage/choosing-packages.md) | current | Which NEvo packages to reference for a given use case, grounded in the package classification groupings. |
| `guides.commands` | [Commands](usage/commands.md) | current | Dispatching a command via ICommandDispatcher and writing a command handler, using existing NEvo.Messaging.Cqrs extension points. |
| `guides.cross-service-messaging` | [Cross-service messaging](usage/cross-service-messaging.md) | current | Dispatching a command or a query from one service to another over REST, generalized from the example app's cross-service scenario, and choosing between a command and an event. |
| `guides.domain-driven-design` | [Domain-driven design](usage/domain-driven-design.md) | current | When to use domain-driven design with NEvo and when not to: aggregates, domain events, integration events made from them, typed ids, the check for forgotten events, and a verdict for each common DDD pattern. |
| `guides.event-sourcing` | [Event Sourcing](usage/event-sourcing.md) | current | Modeling an aggregate, choosing a command-handling level, authorization, optimistic concurrency, and reading state back through Query — using NEvo.Ddd.EventSourcing's aggregate-method convention, decision-method parameter injection, and MapQueryEndpoint. |
| `guides.events` | [Events](usage/events.md) | current | Publishing and handling events, and choosing sequential vs. parallel processing for multiple handlers of the same event. |
| `guides.example-app-walkthrough` | [Booking system walkthrough](usage/example-app-walkthrough.md) | current | The example application in examples/BookingSystem, a hotel booking system: why to start with a monolith and what a split into services costs. The same scenario in one host and in three, what a failure does in each, and when to use a command and when an event. |
| `guides.iam-login-pages` | [IAM login pages](usage/iam-login-pages.md) | current | The sign-in, MFA, password reset and sign-out pages of NEvo.Iam.Identity: the default pages, the same pages with another name, logo and color, a custom template, and the contract between IAM and a template. |
| `guides.iam-security-and-deployment` | [IAM security and deployment](usage/iam-security-and-deployment.md) | current | The security model of embedded IAM: account protections and the MFA rule, what is and is not audited, who owns which protection, the production checklist of the host, bootstrap and recovery, starting several hosts and upgrading the administrator role. |
| `guides.inbox-outbox` | [Inbox/outbox](usage/inbox-outbox.md) | current | Enabling idempotent message processing and transactional publish in your own handler, with EF registration, redelivery behavior, delivery of events to other hosts and schema migration. |
| `guides.installation` | [Installation](usage/installation.md) | current | How to reference NEvo packages in a new project today, and the open question around NuGet publishing this guide does not paper over. |
| `guides.queries` | [Queries](usage/queries.md) | current | Dispatching a query via IQueryDispatcher and writing a typed query handler, using NEvo.Messaging.Cqrs's Query support. |
| `guides.quick-start` | [Quick start](usage/quick-start.md) | current | Minimal working setup using NEvo.Core and NEvo.Messaging: register the pipeline, add NEvo.Messaging.Cqrs for a first real handler, expose it over HTTP via NEvo.Messaging.Web, then publish and react to an event — the same end-to-end "request → command → event → independent handler" shape the example applications build on. |
| `guides.repeatable-operations` | [Repeatable operations](usage/repeatable-operations.md) | current | End-to-end guide to opt-in repeatable user commands in NEvo: complete compiling setup, scope bindings, entity versions, transaction and refusal sequence, HTTP recovery codes, retention, cleanup, and a before/after consumer comparison. |
| `guides.transactional-execution` | [Transactional execution](usage/transactional-execution.md) | current | Running application code in a transaction with ITransactionalExecutor, without or together with Messaging: closure and service-resolved work, RequiresNew, retry and nesting. |
| `guides.troubleshooting` | [Troubleshooting](usage/troubleshooting.md) | current | Common failure patterns when working with NEvo, generalized beyond any single example app, cross-linking the relevant known-issues entries. |

## Reference

| ID | Title | Status | Summary |
|---|---|---|---|
| `packages.classification` | [Package classification](reference/packages/classification.md) | current | Groups the 24 packages under src/ into functional categories, as the entry point for the per-package documentation under docs/reference/packages/. |
| `packages.nevo-audit` | [NEvo.Audit](reference/packages/NEvo.Audit.md) | current | Storage-agnostic audit runtime: IAuditedExecutor, IAuditLog, the final-outcome classification (rules 1-8), the failure writer, redaction, the nevo-audit health check and the IAuditStore extension point. |
| `packages.nevo-audit-entityframework` | [NEvo.Audit.EntityFramework](reference/packages/NEvo.Audit.EntityFramework.md) | current | The EF Core audit store: the append-only audit table, automatic change events, execution-time admission of every save and command, write exemptions and the authorized-query source AuditRecords(). |
| `packages.nevo-authorization` | [NEvo.Authorization](reference/packages/NEvo.Authorization.md) | current | Permissions, scoped grants, checks, local roles and authorized queries, independent of transport and storage; the access provider extension point used by NEvo.Iam. |
| `packages.nevo-authorization-entityframework` | [NEvo.Authorization.EntityFramework](reference/packages/NEvo.Authorization.EntityFramework.md) | draft | EF Core query executor for NEvo.Authorization: runs authorized query recipes server-side and proves bulk updates cannot change the columns a permission's scope or conditions read. |
| `packages.nevo-core` | [NEvo.Core](reference/packages/NEvo.Core.md) | current | Root of the dependency graph: functional primitives (Either-based error handling, argument checks) and the generic middleware-pipeline abstraction every processing pipeline in NEvo (messaging, and by extension its extensions) is built on. |
| `packages.nevo-ddd` | [NEvo.Ddd](reference/packages/NEvo.Ddd.md) | current | The building blocks of a domain model: aggregate roots that collect domain events, typed ids, refusals and the errors of the domain event rules. References nothing, so a domain project that uses it takes nothing else. |
| `packages.nevo-ddd-entityframework` | [NEvo.Ddd.EntityFramework](reference/packages/NEvo.Ddd.EntityFramework.md) | current | EF Core support for NEvo.Ddd: a check that fails a transaction when an aggregate still has domain events, and a model convention that stores typed ids as their plain values. |
| `packages.nevo-ddd-eventsourcing` | [NEvo.Ddd.EventSourcing](reference/packages/NEvo.Ddd.EventSourcing.md) | current | Event-sourced aggregates: decide (command -> events) and evolve (events -> state) building blocks, wired into the NEvo.Messaging.Cqrs command pipeline. The registered default IEventStreamStore (FakeEventStore) is a real, working in-memory store with correct optimistic-concurrency semantics — not a production-durable one. See Limitations. |
| `packages.nevo-entityframework` | [NEvo.EntityFramework](reference/packages/NEvo.EntityFramework.md) | current | Provider-independent EF Core transaction coordination, the EF transaction provider for NEvo.Transactions, and startup migrations. |
| `packages.nevo-iam` | [NEvo.Iam](reference/packages/NEvo.Iam.md) | draft | Composable Identity and Access Management: the single IamDbContext persistence and transaction boundary, audited through NEvo.Audit (log of store "nevo-iam", schema iam) with the IAM protocol rules as one write exemption; the permission catalog, roles and templates, the authorized and audited management commands and queries with anti-escalation, and the bootstrap and recovery runs. |
| `packages.nevo-iam-admin-ui` | [NEvo.Iam.AdminUi](reference/packages/NEvo.Iam.AdminUi.md) | draft | The admin console of IAM embedded in a .NET library: MapNevoIamAdminUi serves the compiled files and config.json, and AdminUiOptions tells the console where IAM and its management API are. |
| `packages.nevo-iam-identity` | [NEvo.Iam.Identity](reference/packages/NEvo.Iam.Identity.md) | draft | The identity provider of NEvo.Iam: ASP.NET Core Identity and OpenIddict on IamDbContext, authorization code with PKCE, client credentials and refresh token, token contents, sign-in, MFA and account self-service, the login pages, account and client management, protocol scope, revocation and pruning, and the production obligations of the host. |
| `packages.nevo-iam-web` | [NEvo.Iam.Web](reference/packages/NEvo.Iam.Web.md) | draft | HTTP management API of NEvo.Iam: MapNevoIam maps minimal-API endpoints over the IAM commands and queries, dispatched through NEvo messaging, with authentication required on every endpoint. |
| `packages.nevo-messaging` | [NEvo.Messaging](reference/packages/NEvo.Messaging.md) | current | Message processing pipeline: dispatch, middleware chain, handler resolution, context propagation, and opt-in inbox/outbox abstractions. The foundation every NEvo.Messaging.* extension package builds on. |
| `packages.nevo-messaging-audit` | [NEvo.Messaging.Audit](reference/packages/NEvo.Messaging.Audit.md) | current | Message-handler integration for NEvo.Audit: [Audited] handlers and AuditAllCommands become audited operations, with the message id, correlation id and causation id on every record. |
| `packages.nevo-messaging-authorization` | [NEvo.Messaging.Authorization](reference/packages/NEvo.Messaging.Authorization.md) | current | Message authorization pipeline: AuthorizationContextMiddleware (message stage 300), PermissionEnforcementMiddleware for [RequirePermission<T>] (handler stage 200), the opt-in ScopedAccessGuardMiddleware, the inbound nevo-auth-* header policy and AddMessageAuthorization. |
| `packages.nevo-messaging-cqrs` | [NEvo.Messaging.Cqrs](reference/packages/NEvo.Messaging.Cqrs.md) | current | CQRS command and query sides on top of NEvo.Messaging: Command/Query base types, ICommandHandler/IQueryHandler, ICommandDispatcher/IQueryDispatcher. |
| `packages.nevo-messaging-ddd` | [NEvo.Messaging.Ddd](reference/packages/NEvo.Messaging.Ddd.md) | current | Dispatches the domain events of an aggregate to their handlers in the transaction of the command, and publishes the integration events that mappings and mappers make of them. |
| `packages.nevo-messaging-entityframework` | [NEvo.Messaging.EntityFramework](reference/packages/NEvo.Messaging.EntityFramework.md) | current | EF transaction adapter, inbox, outbox and outbox delivery stores, registration and schema migration. |
| `packages.nevo-messaging-web` | [NEvo.Messaging.Web](reference/packages/NEvo.Messaging.Web.md) | current | HTTP transport for messaging: REST dispatch to external services, delivery of outbox events over REST, and ASP.NET Core route mapping for commands and generic message envelopes. |
| `packages.nevo-orchestrating` | [NEvo.Orchestrating](reference/packages/NEvo.Orchestrating.md) | current | Saga-style orchestration: sequential step execution with automatic reverse-order compensation on failure. Experimental and in progress — deliberately decoupled from the messaging pipeline (depends only on NEvo.Core). |
| `packages.nevo-orchestrating-entityframework` | [NEvo.Orchestrating.EntityFramework](reference/packages/NEvo.Orchestrating.EntityFramework.md) | current | EF entity shape and table configuration for orchestrator state. Does not itself implement IOrchestratorStateRepository — see Limitations. |
| `packages.nevo-transactions` | [NEvo.Transactions](reference/packages/NEvo.Transactions.md) | current | Transaction policy model, shared defaults, ITransactionalExecutor for direct execution without Messaging, and the single transaction engine (propagation, checkpoint, retry, ambient scope tree, lifecycle observers). |
| `packages.nevo-web` | [NEvo.Web](reference/packages/NEvo.Web.md) | current | HTTP client wrapper: named/configured HttpClient instances with pluggable authentication (OAuth client-credentials or none) and a REST client base. Not ASP.NET Core middleware or routing, despite the name. |
| `packages.nevo-web-authorization` | [NEvo.Web.Authorization](reference/packages/NEvo.Web.Authorization.md) | current | HTTP adapter for NEvo.Authorization: an execution identity source from HttpContext.User and nevo:perm:<id> endpoint policies (RequirePermission<T>). Despite the name, does not depend on NEvo.Web. |
| `project.known-issues` | [Known issues](project/known-issues.md) | current | Central, scannable list of confirmed defects and gaps across NEvo packages. |

