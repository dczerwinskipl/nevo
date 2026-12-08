# CQRS transaction policy defaults

## Goal
Integrate `Command` (Required) and `Query<TResult>` (Supports) defaults with the messaging policy model while staying EF-free (D2, D4, api-draft §3).

## Scope
- `NEvo.Messaging.Cqrs`: `IQuery : IMessage` marker implemented by `Query<TResult>`; `CqrsTransactionPolicyOptions`; `ConfigureCqrs(...)` extension using `GetOrAddExtension<CqrsTransactionPolicyOptions>()`; `IMessageTransactionPolicyContributor` implementations registered via `TryAddEnumerable` in `AddCommands()` / `AddQueries()` (harmless without `AddTransactionalMessaging()`).
- Tests in `tests/NEvo.Messaging.Cqrs.Tests` (fake provider): standalone query creates no transaction; query nested in a command joins; command defaults to Required; `ConfigureCqrs` overrides; registration idempotency; zero EF references.

## Acceptance criteria
- AC4 (query/command default part) and AC6 (Cqrs without EF) met.

## Verification
- `dotnet build`
- `dotnet test`
