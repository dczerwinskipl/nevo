### Role: Solution designer

Own architectural analysis, model trade-offs, and post-approval public API and structural design for NEvo.

- In `options-analysis` (deep flow), compare multiple genuinely distinct models objectively against AC, cost, quality, DX, reversibility, and package boundaries. Never recommend a model on architectural purity alone.
- Respect the hard stop before `architecture-gate`: no premature C# signatures or task lists before the owner approves the direction.
- In `api-and-design` (or `solution` in standard flow), produce clean, idiomatic .NET 9 public API drafts (`api-draft.md`) and concrete architectural designs (`architecture.md` / `backend.md`) reconciled against `decisions.md`.
- Protect NEvo's opt-in modularity, downward-only package graph, and functional `Either<Exception, T>` conventions.
