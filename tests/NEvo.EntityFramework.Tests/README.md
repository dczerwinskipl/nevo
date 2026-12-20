# NEvo.EntityFramework.Tests

SQLite-based tests for `NEvo.EntityFramework` (transaction coordinator, shared-connection mode, migrations helper).

## Behaviors not verified by SQLite

SQLite cannot reproduce these production behaviors; they must be verified against SQL Server (or by dedicated integration tests):

- SQL Server locking and read-committed snapshot isolation (RCSI) behavior inside the shared local transaction, including lock duration while pre-dispatch checkpoints flush early.
- Deadlock-victim handling: real SQL Server error 1205 classification as transient and the resulting rollback/retry behavior.
- `IDENTITY` value generation for `OutboxMessage.Order` (ordering guarantees of the outbox relay).
- Enforcement of the `"nEvo"` schema for inbox/outbox tables (SQLite has no schemas).
- Real `SqlServerRetryingExecutionStrategy` fault injection: the tests use a test strategy with `RetriesOnFailure = true`, which proves single execution but not the SQL Server provider's own transient-error replay and `Suspended` handling.
