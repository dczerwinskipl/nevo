# Document the R7 clarifications and verify schema docs

## Goal
`docs-transaction-and-pipeline` and `docs-persistence-packages-usage` were approved before decisions D11 (R7.1–R7.5) and the `schema` parameter Task existed. This Task adds the R7 content to the durable docs after both docs Tasks ran, and checks the schema docs survived (open note `9209992a`).

## Scope
- `docs/development/failure-semantics.md`: isolated sequential handler failures (`IsolatedHandlerException`; isolated-only vs mixed failure; root event still rolls back; no short-circuit; `StopOnFirstFailureWhenNonTransactional` only without an active transaction; publisher decides). State that `IsolatedHandlerException` entries are inside `AggregateException.InnerExceptions` even for a single-handler event, with the Example 10 publisher check.
- `docs/development/failure-semantics.md` **and** `docs/usage/inbox-outbox.md`, prominently: a root event with an isolated `RequiresNew` handler — on redelivery the committed handler is skipped only when `InboxOptions.EnableHandlerLevel = true` (default `false`).
- `docs/development/transaction-model.md`: R7.5 sequential handler baseline (`Supports` relative to the event's boundary; `DefaultSequentialEventPropagation` only at the message boundary), R7.2 retry resolution (`Default` = not specified, explicit `Disabled` wins, fallback `DefaultRetryMode`), R7.4 attribute merge/conflict rule.
- `docs/reference/packages/NEvo.Messaging.md`: `IsolatedHandlerException`; `TransactionExecutionContext` is internal (use `GetTransactionContext()`); breaking/migration rows for R7.2 and R7.3 (api-draft "Compatibility & migration notes").
- Verify `docs/reference/packages/NEvo.Messaging.EntityFramework.md` and `docs/usage/inbox-outbox.md` still document the optional `schema` parameter of `ApplyInboxConfiguration` / `ApplyOutboxConfiguration` (default `"nEvo"`; changing it on an existing database needs a migration); restore it if a docs rewrite dropped it.

## Acceptance criteria
- Docs match the implemented R7 behavior and public API names; no doc describes the interim behavior (isolated failure dooming the outer transaction, `DefaultSequentialEventPropagation` as handler baseline, public `TransactionExecutionContext`).

## Verification
- `nevo-specflow docs check` (use `--write` if indexes need regeneration)
