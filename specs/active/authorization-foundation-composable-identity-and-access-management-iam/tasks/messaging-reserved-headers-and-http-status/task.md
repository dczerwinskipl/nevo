# Reserved headers, inbound header policy and HTTP status mapping in messaging

Authorization-neutral changes in `NEvo.Messaging`, `NEvo.Messaging.Web` and
`NEvo.Messaging.EntityFramework` (DEC-08, R-F11, N6). No package gains an authorization
reference. These are owner-approved message-processing behaviour changes (decisions.md).

## Scope

- `NEvo.Messaging` (namespace `NEvo.Messaging.Context` as in api-draft): add `ReservedHeaders`
  (`nevo-auth-` prefix, case-insensitive; no legacy `user-context` handling; `IsReserved`, `Strip`),
  `IInboundHeaderPolicy` with a default admit-all registration (`TryAdd*`), and the public
  `ResourceNotFoundException`.
- Call sites (api-draft "NEvo.Messaging: reserved headers"):
  - `RoutesExtensions.MapMessagesEndpoints` `/dispatch`: strip, then `IInboundHeaderPolicy.Admit`,
    then copy the remaining headers. A `Left` from the policy ends the request.
  - `OutboxMessagePublishStrategy` persists stripped headers.
  - `EntityFrameworkMessageOutbox` strips on save and on restore.
  - `RestExternalMessageDispatchStrategy` sends the dispatching context's headers minus reserved
    ones, instead of `IMessageContextProvider.CreateHeaders()` (egress parity, R8).
- `NEvo.Messaging.Web`: every endpoint (command, query, `/dispatch`) maps a `Left` of
  `UnauthorizedAccessException` (and subclasses) to 403 and of `ResourceNotFoundException` (and
  subclasses) to 404. `KeyNotFoundException` and every other `Left` keep the existing 500
  (architecture.md §6).

## Tests

- Reserved keys are stripped at `/dispatch` ingress, on outbox persist, on EF outbox restore and on
  REST egress (scenarios R3–R5 and R8; the authorization-side rejection of `nevo-auth-*` is
  tested in `message-authorization-pipeline`).
- The default policy admits; a test policy returning `Left` stops processing before the handler.
- AC9 status mapping on `/dispatch`, command and query endpoints: 403, 404 and 500 (including
  `KeyNotFoundException` → 500).
- Add characterization tests for the current REST egress header behaviour before changing it.

## Docs

- `docs/development/message-context.md`, `docs/development/messaging-pipeline.md`: reserved
  headers, stripping points and the inbound policy.
- `docs/reference/packages/NEvo.Messaging.md`, `NEvo.Messaging.Web.md`,
  `NEvo.Messaging.EntityFramework.md`.
- `docs/project/known-issues.md`: resolve the "500 not 403" entry.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
