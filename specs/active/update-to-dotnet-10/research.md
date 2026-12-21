# Research

## Questions

What could escape a solution-only upgrade? Which newer language and runtime features could reduce complexity without changing behavior?

## Sources

- Repository baseline at requirements handoff, including `NEvo.sln`, tracked project files, `Directory.Build.props`, `Directory.Packages.props`, `global.json` and `.github/workflows/dotnet.yml`.
- NEvo documentation IDs `development.architecture-overview`, `development.local-setup` and `development.testing`. ExampleApp orchestration sources in AppHost/Program.cs and ServiceDefaults/Extensions.cs establish actual startup scope.
- Language and runtime references for implementation verification include [C# 14 features](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-14) and [.NET 10 AsyncEnumerable](https://learn.microsoft.com/en-us/dotnet/api/system.linq.asyncenumerable?view=net-10.0).

## Findings

The SDK pin already selects 10.0.201 with latestPatch. The architecture guide describes .NET 9, consistent with the shared target. CI requests 9.0.x. Local setup still prescribes the Aspire workload and suggests all services launch together. AppHost actually starts three APIs and SQL Server. Correct those instructions against the verified launch procedure.

At baseline there are 29 tracked C# projects. The extra event-sourcing test project outside the solution has an explicit target and inline package versions under central version management. Check both during standalone restore. The similarly named solution project cannot establish success for this file.

The following proposals are unapproved. They describe source inspection, with verification still to perform.

### C# 14 generic type names

In `tests/NEvo.Ddd.EventSourcing.Tests/Deciding/AggregateDeciderParameterInjectionTests.cs:208`, the assertion uses `nameof(ICurrentUser<Guid, User<Guid>>)` solely for the interface name. Consider `nameof(ICurrentUser<,>)` to remove irrelevant concrete types from the assertion. Keep the actual DI registration closed. The risk is obscuring an expectation about a specific constructed type. Confirm the test still checks the intended missing capability diagnostic and run the event-sourcing suite.

### Platform async LINQ

`src/NEvo.Core/NEvo.Core.csproj` brings in System.Linq.Async 6.0.1. In `src/NEvo.Messaging/Events/SequentialEventProcessingStrategy.cs`, HandleAsync materializes an async iterator with ToListAsync(cancellationToken). Evaluate using the .NET 10 implementation directly and retiring the extra package if all usages are covered. This could remove a dependency and overlapping extension methods while retaining the existing call.

Audit the resolved graph and other operators first. Check for ambiguity, missing overloads and reliance on transitive APIs. Verify handler order, cancellation and early exit on rollback or configured first failure with messaging tests. Distinguish required compilation fixes from optional dependency removal. Record any unavoidable migration fix separately.
