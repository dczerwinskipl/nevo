# NEvo.Audit packages and foundation refinements (DEC-22)

New framework Task from `audit.md` (DEC-22, owner decision on note 18d04d42, option (b)). It
extracts the generic audit mechanism that `iam-boundary-on-transactions` implemented inside
`src/NEvo.Iam`, and makes it a reusable set of packages. `audit.md` is the design of record.
Where `architecture.md` §7b or the api-draft NEvo.Iam outline describe the same mechanism
with IAM names, `audit.md` wins (its §9 maps every replaced type). Every semantic guarantee
approved for IAM audit stays the same, now for any audited store.

**Extract, do not rewrite.** Start from the reviewed NEvo.Iam code:
- `Operations/` (`IamOperations`, `IamRuntime`, `IamOperationEntry`, `IamMiddlewares`);
- `Outcomes/` (`IamOutcomeObserver`, `IamOutcomeClassifier`);
- `Audit/` (writers, contracts);
- `Guards/IamTransactionGuard.cs`;
- `Persistence/IamAuditRecordEntity.cs`.

Move the generic parts, rename them to the `audit.md` §6 API, and keep their tests' substance.
NEvo.Iam itself is switched over in `iam-on-audit`. This Task may leave NEvo.Iam compiling
against its own copies until then, but it must not change NEvo.Iam behaviour.

## Scope

- **Foundation refinements (`audit.md` §8; notes 105e6841, 669c8605, 118ca8b8):**
  - §8.1, in `NEvo.Transactions.Extensibility`: `ExecutionScopeOutcome.IsReplacedAttempt`
    and `ExecutionOutcomeTree.IsReplacedWork(scope, transactionId)`. `IsSuperseded` is
    unchanged;
  - §8.2: `ExecutionScopeEntries<T>` (`Attach`, `Visible`, `Innermost`, `In`) and
    `IExecutionScopeEntry.IsOpen`, thread-safe for parallel flows of one scope;
  - §8.3, in `NEvo.EntityFramework`: the coordinator's `DbTransactionInterceptor` on every
    enlisted context. While the coordinator owns the transaction, a `Begin`, `Commit` or
    `Rollback` it did not issue throws `EfTransactionGuaranteeException`. Its own calls are
    marked by a per-scope "completing" flag. This covers transactions opened directly on
    `IEfTransactionCoordinator`.
- **`NEvo.Audit` (new; refs `NEvo.Transactions`, `NEvo.Authorization`, HealthChecks
  abstractions only; never EF, ASP.NET or Messaging):**
  - `IAuditedExecutor`, `IAuditLog` (`Record`, `Current`), `AuditEvent`, `AuditOutcome`,
    `[Audited]`, `IAuditReasonCode`, the exceptions, `AuditOptions` and `AddNevoAudit`,
    exactly as §6;
  - extension points in `NEvo.Audit.Extensibility`: `IAuditStore`,
    `IAuditMetadataEnricher`, and the further ones §6 and §12 list (`IAuditChangeSink`,
    `IAuditWriteExemption`);
  - internals:
    - entries on the execution scope (§4.1, allocated before enforcement);
    - the "transaction before work" rules (A16);
    - completeness (`RequireRecords`);
    - the outcome observer and final view built on `IsReplacedWork` (§4.3);
    - rules 1–8 and reason codes;
    - the failure writer (§4.4: fresh scope, audit-only transaction, own timeout,
      reconciliation by `OperationId` and `Source`);
    - redaction with original and current classification (§4.5);
    - the counter `nevo.audit.failure_write_errors{store}` and the health check
      `nevo-audit`.
- **`NEvo.Audit.EntityFramework` (new):**
  - `AddEntityFrameworkLog<TContext>` (the log is bound to the context's transaction store
    key), `ApplyNevoAudit(schema)`, the `AuditRecord` read model, `AuditRecords()` and the
    EF `IAuditStore`;
  - the interceptors of §4.2, registered with `ConfigureDbContext`, with the accessor from
    DI:
    - change attribution;
    - automatic change events (`RecordChangesOf`, `IncludeValues`, `Exclude`,
      `RedactValuesWhen`; final keys at `SavedChanges`);
    - append-only;
    - `RequireAuditedOperation`, `AllowOutsideOperation<TExemption>`, `IgnoreChangesOf` and
      `RejectRawSql`;
  - the **ordered admission rows 1–8** of §4.2, applied at execution time (tracked saves
    and bulk DML, on every execution including a query-cache hit). Admission never relies
    on diagnostic query tags.
- **`NEvo.Messaging.Audit` (new):** `AddMessageAudit` (with `AuditAllCommands`), the
  handler-stage middlewares 150 (entry) and 460 (execution scope), and the message metadata
  enricher. Validate audited query handlers at startup (A16).
- Add the three projects and the four new test projects to `NEvo.sln`, with NuGet audit
  enabled and the repository's package conventions.
- **Samples (A15):** add `audit.md` §11 examples to the samples project
  (`NEvo.Documentation.Samples` and its tests). They build with warnings as errors.

## Tests (placement per `audit.md` §2 "Test projects")

- `NEvo.Audit.Tests` (new, in-memory test `IAuditStore`): rules 1–8 and reason codes, the
  final view under retry (A8), redaction and capture options (unit level of A19), the
  executor rows of A16, failure-write errors, counter and health (A10).
- `NEvo.Audit.EntityFramework.Tests` (new, SQLite file database): A2–A5, A9, A11, A12,
  A17–A21, A23, and **A7, direct-executor case**: a permission denial (`EnsureAsync`
  returning `Left(PermissionDeniedException)`) inside `IAuditedExecutor.ExecuteAsync` on
  the `config` store, before any change. Expect one `Denied` record (`permission-denied`,
  `Source = FinalOutcome`) with the operation's `OperationId`, written after the
  `ROLLBACK`, visible from a fresh scope, and no `Operation`-source record. The stage-200
  case of A7 is in `NEvo.Messaging.Audit.Tests`.
  - **A19 fixture (note fac1fdac):** the rename-reclassification case must classify by a
    **mutable name property with a stable primary key**. For example, `Setting` with an
    immutable `Id` key and a mutable `Name`, `RedactValuesWhen` keyed on `Name`, renamed
    `smtp.password` → `ui.note` and back in one save each. A key rename is not an EF
    modification, so the fixture must not use one.
- `NEvo.Messaging.Audit.Tests` (new): A6, A7 (stage-200 denial), stages 150/460 and the inbox duplicate, the
  metadata enricher, the messaging path of A8, the A16 handler rows.
- `NEvo.Audit.Independence.Tests` (new, pattern of `NEvo.Transactions.Independence.Tests`):
  A13.
- `NEvo.Transactions.Tests` (existing): A14 for §8.1 and §8.2.
- `NEvo.EntityFramework.Tests` (existing): A14 for §8.3 (engine-owned and coordinator-owned
  without the engine; the transaction stays usable for the coordinator to roll back).
- `NEvo.Documentation.Samples.Tests` (existing): A15.
- The existing Transactions, EntityFramework, Messaging and NEvo.Iam suites still pass.

## Docs

- New `docs/usage/audit.md` (`audit.md` §12): when to use each form, registration, the
  "every change" and "selected operations" recipes, reading the trail, guarantees and
  limits (raw SQL and bulk DML are not auto-recorded), the trust boundary for raw SQL, the
  database-permission recommendation, secret-value capture rules, the admission order and how
  to write a narrow `IAuditWriteExemption`, and why a recorded change needs an audited
  operation.
- New `docs/reference/packages/NEvo.Audit.md`, `NEvo.Audit.EntityFramework.md` and
  `NEvo.Messaging.Audit.md`.
- `docs/development/package-boundaries.md`: the three nodes and edges, and the naming rule
  (storage adapter suffix `NEvo.<Capability>.<Store>`, host-integration prefix
  `NEvo.<Host>.<Capability>`).
- `docs/development/extension-points.md`: `IAuditStore`, `IAuditMetadataEnricher`,
  `IAuditChangeSink`, `IAuditWriteExemption` and `ExecutionScopeEntries<T>`.
- `docs/development/transaction-model.md`: commit ownership (§8.3) and `IsReplacedWork`.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale
  generated indexes are an owner follow-up, not a blocker).
