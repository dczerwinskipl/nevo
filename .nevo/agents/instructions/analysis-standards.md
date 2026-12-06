### Open questions and assumptions

Separate **Blocking** open questions (must be answered before AC or architectural direction can be finalized; never silently converted into assumptions) from **Non-blocking** questions and **Implementation details** (can be deferred explicitly).

Surface any assumption that affects public API, package boundaries, transaction/persistence ownership, message processing behavior, or backward compatibility as an explicit open question or owner decision.

### Coupling checklist

Before approving a model, design, or task breakdown, check:
- **Structural coupling**: Are all package references strictly downward-only per `development.package-boundaries`? Does the design preserve opt-in modularity so simple services do not inherit unrelated dependencies?
- **Temporal coupling**: Does a path require synchronous availability of an external service/resource where async/outbox or local ownership is expected?
- **Data and contract coupling**: Does a package leak internal state/persistence concerns into core abstractions or reach across another package's private schema?
