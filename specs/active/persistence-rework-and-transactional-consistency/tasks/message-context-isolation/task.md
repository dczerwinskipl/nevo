# Scoped message context isolation (BeginScope and CreateChildContext)

## Goal
Fix the `MessageContextAccessor` AsyncLocal clearing defect and add isolated child contexts (architecture §3, D7).

## Scope
- `IMessageContextAccessor.BeginScope(IMessageContext)`: pushes a new holder without mutating parent/sibling holders; restores on `Dispose`. Setter semantics must no longer clear a parent's holder seen by concurrent tasks.
- `IMessageContext.CreateChildContext(IServiceProvider)` + `MessageContext` implementation: new `MessageContextHeaders` copy (CorrelationId, CausationId, custom headers), `ServiceProvider` bound to the child scope, non-transactional features copied, transaction execution feature excluded. Internal "isolated handler scope" marker support (used later by parallel strategy / `TransactionHandlerMiddleware`).
- Update the accessor characterization test to the fixed behavior.

## Acceptance criteria
- Concurrent child scopes (`Task.WhenAll`) each see their own context; parent context intact after children complete.
- Child header mutation does not affect parent headers.
- Child context excludes parent transaction feature (verified once the feature type exists — leave an extensible exclusion mechanism and test with a marker feature).

## Verification
- `dotnet build`
- `dotnet test`
