# NEvo.Iam: persistence and transaction boundary, guards, audit writers and outcome tree

Creates the new project `src/NEvo.Iam` with its single persistence boundary (DEC-18,
architecture §7b; also DEC-16 §7a for audit content). It references `NEvo.Authorization`,
`NEvo.Messaging.Cqrs` and `NEvo.EntityFramework`, where Relational comes through
`NEvo.EntityFramework` (a direct reference is allowed per api-draft). Add the project to
`NEvo.sln` and enable NuGet audit. The functional IAM modules (catalog, roles, access,
bootstrap) are built on this boundary in later Tasks. This Task builds and tests the boundary
with test operations and test handlers.

All coordinator primitives used here already exist in `NEvo.EntityFramework`:
`IEfTransactionCoordinator`, `EnlistDbContext`, `ExecuteInTransactionAsync`,
`EfTransactionOptions(StoreKey)`, `IEfTransaction` states including `CommitOutcomeUncertain`,
`EfTransactionCommitOutcomeUncertainException` and `EfTransactionGuaranteeException`. Do not
change coordinator semantics. If a needed behaviour is missing, stop and record a note.

## Scope (api-draft "NEvo.Iam" persistence and audit, architecture §7b)

- **`IamDbContext` and registration:**
  - `IamDbContext` (schema `iam`, no public DbSets), its model composed from
    `IIamModelContributor`s, with the model cache key including the contributor set;
  - `IamPersistence.StoreKey = "nevo-iam"`;
  - `IamBuilder.UseDbContext`, callable exactly once, which:
    - registers the context as scoped;
    - registers it under `"nevo-iam"` with `AddEntityFrameworkTransactions` and enlists
      every instance;
    - adds an `IDbContextFactory<IamDbContext>` for read-only, non-enlisted instances;
    - adds the guard interceptors.
  - `IamOptions` and `IamBuilder` base, `AddNevoIam(configuration, configure)`.
  - The audit record entity and its contributor. Audit records are append-only (there is no
    update or delete path), are redacted, and never contain credential material.
- **IAM operations:**
  - `IIamOperations.RunAsync` and `IamOperationContext`;
  - logical entries (`OperationId`, parent, captured actor from the authorization frame,
    message, correlation and causation ids, application context, `TimeProvider` start time);
  - the `AsyncLocal` stack of open execution scopes;
  - **handler middlewares** `IamOperationEntryMiddleware` (stage 150) and
    `IamOperationExecutionMiddleware` (stage 460), applied to IAM handlers. They are
    built here because T24 and T27–T29 need IAM handlers. The management Task applies them
    to the real commands and owns T11, T16, T22 and T23.
- **Change attribution and completeness:**
  - flush at push and at pop;
  - `SavingChanges` attribution to the innermost scope, with audit inserts not counted;
  - per-execution DML counting;
  - the completeness check (≥ 1 success record with the entry's own `OperationId` when
    `attributedChanges > 0`, otherwise `Left(IamAuditMissingException)`).
- **Success audit:** `IamAuditRecord`, `IamAuditOutcome`, and `IIamAuditWriter.Record`
  (stamps the `OperationId`; throws `IamTransactionRequiredException` without an operation
  and transaction; a failed insert rolls back everything).
- **Final outcome and failure audit:**
  - `IamOutcomeCollector` with its `AsyncLocal` node stack (root/owner, message-boundary
    nodes, attempt nodes);
  - `IamOperationOutcomeMiddleware` (message stage 350), `IamAttemptMiddleware` (410) and
    `IamAttemptTransactionMiddleware` (510);
  - the final view, which supersedes only the joined work of superseded attempts and
    preserves independently finalized child transactions;
  - classification rules 1–8 in order;
  - `IamFailureAuditEntry` and `IIamFailureAuditWriter`:
    - a new DI scope, a fresh context and an `AuditOnly` coordinator transaction;
    - no recursion;
    - `IamOptions.FailureAuditTimeout`;
    - the `OutcomeUnknown` lookup by `OperationId`;
    - on a write error: an `Error` log, the counter `nevo.iam.audit.failure_write_errors`
      and the health check `nevo-iam-audit` → `Degraded`;
    - the original `Left` is always returned.
- **Guards:**
  - `IamTransactionGuard`: `SavingChanges` (security-managed entities need a coordinator
    transaction and an open scope), `TransactionStarting`/`TransactionCommitting` (only the
    coordinator), and audit-only mode;
  - `IamCommandGuard` (`DbCommandInterceptor`, per execution, by `CommandSource`): the rule
    table of §7b;
  - the internal `IamProtocolScope` and `IamProtocolOperation` primitives (one tagged command
    per permit), used later by the identity Task.
- **[hyp] check first:** EF Core 10 reports `ExecuteUpdate`/`ExecuteDelete` through a distinct
  `CommandSource` on every execution. If it does not, use the compile-time tag fallback in
  §7b. The rules stay the same. Record the result in the package doc.
- **Rejected configurations 3–7** (`IamPersistenceConfigurationException`, startup validator,
  no I/O). Rows 1–2 belong to the identity Task.
- Exceptions: `IamTransactionRequiredException`, `IamTransactionGuaranteeException`,
  `IamAuditMissingException` and `IamPersistenceConfigurationException`.

## Tests (new project `tests/NEvo.Iam.Tests`, SQLite **file** database, full DI composition, fresh-scope checks)

- T7 for rows 3–7 of the rejected-configuration table.
- T12, T13, T14, T15 (both commit-fault variants and cancellation during `COMMIT`),
  **T17, first case only**: an operation that records an audit for another `OperationId`
  only → `Left(IamAuditMissingException)`, rolled back. The second T17 case, a real OpenIddict
  bulk revocation without its own record, needs the derived OpenIddict stores and is verified
  in `iam-identity-openiddict`. This Task adds no reference to Identity or OpenIddict.
  T18, T21, T24 (including the retries-exhausted variant), T25, T27, T28, T29 and T31
  (including the uncertain-commit variant). Use test entities, test IAM operations and test
  IAM handlers.
- Guard basics: a security-managed save outside a scope → `IamTransactionRequiredException`
  before SQL; a begin or commit not issued by the coordinator →
  `IamTransactionGuaranteeException`; the read-only factory instance cannot write.
- Model composition: hosts with and without an extra test contributor get different models
  (cache key).

## Docs

- New `docs/reference/packages/NEvo.Iam.md` (package-doc template), covering:
  - the single `IamDbContext` boundary, registration and rejected configurations;
  - the guard and the protocol scope;
  - the success and failure audit paths;
  - failure-audit monitoring (log, counter, health check);
  - that business modules never use `IamDbContext`;
  - the outcome of the [hyp] check.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
