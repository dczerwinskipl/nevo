# Record today's behaviour of REST dispatch and the outbox in tests

The next Tasks change `/dispatch`, the REST client, event publishing and the outbox. The repository asks for characterization tests before such a change
([testing strategy](../../../../../docs/development/testing-strategy.md#characterization-tests)). This Task adds only tests; no file under `src/` changes.

## Scope

Look at the existing tests first and add only what they do not cover.

| Subject | Record |
|---|---|
| `/dispatch` | Answer for an event whose handler returns `Left`, for a handler that throws, for an unknown message type, and for a query (500 today, F10) |
| REST client | What the caller gets for 403, 404, 500 with problem details, a closed port, a time limit; that the cancellation token is ignored |
| Publishing | Event with a local handler, with `AddOutbox()`, with both, and with `[PrivateMessage]` (F6) |
| Queries | A query type given to `AddRestMessageDispatcher` stays in process |
| Outbox store | `GetMessagesToPublishAsync`: order, partition filter, only `Created` rows, a malformed row fails the batch (F4) |

**Separate two groups**, by class or by a comment that names the finding:

1. behaviour that must stay for applications that register nothing new (C2);
2. behaviour that a later Task changes on purpose (F4, F6, F10, F11, ignored cancellation). That Task then changes the expected value, and the change is visible in its diff.

The tests go to `NEvo.Messaging.Web.Tests`, `NEvo.Messaging.Tests`, `NEvo.Messaging.Cqrs.Tests` and `NEvo.Messaging.EntityFramework.Tests`. There is no test project for `NEvo.Web`; test its client
through `NEvo.Messaging.Web.Tests`.

## Verification

- `dotnet build` and `dotnet test` from the root
- `git diff --stat -- src` is empty
