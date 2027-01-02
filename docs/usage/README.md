---
id: docs.usage-readme
type: hub
title: NEvo usage guides
status: current
summary: >
  Consumer documentation entry point — task-oriented guides for building a service on
  top of NEvo, from a first working dispatch to authorization, persistence, and
  cross-service messaging.
---

# NEvo usage guides

This is the entry point for **consumers** — building a service on top of NEvo. Each
guide starts from a concrete goal, states prerequisites, and ends in a working result.
For "what does this package actually provide" reference material, see
`docs/reference/packages/`. For subsystem internals and maintainer-facing concerns, see
`docs/development/`.

## Where to start

New to NEvo: [Installation](installation.md), then [Quick start](quick-start.md).
Already have a working dispatch: pick the guide below matching what you're adding next.

| Guide | Covers |
|---|---|
| [Installation](installation.md) | Referencing NEvo packages in a new project (no NuGet feed exists yet). |
| [Quick start](quick-start.md) | Minimal working setup with `NEvo.Core` + `NEvo.Messaging`, dispatching a first message. |
| [Choosing packages](choosing-packages.md) | Which packages to reference for a given use case (single-service, cross-service, authorization, persistence, orchestration, event sourcing). |
| [Commands](commands.md) | Writing and dispatching a command handler via `NEvo.Messaging.Cqrs`. |
| [Repeatable operations](repeatable-operations.md) | Opt-in at-most-once user commands with entity versions, scope bindings, audit and HTTP recovery codes. |
| [Events](events.md) | Publishing an event and handling it with multiple independent handlers. |
| [Domain-driven design](domain-driven-design.md) | Aggregates, domain events and the integration events made from them, typed ids, and when not to use any of it. |
| [Application modules](application-modules.md) | Adding a module to an application: its screens, how they are hosted, how it is connected to the host, and a module that only keeps data. |
| [Cross-service messaging](cross-service-messaging.md) | Dispatching a command to another service over REST. |
| [Inbox/outbox](inbox-outbox.md) | Idempotent processing, transactional publish and delivery of the outbox. |
| [Authorization](authorization.md) | Permissions, message and data checks, authorized queries, local roles and embedded IAM. |
| [Transactional execution](transactional-execution.md) | Running application code in a transaction, without or together with Messaging. |
| [Audit](audit.md) | An append-only audit trail of operations and entity changes. |
| [IAM security and deployment](iam-security-and-deployment.md) | The security model of embedded IAM and the host's production checklist. |
| [IAM login pages](iam-login-pages.md) | The login pages of embedded IAM: the default ones, another name, logo and color, or a template of your own. |
| [Event Sourcing](event-sourcing.md) | Modeling an aggregate, choosing a command-handling level, authorization, optimistic concurrency, and reading state back through Query, with `NEvo.Ddd.EventSourcing`. |
| [Troubleshooting](troubleshooting.md) | Common failure patterns and where to look, by symptom. |
| [Booking system walkthrough](example-app-walkthrough.md) | `examples/BookingSystem` as a monolith and as three services: what a split costs, what a failure does, command or event. |

## See also

- `docs/reference/packages/classification.md` — which package does what.
- `docs/project/known-issues.md` — confirmed defects and gaps referenced throughout
  these guides.
