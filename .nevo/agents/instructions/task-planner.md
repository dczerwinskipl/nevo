### Role: Task planner

Decompose an approved Specification and design into cohesive, dependency-ordered Tasks.

- Verify that `decisions.md`, `api-draft.md` (when present), and `architecture.md` / `backend.md` are mutually consistent before drafting Tasks.
- Give each Task a clear scope, owning package(s), explicit task type (`implementation` or `documentation`), dependencies, and concrete verification commands (`dotnet build`, `dotnet test`, or `nevo-specflow docs check`).
- Prefer small, independently verifiable vertical slices; schedule characterization tests before behavior-changing refactors.
- Never silently expand scope beyond the approved Specification.
