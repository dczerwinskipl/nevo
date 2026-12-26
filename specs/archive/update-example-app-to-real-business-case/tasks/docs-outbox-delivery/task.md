# Document the delivery of the outbox

The code is complete after `outbox-rest-receivers`. This Task moves the knowledge from the Specification to the guides, so that nobody has to read the Specification later. Compare every statement with the code: where
they differ, the code counts, and a real difference to the approved design is reported.

## Scope

| Document | Change |
|---|---|
| `guides.inbox-outbox` | How to register the delivery, routes, order key, what is retried and what is set aside, how an operator finds, repeats and discards events, moving from an own publisher |
| `development.inbox-outbox` | The new contract, one row per receiver, lease, order **and its limits**, why a bad event does not stop others |
| `development.failure-semantics` | "Outbox partition-assignment semantics" is out of date |
| `guides.cross-service-messaging` | When to use a command and when an event; the outbox worker |
| `guides.events` | Local handlers and receivers of one event, where this belongs |
| `development.transport-development` | `IOutboxTransport` as the way to add another transport |
| `guides.choosing-packages` | Only if its text about the outbox is no longer true |
| `project.known-issues` | Remove "Outbox publishing and relational test coverage". Keep what is still true as a limit |

Include all of "Limits to document" of the API draft. Snippets of code must compile; add them to `samples/NEvo.Documentation.Samples` where the guides already link to it.

## Verification

- `nevo-specflow docs check` (`--write` for the generated index)
- `dotnet build` and `dotnet test tests/NEvo.Documentation.Samples.Tests` when the samples changed
