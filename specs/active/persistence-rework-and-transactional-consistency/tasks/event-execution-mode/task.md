# Explicit event execution mode and isolated parallel handlers

## Goal
Replace `ThreadingOptions` / `ForceSingleThread()` with explicit `EventExecutionMode` and give every parallel handler a fully isolated DI scope (D3.4, D7, architecture §8, api-draft "Explicit event execution mode").

## Scope
- Remove `ThreadingOptions`, `GetThreadingOptions()` and all `ForceSingleThread()` calls (inbox and `TransactionScopeMessageProcessingMiddleware` stop calling it; the latter is removed in a later Task).
- Add `EventExecutionMode`, `[EventExecution]`, `EventProcessingOptions` (`DefaultExecutionMode = Sequential`, `ForEvent<TEvent>`, `ResolveMode`, `StopOnFirstFailureWhenNonTransactional`), `AddEvents(Action<EventProcessingOptions>?)`.
- Strategies select by resolved mode instead of threading feature.
- `ParallelEventProcessingStrategy`: per handler create `AsyncServiceScope`, `CreateChildContext`, bind via `BeginScope`, mark as isolated handler scope, and resolve the **entire** handler middleware chain + handler from the handler scope; `Task.WhenAll`.
- `SequentialEventProcessingStrategy`: unchanged semantics except optional stop-on-first-failure (transactional short-circuit is added by the transactional pipeline Task).

## Acceptance criteria
- Default mode is Sequential (matches current `processing-model.md`), parallel only when configured.
- Parallel handlers get distinct scoped instances (e.g. distinct scoped service / DbContext stand-in), distinct cloned headers with preserved CorrelationId, and the parent accessor context is intact afterwards.
- No production code references `ThreadingOptions`.
- The full solution including `examples/ExampleApp` builds (examples do not reference `ThreadingOptions` today; if any example relied on parallel fan-out, it opts in via `[EventExecution(EventExecutionMode.Parallel)]`).

## Verification
- `dotnet build`
- `dotnet test`
