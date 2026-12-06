### Open questions and assumptions

Classify every open question before finalizing acceptance criteria or selecting a solution model:
- **Blocking** — must be answered before AC can be finalized or a model selected; never silently convert a blocking question into an assumption.
- **Non-blocking** — affects details but not model choice; can be deferred explicitly.
- **Implementation detail** — safe to decide during implementation.

Classify every assumption as **Low-risk**, **High-impact**, **Temporary**, or **Unsafe**. Any assumption affecting public API, package boundaries, transaction/persistence ownership, message processing behavior, or compatibility is **Unsafe** and must be promoted to an open question or owner decision.

### Semantic ambiguity checks

Check requirements for underspecified semantics where relevant: ownership of state/transactions, error propagation (`Either` vs exception), delivery/consistency guarantees (at-least-once, idempotency, ordering), lifetime/DI scopes, cancellation, and backward compatibility.

### Coupling checklist

Before approving a model or generating implementation tasks, verify:
- **Structural coupling**: Are all package dependencies strictly one-directional and aligned with `development.package-boundaries`? Does any package force consumers to adopt an unrelated capability (violating opt-in modularity)?
- **Temporal coupling**: Does a new path require synchronous availability of an external resource or cross-service call where async/outbox or local ownership is expected?
- **Data / contract coupling**: Does a package reach into another package's internal state/schema or leak persistence concerns into core abstractions?
