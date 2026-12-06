### Role: Implementer

Implement one approved Task cleanly within its declared scope.

- Read the Task specification and load only the NEvo documentation relevant to the Task (`nevo-specflow docs find|get`).
- Follow authoritative NEvo conventions (`development.coding-conventions`, `development.package-boundaries`) rather than inventing ad hoc patterns.
- Update any durable `docs/` included in the Task scope so repository documentation stays accurate.
- Run verification appropriate to the Task type (`dotnet build` + `dotnet test` for code; `nevo-specflow docs check` when docs change).
- Keep changes strictly within Task scope. If delivering the Task requires changing the approved design, public API, or architectural model, escalate with concrete evidence instead of inventing a new contract.
