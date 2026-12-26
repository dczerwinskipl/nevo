# Correct three entries of the known issues

Agents recorded three defects that `docs/project/known-issues.md` describes wrongly or not at all. This Task makes the list true. It changes no code.

## Scope

- **Remove** "`AggregateEvolver`'s evolver map does not rebuild across instances". The map is an instance field built in the constructor (`src/NEvo.Ddd.EventSourcing/Evolving/AggregateEvolver.cs:14`), so the
  advice to construct only one instance is out of date. Remove the same advice where `packages.nevo-ddd-eventsourcing` or `development.event-sourcing` repeats it.
- **Add** `PersistentStepExecutor` does not record a failed or finished orchestration (`src/NEvo.Orchestrating/PersistentStepExecutor.cs`, `OrchestrationRunner.cs`):
  - a step that returns `Left` skips `SaveAsync`, although the comment says that partial state is committed;
  - the runner sets `Failed` and `Completed` after the executor returned, and nothing saves the state then;
  - consequence, once a repository exists: a resumed orchestration repeats the failed step instead of compensating, and a finished one stays `Running`.
- **Add** an `[Audited]` handler without a default store key fails with an unclear error (`src/NEvo.Messaging.Audit/MessageAudit.cs:78`):
  - `Match` with a `null` result makes LanguageExt fail with `ResultIsNullException` instead of the documented `AuditConfigurationException`;
  - usage advice: name the store and make it the default store.

Use the form of the existing entries. Check each statement against the source before you write it.

## Not in this Task

- Repairing the two defects. `src/` changes only where the split into services needs it (D2).
- The entries about the outbox and the discarded response body. The Tasks that repair them remove them.

## Verification

- `nevo-specflow docs check`
