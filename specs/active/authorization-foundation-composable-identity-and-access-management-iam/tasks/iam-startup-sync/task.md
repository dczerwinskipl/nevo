# NEvo.Iam: startup synchronization when several hosts start together

Hosts that start together read the same state and insert the same rows; all but one fail to
start (DEC-27, architecture §7e "Concurrent synchronization"; owner decision 5122a385 on note
3af4d5e2). It was reproduced on SQL Server with two and four hosts. It also happens on an
existing database, when a new version adds a permission or changes a template. This Task runs
after `iam-role-concurrency`, whose SQL Server test setup it uses.

## Owner constraints (binding)

- After a **recognized** conflict, the complete catalog and system-role synchronization runs
  again against fresh persisted state. The repeats are bounded, and each uses a fresh
  transaction and persistence state.
- Atomicity, idempotency and the audit guarantees are preserved.
- No reliance on infrastructure restarts or on starting hosts one at a time.
- No provider error codes, lock hints, advisory locks or isolation changes, and no change to the
  transaction coordinator or global transaction semantics.

## Scope (`src/NEvo.Iam`, `IamCatalogSync`)

- **Bounded repeat:** at most **5 attempts** in total (an internal constant, no option), with no
  delay. Each attempt runs catalog and templates from the start, in new DI scopes, contexts and
  transactions.
- **Order of writes** in each step: read and decide everything first, then
  1. inserts, **one row per save**, in a fixed key order (the system role first, then by id). A
     new role's permission rows follow in a separate save;
  2. catalog updates, in one save that contains only them;
  3. audit records, in a last save.
- **Recognition.** An internal exception carries which save failed. The decision is made only
  after the attempt has rolled back completely:
  - a failed insert of one catalog permission, role or proposal (`DbUpdateException`) is a
    conflict only when a new read-only context finds a row with **that row's own key**. No
    other planned key is looked at;
  - `DbUpdateConcurrencyException` of the catalog-update save is always a conflict;
  - everything else is never a conflict: a new role's permission rows, the audit save, another
    error of the update save, the commit, a read, cancellation.
- **Failure of the start:** an unrecognized failure stops it at once with that error as the
  cause. After the last attempt, the cause is the database error of that attempt. The internal
  carrier is never the reported cause.
- **Concurrency tokens:** `CatalogPermission.DescriptorHash` and `Status`. No column is added, and
  the host needs no schema change.
- **Audit:** each change has exactly one success record, from the host that made it. Each lost
  attempt leaves exactly one `Failed` record: `database-error` for an insert,
  `concurrency-conflict` for an update (an internal exception with `IAuditReasonCode`). An
  Information log names the operation, the attempt and the repeat.

## Tests (`tests/NEvo.Iam.Tests`)

| # | Test | Provider |
|---|---|---|
| S1 | Two hosts, and four, start together on a fresh database → all start; one row and one success record per change; one bootstrap run; one `Failed` record per lost attempt | SQL Server, RCSI off and on |
| S2 | As S1 on an existing database: the same new permission, changed template and changed descriptor → as S1, with one proposal | SQL Server, RCSI off and on |
| S3 | No conflict: (a) the insert of B fails a constraint, and another host commits the planned key A after the rollback and before the check; (b) the audit save fails, and another host commits a planned key in the same window; (c) a failed insert whose own row does not exist afterwards; (d) a failed save of a new role's permission rows → exactly one attempt, the start fails with that error, one `Failed` record (`audit-write-failed` for (b)). Control (e): as (a), but the other host commits B itself → one repeat, and the host starts | SQL Server for (a), (b), (e); SQLite for (c), (d) |
| S4 | A conflict injected into every attempt → five attempts; the start fails with the last database error; nothing partial remains | SQLite |

- **Prove the tests first:** S1 and S2 must fail against the code without the repeat. Record the
  result in the Task's report.
- **Synchronization:** a barrier per kind of save holds every host until all have read the old
  state. It is a `SaveChangesInterceptor`, never a delay. In S3 a transaction interceptor commits
  the other host's row when the rollback has completed.
- The existing catalog, provider and bootstrap tests pass. Change an expectation only where §7e
  changes the behaviour (for example, the failure reason of a lost insert), and say which.

## Docs

- `docs/reference/packages/NEvo.Iam.md` and `docs/usage/authorization.md` (IAM section): starting
  several hosts together, the bounded repeat, and the `Failed` records of lost attempts, which
  are expected. Remove any text that describes a concurrent first start as a limitation.
  Migrations must still be complete before any host starts.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale generated
  indexes are an owner follow-up, not a blocker).
- `dotnet test tests/NEvo.Iam.Tests --filter Category=SqlServer` against a real server. Report
  which one. Skipped tests do not count as verified.
