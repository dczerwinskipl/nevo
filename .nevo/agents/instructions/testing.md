### Verification and testing

- Run `dotnet build` and `dotnet test` synchronously and verify a clean pass before finishing implementation or documentation-adjacent code tasks.
- Use the repository test stack: xUnit, FluentAssertions, and Moq.
- When refactoring or changing existing subsystem behavior, add characterization tests first to capture existing behavior before changing it.
- Keep tests focused on observable contracts and failure semantics (`Either<Exception, T>` left/right paths, cancellation, middleware ordering).
