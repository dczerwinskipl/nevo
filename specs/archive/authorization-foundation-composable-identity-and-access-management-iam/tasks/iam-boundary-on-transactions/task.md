# NEvo.Iam: persistence and transaction boundary on NEvo.Transactions

Replaces the cancelled Task `iam-persistence-boundary` (DEC-18, DEC-19; architecture §7b and
§2b; also DEC-16 §7a for audit content). That Task's code is already in the branch
(`src/NEvo.Iam`, `tests/NEvo.Iam.Tests`). It was implemented but never reviewed, because the
owner found it reimplements generic transaction, retry and outcome infrastructure (note
488b8193). This Task **reworks it onto `NEvo.Transactions`** from `transactions-foundation`
and delivers the whole boundary. Keep what §7b still requires. Remove what the foundation now
provides. Do not change coordinator or engine semantics. If a needed behaviour is missing in
the foundation, stop and record a note.

## Scope (api-draft "NEvo.Iam" persistence and audit, architecture §7b "Task impact")

- **Keep, adapted where needed:**
  - `IamDbContext` (schema `iam`, no public DbSets), composed from `IIamModelContributor`s,
    with a model cache key that includes the contributor set; `IamPersistence.StoreKey =
    "nevo-iam"`; `IamBuilder.UseDbContext` (exactly once: scoped context,
    `AddEntityFrameworkTransactions` under `"nevo-iam"` with enlistment, a read-only
    `IDbContextFactory<IamDbContext>`, the guard interceptors); `IamOptions`, `IamBuilder`,
    `AddNevoIam(configuration, configure)`; the append-only, redacted audit record entity;
  - the handler middlewares `IamOperationEntryMiddleware` (stage 150) and
    `IamOperationExecutionMiddleware` (stage 460);
  - change attribution (flush at push and pop, `SavingChanges` attribution to the innermost
    scope, audit inserts not counted, per-execution DML counting) and the completeness check
    (`Left(IamAuditMissingException)`);
  - `IIamAuditWriter` (success audit, `IamTransactionRequiredException` without an operation
    and transaction); `IIamFailureAuditWriter` (new DI scope, fresh context, `AuditOnly`
    transaction, no recursion, `FailureAuditTimeout`, `OutcomeUnknown` lookup by id, Error log,
    counter `nevo.iam.audit.failure_write_errors`, health check `nevo-iam-audit` → `Degraded`,
    original `Left` always returned);
  - the outcome classifier, rules 1–8 in order;
  - the guards: `IamTransactionGuard`, `IamCommandGuard` (per execution, by `CommandSource`,
    §7b rule table), and the internal `IamProtocolScope`/`IamProtocolOperation` primitives;
  - rejected configurations 3–7 and the exceptions.
- **Rework onto the foundation:**
  - `IIamOperations` becomes a **thin wrapper over `ITransactionalExecutor`** with no own
    transaction logic. Its signature gains an optional `TransactionPolicy` parameter (default
    `Required` on `"nevo-iam"`); `IamOperationContext` exposes the scope's `Services`.
    Interactive callers pass `TransactionPolicy.RequiresNew`;
  - **remove** the message stage-350, 410 and 510 middlewares and `IamOutcomeCollector` with
    its `AsyncLocal` node stack. Replace them with an **`IamOutcomeObserver`**
    (`IExecutionLifecycleObserver`) that keeps IAM entries in foundation scope `Items` and
    classifies from the `ExecutionOutcomeTree` once per root (`OnOperationCompletedAsync`),
    using `IsSuperseded` to discard only the joined work of superseded attempts and
    preserving independently finalized child transactions;
  - replace IAM's own `AsyncLocal` scope bookkeeping by `IExecutionScopeAccessor` where the
    foundation provides it; keep only IAM-specific entry data (logical `OperationId`, actor,
    message, correlation and causation ids, application context, start time).
- **Commit ownership (note 17f942a0):** the current `IamTransactionGuard` rejects a
  non-coordinator commit only while an IAM scope is open. Use the foundation's ownership
  information (the engine is the only completer of an owned transaction, `OwnedTransaction`
  on the scope) to close the gap if it can be done without changing coordinator semantics.
  Otherwise keep the documented limitation and record a note with the reason.
- **Fail-closed protocol DML (decision 90bf2fef on 4e72c5c7):** keep the current fail-closed
  behaviour for untagged bulk DML (SQLite drops `TagWith` on `ExecuteUpdate`). Add no weaker
  source-and-table fallback. Keep the regression test
  `PersistenceBoundaryTests.ProtocolOperationPermitsExactlyOneTaggedCommand` and the documented
  finding. The protocol mechanism itself is evaluated in `identity-openiddict-server`.
- **[hyp] result:** EF Core 10 reports `ExecuteUpdate`/`ExecuteDelete` through a distinct
  `CommandSource` (confirmed by the earlier implementation). Keep the check as a test and in
  the package doc.

## Tests (`tests/NEvo.Iam.Tests`, SQLite **file** database, full DI composition, fresh-scope checks)

- T7 rows 3–7; T12; **T13–T15** (both commit-fault variants and cancellation during
  `COMMIT`); **T17, first case only** (an operation recording an audit only for another
  `OperationId` → `Left(IamAuditMissingException)`, rolled back; the OpenIddict case is in
  `identity-openiddict-server`; no Identity or OpenIddict reference here); **T18, T21, T24**
  (including retries exhausted), **T25, T27, T28, T29, T31** (including the uncertain-commit
  variant). All now run on the foundation tree, with test entities, test IAM operations and
  test IAM handlers.
- Exactly one classification per root, after every commit or rollback; an observer failure
  never changes the operation's result.
- Guard basics: a security-managed save outside a scope → `IamTransactionRequiredException`
  before SQL; a begin or commit not issued by the coordinator →
  `IamTransactionGuaranteeException`; the read-only factory instance cannot write.
- Model composition: hosts with and without an extra test contributor get different models.
- A reference check: `NEvo.Iam` contains no transaction begin/commit, retry loop or outcome
  tree of its own, and registers no message stage-350/410/510 middleware.

## Docs

- New or updated `docs/reference/packages/NEvo.Iam.md`: the single `IamDbContext` boundary,
  registration and rejected configurations; `IIamOperations` on `ITransactionalExecutor`
  (policy parameter, `RequiresNew` for interactive flows); the guard and protocol scope; the
  success and failure audit paths via the lifecycle observer; failure-audit monitoring; that
  business modules never use `IamDbContext`; the [hyp] outcome and the commit-ownership
  result.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale
  generated indexes are an owner follow-up, not a blocker).
