# NEvo.Iam on NEvo.Audit

New Task from `audit.md` §9 and §12 (DEC-22). NEvo.Iam becomes the first consumer of
`NEvo.Audit`, `NEvo.Audit.EntityFramework` and `NEvo.Messaging.Audit` from
`audit-foundation`. It removes the code that moved there and keeps only the IAM rules. The
guarantees of `iam-boundary-on-transactions` do not change. Only the names do, where §9 says
so.

## Scope

- **References:** add the three audit packages to `src/NEvo.Iam`.
- **IAM keeps (§9):**
  - the `"nevo-iam"` log registration;
  - `ApplyNevoAudit(schema: "iam")` inside `IamDbContext`;
  - `RequireAuditedOperation()` and `RejectRawSql()`;
  - `IgnoreChangesOf` for the OpenIddict protocol-state entities (admits nothing);
  - no `RecordChangesOf`;
  - read-only `IamDbContext` instances and startup rows 1–7;
  - IAM operation names and its `Denied` business events through `IAuditLog.Record`;
  - the IAM exceptions implementing `IAuditReasonCode`;
  - the IAM audit queries over `AuditRecords()` with IAM permissions, where they exist.
- **The protocol rules as one exemption**, `AllowOutsideOperation<IamProtocolExemption>()`
  (`IamProtocolExemption : IAuditWriteExemption`, admission row 7). It replaces
  `IamCommandGuard` and the protocol-scope `SavingChanges` exception, so one admission
  decision covers both rule sets:
  - `AllowsSave` holds only inside `IamProtocolScope`, and only when every pending entry is
    an OpenIddict token or authorization entity;
  - `AllowsCommand` holds only for `ExecuteUpdate`/`ExecuteDelete` inside an active, unused
    `IamProtocolOperation` that the command matches, and consumes the single-use permit;
  - the matching stays IAM's approved rule and **stays fail-closed**: today it is the
    leading tag, so a tagged `ExecuteUpdate` on SQLite is rejected. Per owner decision
    90bf2fef (note 4e72c5c7), only `identity-server` may replace the matching. Do not add a
    fallback here.
- **Remove the replaced types** (the §9 "Replaced types" table):
  - `IIamOperations` and `IamOperationContext` → `IAuditedExecutor` and `IAuditLog.Current`;
  - `IIamAuditWriter` and `IamAuditRecord` → `IAuditLog` and `AuditEvent`;
  - `IamAuditOutcome` → `AuditOutcome`;
  - `IamFailureAuditEntry`, `IIamFailureAuditWriter`, `IamOutcomeObserver`,
    `IamOutcomeClassifier`, `IamRuntime`, `IamOperationEntry`, `IamScopes` and the
    stage-150/460 middlewares → NEvo.Audit and NEvo.Messaging.Audit;
  - `IamAuditRecordEntity` → `AuditRecord` (no data migration, DEC-12);
  - `IamTransactionGuard` → the NEvo.Audit.EntityFramework interceptors;
  - `IamCommandGuard` → `IamProtocolExemption`;
  - `IamTransactionOwnershipGuard` → the NEvo.EntityFramework commit-ownership interceptor;
  - the health check and counter → `nevo-audit` and `nevo.audit.failure_write_errors{store}`;
  - `IamOptions.FailureAuditTimeout` and `ApplicationSource` → `AuditOptions`, which IAM sets
    when unset.
- Remove `IamDbContext.ScopeAccessor` (the interceptors get the accessor from DI).

## Tests (`tests/NEvo.Iam.Tests`, SQLite file database)

- **A1:** the IAM suite T1–T31 that exists so far (from `iam-boundary-on-transactions`),
  re-pointed at the NEvo.Audit names, passes unchanged in substance. Admission rejections
  expect `AuditOperationRequiredException` (rows 5 and 8) or `AuditConfigurationException`
  (rows 1–3) instead of `IamTransactionRequiredException`/`IamTransactionGuaranteeException`.
- **A22** to the extent possible without the OpenIddict server, both rule sets installed:
  - under protocol scope, a `SaveChanges` updating an Identity-like or management entity is
    rejected before SQL;
  - an untagged or mismatched command is rejected;
  - a second command under a used permit is rejected;
  - a denied management command persists one `Denied` `FinalOutcome` record in schema
    `iam`.
  The real OpenIddict issuance, pruning and revocation rows of A22 are verified in
  `identity-server`.
- Keep the regression test for the fail-closed tagged `ExecuteUpdate` on SQLite.
- A reference check: NEvo.Iam contains none of the removed types and no second admission
  interceptor on `IamDbContext`.

## Docs

- `docs/reference/packages/NEvo.Iam.md`: the audit section points to NEvo.Audit and keeps
  only the IAM rules (the exemption, the protocol scope, the log registration, the
  monitoring names).

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale
  generated indexes are an owner follow-up, not a blocker).
