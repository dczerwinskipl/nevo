# Answer refusals with 409 and say what kind of failure it was

Server side of capability 1 in the API draft: an endpoint tells a business "no" from a failure, and `/dispatch` tells the outbox whether a retry makes sense (F11, R8).

**Before you start:** the owner must have approved the public API (C1, decision request in the agent notes). Without that approval, do not start.

## Scope

- `NEvo.Messaging`: `MessageRefusedException` and `MessageReceiverUnavailableException`. The second one is thrown by the client in the next Task, but the rule for transient errors here already needs it.
- `NEvo.Messaging.Web`:
  - 409 for `MessageRefusedException` at the command, query and `/dispatch` endpoints; `nevoOutcome` and `nevoCode` in the problem details, as in the table "What an endpoint answers";
  - events at `/dispatch` have only the outcomes `unavailable` and `failed`. Every single error is taken out of `AggregateException` and `IsolatedHandlerException` first;
  - the rule for transient errors. `MessageReceiverUnavailableException` is transient and is checked before its causes (review F34);
  - `/dispatch` answers and logs thrown exceptions too. Only an aborted request gets no answer.

**Keep:** every existing exception keeps its status, 500 included. `NEvo.Iam.Web` uses the same mapping, and its tests must pass unchanged.

## Tests

- Status, `nevoOutcome` and `nevoCode` for every row of the table, at all three kinds of endpoints.
- Errors of events: single, several, isolated and thrown, **with and without an `ITransactionProvider`**; a time limit together with a refusal, in both orders.
- A handler that returns `MessageReceiverUnavailableException` with a connection error or a cancellation inside gives `unavailable`.
- A cancellation and an uncertain commit are not transient.

## Docs

`packages.nevo-messaging`, `packages.nevo-messaging-web` (status mapping), `guides.commands` (how to refuse), `development.failure-semantics` (answers of the receiver, also for several handlers).

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
