# Let the REST client tell a refusal, a failure and a missing answer apart

Client side of capability 1: the caller in another host gets the same refusal as in process, and can recognize that there was no usable answer (AC6, first half of AC17).

**Before you start:** the owner must have approved the public API (C1, decision request in the agent notes). Without that approval, do not start.

## Scope

- `NEvo.Web`:
  - `HttpResponseException` with status and body, at most 32 KB of it;
  - overloads with a `CancellationToken` for `SendAsync`, `PostAsync` and `GetAsync`. The existing ones call them with `default`.
- `NEvo.Messaging.Web`: the client reads answers by the table "How the caller reads an answer" and passes the token on. Put this in one place: the dispatcher and later the outbox transport use the same rules.

**Group by what happened, not by exception type** (review F32). Every error while sending that leaves no response becomes `MessageReceiverUnavailableException`, except a cancellation by the caller.

| What happened | `Reached` |
|---|---|
| `HttpRequestException` without a response; no token could be obtained | `false` |
| Time limit; any type that is not known, for example `TimeoutRejectedException` or `BrokenCircuitException` | `true` |

Do not add a package to name the types of the resilience handler (C3).

## Tests

- Every group of the table against a real server on a port: refusal with code and message, not found, forbidden, failed, unavailable, 3xx, 401, 404 without `nevoOutcome`, 413, 429, 502.
- **With the standard resilience handler as `ServiceDefaults` adds it:** a closed port, an open circuit, the limit per try and the total limit all give `MessageReceiverUnavailableException`.
- A cancelled call returns `Left(OperationCanceledException)`, a time limit does not.
- The group 2 tests of `characterize-rest-and-outbox` for the client get their new expected values.

## Docs

`packages.nevo-web`, `packages.nevo-messaging-web`, `guides.cross-service-messaging` (refusal, failure, no answer), `guides.troubleshooting`. Remove "A failed HTTP response's body is discarded" from
`project.known-issues`.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
