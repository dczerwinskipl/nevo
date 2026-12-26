# NEvo.Transactions: shared transactional execution foundation

Framework Task (owner decision 0a3e2937 on 488b8193; DEC-19, DEC-20, DEC-21 closure rules;
architecture §2b; api-draft "NEvo.Transactions" and "Consumer usage examples" §5–§7). It has
**no IAM dependency** and runs before `iam-boundary-on-transactions`.

Messaging and direct application code get **one** implementation of the transaction-boundary
mechanics, through **one** policy model (`TransactionPolicy`), **one** set of defaults
(`TransactionalOptions`) and **one** ambient transaction. Direct execution needs no
`IMessageContext` and no `NEvo.Messaging` reference. `IEfTransactionCoordinator` stays the
**only** coordinator and its semantics do not change.

## Scope

- **New project `src/NEvo.Transactions`** (refs `NEvo.Core` and the DI, logging and options
  abstractions only). Add it to `NEvo.sln`, enable NuGet audit, follow the package-doc and
  csproj conventions.
- **Moves (same members, new namespaces; DEC-12 allows the break):**
  - from `src/NEvo.Messaging/Transactions`: `ITransactionProvider`, `ITransactionBoundary`,
    `ITransactionContext`, `TransactionOptions`, `TransactionPropagation`,
    `TransactionCompletionState`, `TransactionRetryMode`, and the
    `TransactionConfiguration`/`Guarantee`/`Aborted`/`CommitOutcomeUncertain` exceptions;
  - `ResolvedTransactionPolicy` → **`TransactionPolicy`** (same four members and semantics).
    `IMessageTransactionPolicyContributor` returns it; `TransactionalAttribute.ToPolicy()`
    produces it;
  - the shared defaults (`DefaultIsolationLevel`, `DefaultStoreKey`, `DefaultRetryMode`,
    `Retry`) and `TransactionRetryOptions` → `TransactionalOptions`.
    `TransactionalMessagingOptions` keeps its message-specific members and **forwards** the
    four shared properties to the single `TransactionalOptions` instance;
  - `TransactionBoundaryRunner` and the propagation dispatch of the message and handler
    middlewares → one internal **transaction engine** parameterized by an execution host;
  - the retry loop of `TransactionRetryMessageProcessingMiddleware` → the engine (retry only
    after `RolledBack` with a transient failure, only for the owner). The per-attempt child
    message context, DI scope and inbox interplay stay in Messaging as its host;
  - `EfMessagingTransactionProvider` and `EfTransactionExceptionMapper` →
    `NEvo.EntityFramework` as `EfTransactionProvider`. `AddEntityFrameworkTransactions<T>()`
    also registers the provider and the executor; `AddEntityFrameworkMessageTransactions<T>()`
    stays as a forwarding call.
- **Namespaces (DEC-21 audiences):** application types in `NEvo.Transactions`; extension
  points (`ITransactionProvider`, `ITransactionBoundary`, `ITransactionContext`,
  `TransactionOptions`, `TransactionCompletionState`, `IExecutionScope`,
  `IExecutionScopeAccessor`, `ExecutionItems`, `IExecutionLifecycleObserver` and its records,
  `ExecutionOutcomeTree`) in `NEvo.Transactions.Extensibility`, exactly as the api-draft table.
- **One ambient transaction:** the engine's execution scope tree (one internal `AsyncLocal`)
  is the only holder. `context.GetTransactionContext()` and the injectable
  `ITransactionContext` are views of it. Remove the internal per-message
  `TransactionExecutionContext` feature.
- **`ITransactionalExecutor`**, the four `ExecuteAsync` overloads of §2b:
  - **closure** (`ExecuteAsync(work)` / `(policy, work)`): runs in the caller's DI scope;
    `Required` (default) and `Supports` only; **never retried** (the global
    `DefaultRetryMode` does not apply); an explicit `RequiresNew`, `Suppress` or
    `RetryMode.Enabled` throws `ArgumentException` at the call, before any work, in every
    context; joining a transaction owned by another DI scope → `Left(TransactionGuaranteeException)`;
  - **service-resolved** (`ExecuteAsync<TService, T>`): all four propagations; `TService`
    resolved from the scope the engine chose (owner scope, isolated scope, fresh scope per
    retry attempt); retried per explicit policy or global default.
  - shared semantics of §2b "Semantics": default `Required`, join/open/isolate/run-without,
    strict AbortOnly, store/isolation mismatch, missing provider, cancellation before and
    during `COMMIT`, thrown exceptions returned as `Left`.
- **Registration:** `AddTransactionalExecution(Action<TransactionalOptions>?)` (idempotent);
  `AddEntityFrameworkTransactions<TDbContext>(storeKey?)` calls it; `AddTransactionalMessaging`
  calls it and installs the adapters, with no second engine or defaults.
- **Messaging adapters:** message stage 500 and event-handler stage 300 resolve the policy as
  today and call the engine through the Messaging host. Stage 400 opens the chain's
  `Operation` scope and hands the retry loop to the engine. Nested execution, ownership,
  propagation, the parallel restrictions, `IsolatedHandler` failures, inbox ordering and the
  retry rules do not change.
- **Execution lifecycle (library extension point):** `IExecutionScopeAccessor.Current`,
  `IExecutionScope.Items`, the `Operation` and `Attempt` scope kinds, and
  `IExecutionLifecycleObserver` with `OnTransactionCompletedAsync`, `OnAttemptCompletedAsync`
  (`WillRetry`) and `OnOperationCompletedAsync` (exactly once per root, immutable
  `ExecutionOutcomeTree`, `IsSuperseded`). Observers run sequentially after the root's
  transactions finished, with `CancellationToken.None`; their exceptions are logged and never
  change the result. No public attempt API.
- **Update every repository reference** to the moved and renamed types: `src` (including
  `NEvo.Messaging.Authorization`, `NEvo.Messaging.Cqrs`, `NEvo.Messaging.EntityFramework`,
  `NEvo.Orchestrating*`, `NEvo.Ddd.EventSourcing`, and `NEvo.Iam` as it is today, which must
  keep compiling; its rework is `iam-boundary-on-transactions`), `tests`, and `examples`.
- **Documentation samples project (F11, first part):** create
  `samples/NEvo.Documentation.Samples` (or a `tests` project if the repository conventions
  require it; add it to `NEvo.sln`), built with nullable enabled and warnings as errors against
  the real packages. This Task adds api-draft example **§5** (`InvoiceService`,
  `LoginAuditService`, `StockReservation`, `ReservationJob`) and the `Common` registration of
  §7, with exactly the §0 pieces §5 needs: `Invoice`, `ShopDbContext`, the `CreateInvoices`
  permission and `InvoiceTarget` with its binding, plus an `IAuditLog` test implementation.
  §5 compiles against the authorization API that exists today
  (`authorizer.For<P>().EnsureAsync`). The samples registration in this slice is an interim,
  buildable one: `Common` plus `AddNevoAuthorization` with local roles and **no**
  `AddHttpIdentity`, `RequirePermission` or IAM calls, so it does not wait for
  `web-authorization-http-identity`.
  - **§6 is not in this slice.** Its `InvoiceImport` dispatches `CreateInvoice`, which the
    later §0–§4 slice declares, so `authorization-consumer-api` adds §6 and its runtime check.
    The composition behaviour of §6 is still verified here by F4 with test messages.
  - `authorization-consumer-api` adds §0–§4, §6 and the local-roles registration;
    `reference-example-iam` adds the embedded-IAM registration. The examples may be split into
    files but keep the api-draft code.

## Tests

- **F1:** the existing Messaging transaction, retry, inbox and outbox suites pass, with only
  namespace and type-name updates.
- **F2–F8 and F10** exactly as the §2b verification table: equivalence matrix (each
  propagation × active/no transaction × retry on/off), ownership and strict AbortOnly,
  composition in both directions (including the inner `Left`), rollback and cancellation,
  **F6** (join mismatch, missing provider, closure `ArgumentException` for `RequiresNew`,
  `Suppress` and `RetryMode.Enabled` with and without an active transaction, closure with
  global `DefaultRetryMode = Enabled` and a transient failure → one attempt and `Left`,
  closure joining another scope's transaction → `Left(TransactionGuaranteeException)`, the
  service-resolved form retrying in fresh scopes), defaults and policy equality, lifecycle
  observation on both paths (an observer that throws changes nothing), single coordinator and
  single engine.
- **F9:** a test project that references only `NEvo.Transactions` and `NEvo.EntityFramework`
  (SQLite) runs direct execution including retry, asserting no `NEvo.Messaging` assembly is
  loaded.
- **F11 (this Task's part):** the samples project (§5, `Common`, interim registration) builds
  with warnings as errors; §5 runs on SQLite: the closure `CreateAsync` commits one invoice,
  `RecordFailedLoginAsync` with `RequiresNew` survives an outer rollback, and `ReservationJob`
  retries a transient failure in a fresh scope.

## Docs

- `docs/development/transaction-model.md`: rewritten around `NEvo.Transactions` (one engine
  and policy model, convention defaults, closure vs service-resolved choice rule, composition
  in both directions, retry in the engine, the lifecycle observer as a library extension
  point). Reference the compiled samples, not copied snippets.
- New `docs/reference/packages/NEvo.Transactions.md`; update `NEvo.EntityFramework.md`,
  `NEvo.Messaging.md` and `NEvo.Messaging.EntityFramework.md` (provider move, registration).
- `docs/development/package-boundaries.md`: the `NEvo.Transactions` node and edges.
- `docs/development/extension-points.md`: `IExecutionLifecycleObserver`, `ITransactionProvider`.

## Verification

- `dotnet build NEvo.sln` (the samples csproj sets `TreatWarningsAsErrors` and `Nullable`),
  `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale generated indexes are an owner
  follow-up, not a blocker).
- Search the repository for `ResolvedTransactionPolicy`, `EfMessagingTransactionProvider` and
  `NEvo.Messaging.Transactions.ITransactionProvider`; none remain outside Specifications.
