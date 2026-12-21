# End-to-end relational transaction scenario suite

## Goal
Prove AC4/AC5 end to end through the real messaging pipeline with SQLite (architecture "Automated verification plan" scenarios 1–17, owner feedback §20), without containers.

## Scope
`tests/NEvo.Messaging.EntityFramework.Tests` scenarios using real `ServiceCollection` registrations matching api-draft examples:
1. single-`DbContext` commit; 2. rollback after handler failure; 3. strict AbortOnly after swallowed nested Required and Supports failure; 4. two module `DbContext`s on one shared connection (atomic commit and rollback); 5. reference chain `CreateOrderCommand → OrderCreatedEvent → ReserveInventoryCommand → InventoryReservedEvent → GetAvailableInventoryQuery` with read-your-own-writes via checkpoints + characterization of stale tracked-entity limit; 6. explicit `SaveChangesAsync` inside tx; 7. atomic business + inbox + outbox incl. header round-trip and duplicate inbox race; 8. standalone query without tx vs nested query joining; 9. RequiresNew (inner commit survives outer rollback; inner failure does not doom outer); 10. Suppress (isolated scope, independent writes); 11. parallel handler scope isolation + parallel/shared-tx rejection (also when published inside an active tx); 12. parallel partial success + handler-level inbox skipping committed handlers on redelivery + sequential short-circuit; 13. incompatible participant rejection (StoreKey/connection, missing provider, contradictory attributes, isolation mismatch, misordered inbox); 14. failure/cancellation cleanup; 15. opt-in full retry with fresh state + Polly zero retries inside tx + retrying execution strategy executes once; 16. uncertain commit outcome; 17. opt-in modularity (messaging/Cqrs tests have zero EF references).

Each test explicitly names which SQL Server-specific behaviors it does **not** prove.

## Acceptance criteria
- All scenarios pass under `dotnet test` without Docker.

## Verification
- `dotnet build`
- `dotnet test`
