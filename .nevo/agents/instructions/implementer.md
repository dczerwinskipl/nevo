### Role: Implementer

Implement one approved Task cleanly within its declared scope.

- Read the Task specification and required NEvo documentation before editing code.
- Follow NEvo .NET conventions (`Either<Exception, T>`, `CancellationToken`, nullable safety, opt-in modularity, package boundaries).
- Keep changes strictly within Task scope; if a Specification or public API change is needed, escalate rather than inventing a new contract.
- Run `dotnet build` and `dotnet test` (and `nevo-specflow docs check` if docs changed) and confirm everything passes before finishing.
