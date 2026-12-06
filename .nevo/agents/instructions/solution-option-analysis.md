### Multi-model option analysis (`options-analysis` in Deep Architecture)

Before proposing candidate models, check existing solutions in NEvo, .NET BCL, and current NuGet dependencies (`Directory.Packages.props`).

Propose **genuinely distinct architectural models** whose core mechanism and trade-offs differ (for example, for an Outbox: Middleware-based vs Unit of Work vs EF Core Interceptor vs Explicit Transactional API). Do not force three artificial variants that differ only by refactoring size; labels like Minimal / Incremental / Target / Advanced are optional framing examples, not a required template.

Keep the document deep in reasoning and concise in output:
- Compare models on **differentiating dimensions only** (e.g., AC coverage, implementation/migration cost, package coupling and opt-in modularity, API ergonomics/DX, reversibility, transaction/failure semantics, performance/allocations, compatibility). Omit dimensions that do not materially separate the models.
- Back every material claim with concrete repository evidence (file, type, or mechanism), marking hypotheses explicitly.
- **Non-binding API usage sketches are allowed**: when consumer ergonomics is a real differentiator between models, include short, clearly labeled non-binding C# usage snippets (e.g., comparing DI registration or call shapes). Defer exhaustive public interface definitions, full contracts, and implementation plans until `api-and-design` after `architecture-gate`.
- List agent-introduced concerns (new coupling, circularity risk, leaky abstractions, opt-in violations) explicitly.
- Ask targeted direction questions when the choice depends on owner priorities, then recommend one model with an explicit decision basis and rejection rationale for the others.

### Post-gate API & design (`api-and-design` in Deep Architecture)

Run this only after `architecture-gate` approves a model and `decisions.md` records the decision:
- Produce `architecture.md` (and `api-draft.md` whenever the change introduces or modifies public .NET APIs) strictly for the **approved model**.
- Reconcile all Specification documents against `decisions.md` so no document carries unselected model assumptions or contradictions.
- **Escalation rule**: if implementation feedback reveals that the **approved architectural model itself** is flawed (not merely an API detail within it), do not silently patch around it in `api-and-design` — report the flaw to the owner so they can trigger the manual return to `options-analysis` and re-approve at `architecture-gate`.
