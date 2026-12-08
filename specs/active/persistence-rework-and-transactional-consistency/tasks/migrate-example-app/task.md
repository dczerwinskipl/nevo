# Migrate ExampleApp to the reworked persistence and transaction APIs

## Goal
Keep `examples/ExampleApp` compiling and representative (AC7, api-draft "Compatibility & migration notes").

## Scope
- `NEvo.ExampleApp.ServiceA.Api`, `ServiceB.Api`, `Identity.Api` (and any other project using affected APIs): replace `TransactionScopeMessageProcessingMiddleware` / manual inbox middleware registration with `AddTransactionalMessaging()`, `AddEntityFrameworkMessageTransactions<TDbContext>()`, `AddInbox()`, `AddOutbox()`, `AddEntityFrameworkInbox<TDbContext>()`, `AddEntityFrameworkOutbox<TDbContext>()`; remove `settings.DisableRetry = true`; update `IDbContext` imports and any `ForceSingleThread` / threading usage; adopt `[EventExecution]` where parallel was intended.
- Update the example `DbContext`s for provider-agnostic configurations (apply clustered indexes locally only if needed).

## Acceptance criteria
- `dotnet build` of the full solution including examples succeeds.

## Verification
- `dotnet build`
- `dotnet test`
