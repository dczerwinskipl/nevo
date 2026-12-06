### Multi-model option analysis (`solution-options.md`)

When a change affects NEvo architecture, package boundaries, public APIs, transactions, persistence, or messaging semantics, compare at least two — typically three — genuinely distinct models:
1. **Minimal Change Model** — smallest safe change within existing structure; explicitly documents long-term maintenance or API debt risks.
2. **Incremental Framework Model** — improves the key abstraction or package boundary without full restructuring.
3. **Target Architecture Model** — cleanest long-term framework design; must justify its migration, complexity, and regression cost rather than winning on purity alone.
4. **Advanced Paradigm Model (optional)** — include only when a genuinely new paradigm (e.g., source generation, new persistence/transport abstraction, new pipeline execution model) solves a real requirement that current models handle poorly; flag paradigm adoption separately from library choice.

For every model, document:
- **Model intent**: proposed because, starting assumption, optimizes for, protects, sacrifices, keeps open, makes harder, good fit when, bad fit when.
- **AC coverage**: `Full`, `Partial`, `No`, or `Unknown` against every confirmed and draft acceptance criterion.
- **Cost & quality trade-offs**: complexity sizing (`XS`–`XXL`), coupling & package boundaries, opt-in modularity, reversibility, developer experience (DX), performance/allocation impact, testability/regression risk, and backward compatibility.
- **Agent-introduced concerns**: explicitly list any new coupling, circular dependency risk, leaky abstraction, or DI complexity introduced by the model.

### Hard boundary before the architecture gate

Before the owner approves a model at `architecture-gate`:
- Describe capabilities, boundaries, and trade-offs — **do not** write concrete C# method signatures, interface definitions, DI call chains, or implementation task breakdowns inside `solution-options.md` or `decisions.md`.
- Ask targeted, decision-oriented direction questions when the choice depends on owner priorities (e.g. delivery cost vs API cleanliness vs extensibility vs breaking-change tolerance).
- Recommend one model with an explicit decision basis and rejection rationale for every non-selected model, then stop for owner approval.

### Post-gate public API draft and reconciliation

Only after `architecture-gate` approves a model and `decisions.md` records the decision:
- Draft `api-draft.md` for the **approved model only**: package placement, public C# types/interfaces, DI registration extensions, `Either<Exception, T>` error and `CancellationToken` contracts, realistic consumer usage snippets, and breaking-change/migration notes.
- Finalize `architecture.md` and reconcile all Specification documents against `decisions.md` so no document carries unselected model assumptions or contradictions.
