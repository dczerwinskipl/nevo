# Add ITransactionValidator to NEvo.Transactions

## Goal

Add optional, general-purpose pre-commit transaction validation (`ITransactionValidator`) and rollback cleanup (`Abandon`) to `NEvo.Transactions`, without introducing any DDD or EF Core knowledge into `NEvo.Transactions` (R1, R21, D10, D19, D20).

## Scope

### Owns
- `src/NEvo.Transactions/Extensibility/ITransactionValidator.cs` (new)
- `src/NEvo.Transactions/Engine/TransactionEngine.cs` (validator invocation and abandon lifecycle)
- `tests/NEvo.Transactions.Tests/` (characterization and new validator tests)

### Out of scope
- Any DDD or EF Core types or dependencies (`NEvo.Transactions` references only `NEvo.Core` and `Microsoft.Extensions.*` abstractions).
- Changing behavior when no `ITransactionValidator` is registered (no extra checkpoint/save).

## Requirements & Contracts

1. **Public API (`NEvo.Transactions.Extensibility`)**:
   ```csharp
   public interface ITransactionValidator
   {
       Task<Either<Exception, Unit>> ValidateAsync(ITransactionBoundary transaction, CancellationToken cancellationToken);
       void Abandon(ITransactionBoundary transaction) { }
   }
   ```
2. **Invocation lifecycle in `TransactionEngine`**:
   - Resolved as scoped services (`IEnumerable<ITransactionValidator>`).
   - Runs **once per attempt**, only in the scope that **opened** the transaction. A nested operation that joins an existing transaction does **not** run validators.
   - If **no** validator is registered, do nothing and do **not** trigger any extra checkpoint/save (preserves existing behavior identically — R1, AC1, AC16).
   - When at least one validator is registered and the operation returned `Right`:
     1. Save/checkpoint open changes first so validators observe the final state before commit.
     2. Call `ValidateAsync` on each validator in registration order.
     3. The first `Left` or thrown exception stops remaining validators, marks the transaction for rollback, and becomes the operation's result.
   - When the operation failed (returned `Left` or threw) **or** any validator failed:
     - Call `Abandon(transaction)` on **every** registered validator before rolling back.
     - If `Abandon` throws, log the exception and continue abandoning remaining validators without masking the operation/validator error.
   - When the commit itself fails after all validators succeeded, do **not** call `Abandon` (all validators had already agreed).
   - On retry attempts, each attempt executes cleanly in its own scope.

## Testing & Verification

- Follow the repository testing standard for all new tests (R8, AC13):
  - Method names: `UnitOfWork_StateUnderTest_ExpectedBehavior` (three underscore-separated parts).
  - Visible Arrange-Act-Assert (or Given-When-Then) phases.
- Add characterization tests capturing baseline transaction commit/rollback/checkpoint counts without validators before modifying `TransactionEngine`.
- Cover all AC16 transaction-engine cases:
  - No validator registered: identical behavior, no additional checkpoint/save.
  - Single validator returning `Right` allows commit; returning `Left` rolls back and returns that error.
  - Multiple validators run in registration order; first `Left` or thrown exception stops subsequent validators and triggers `Abandon` on all validators.
  - Validator throwing exception is converted to `Left` and rolls back.
  - `Abandon` called when operation returns `Left`, when operation throws, and when a validator fails; `Abandon` NOT called when commit itself fails.
  - `Abandon` throwing an exception is logged and does not hide the original failure or stop other validators from abandoning.
  - Nested operation joining an active transaction does not trigger validation prematurely.
  - `RequiresNew` opens its own boundary and validates independently.
  - Retry attempt runs validators per attempt.
  - Next transaction in the same DI scope after a rolled-back operation runs cleanly with no stale state.

### Verification commands
Run each test project separately (`dotnet test` accepts a single project/solution per invocation), then run the full solution suite before finishing to verify AC1 across all non-DDD hosts:
```bash
dotnet build
dotnet test tests/NEvo.Transactions.Tests
dotnet test tests/NEvo.Transactions.Independence.Tests
dotnet test tests/NEvo.EntityFramework.Tests
dotnet test tests/NEvo.Messaging.Tests
dotnet test tests/NEvo.Messaging.EntityFramework.Tests
dotnet test
```
