### NEvo .NET engineering rules

- Target .NET 9 / C# with nullable reference types enabled; never add `!` null-forgiving suppressions without a clear comment explaining why.
- Use `LanguageExt.Core` (`Either<Exception, T>`, `Option<T>`) for fallible operations instead of throwing exceptions for expected failures.
- Keep all async APIs `async`/`await` with `CancellationToken` propagation throughout.
- Use `record` types for immutable message and data contracts.
- Preserve NEvo's core modularity principle: **capabilities are opt-in and independently composable**. A simple service must never be forced to take dependencies on messaging persistence, outbox, event sourcing, or orchestration.
- Respect downward-only package boundaries (`development.package-boundaries`); never introduce reverse or circular project references.
- Never add new external NuGet packages or change public APIs, transaction semantics, or persistence ownership without explicit owner approval.
