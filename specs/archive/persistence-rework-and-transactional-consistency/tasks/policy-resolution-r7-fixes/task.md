# Apply R7.2–R7.5 policy-resolution clarifications

## Goal
Bring the already-implemented policy resolver and CQRS contributors in line with decisions D11 (R7.2, R7.3, R7.4, R7.5). `messaging-transaction-spi` and `cqrs-transaction-policies` are completed, so the changes land here. Resolves open notes `aa0c833c` (R7.2), `4c8f7d79` (R7.3), `73227b47` (R7.4) and `fb46d166` (R7.5).

## Scope
- **R7.2 retry resolution** (`src/NEvo.Messaging/Transactions/TransactionPolicyTypes.cs`, `TransactionPolicyResolver.cs` around the `DefaultRetryMode` uses):
  - `ResolvedTransactionPolicy.RetryMode` defaults to `TransactionRetryMode.Default`.
  - `Default` means "not specified" at every level (contributor policy, DI rule, attribute); the highest-precedence explicit `Enabled`/`Disabled` wins; only when none is explicit does `TransactionalMessagingOptions.DefaultRetryMode` apply.
  - The policy returned by the resolver never carries `Default`.
  - `NEvo.Messaging.Cqrs` contributors (`CqrsTransactionPolicyContributors.cs`) keep leaving `RetryMode` unspecified (verify; no explicit `Disabled`).
- **R7.3:** make `TransactionExecutionContext` `internal` (existing `InternalsVisibleTo` for `NEvo.Messaging.Tests` / `NEvo.Messaging.Cqrs.Tests` cover test usage). Consumers use `GetTransactionContext()` / `ITransactionContext` only.
- **R7.4 attribute conflicts** (`FindConflict`): on a single-handler `Command` / `Query<TResult>`, only two explicit, different values conflict. `IsolationLevel.Unspecified`, `StoreKey = null` and `Retry = Default` on one side take the other side's explicit value (merge). `Propagation` always counts as explicit. The `TransactionConfigurationException` names the conflicting properties.
- **R7.5 sequential handler baseline** (`ResolveHandlerPolicy`): the sequential-event handler baseline is `Supports` (relative to the boundary the event resolved), not `DefaultSequentialEventPropagation`. `DefaultSequentialEventPropagation` applies only at the message boundary. Handler DI rules and handler `[Transactional]` still override it. Parallel baseline unchanged.
- Update existing tests in `tests/NEvo.Messaging.Tests/Transactions/TransactionPolicyResolverTests.cs` and `tests/NEvo.Messaging.Cqrs.Tests` that pinned interim behavior.

## Acceptance criteria (unit tests, fake provider where needed)
- R7.2: contributor explicit `Disabled` overrides `DefaultRetryMode = Enabled`; attribute `Enabled` overrides a contributor `Disabled`; all-unspecified falls back to `DefaultRetryMode`; resolved policy is never `Default`.
- R7.3: reflection/public-API test asserting `TransactionExecutionContext` is not public.
- R7.4: `Unspecified` vs explicit isolation, `null` vs `"A"` store key, `Default` vs `Enabled` retry merge without conflict (merged value asserted); two different explicit values conflict and the exception names the property.
- R7.5: handlers of a sequential event resolved to `Suppress` (attribute or rule) run non-transactionally; handlers of a `Required` event join it; a handler `[Transactional(RequiresNew)]` still overrides.
- `NEvo.Messaging` / `NEvo.Messaging.Cqrs` keep zero EF references; the full solution including `examples/ExampleApp` builds.

## Verification
- `dotnet build`
- `dotnet test`
