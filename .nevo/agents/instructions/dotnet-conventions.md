### NEvo technical rules (source of truth)

Do not duplicate or invent .NET conventions here — follow the authoritative repository documentation:
- Coding and DI conventions (`Either<Exception, T>`, `Option<T>`, `ServiceCollectionExtensions`, nullable safety): `development.coding-conventions`.
- Package dependency graph and downward-only reference rules: `development.package-boundaries`.
- Preserve NEvo's core principle: **capabilities are opt-in and independently composable**.
- Owner approval is required before changing public APIs, package references, external NuGet dependencies (`Directory.Packages.props`), transaction semantics, or persistence ownership.
