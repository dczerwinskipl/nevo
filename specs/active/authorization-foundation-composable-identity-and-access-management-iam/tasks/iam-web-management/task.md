# NEvo.Iam.Web: management API endpoints

Replaces `iam-web-api`, with the same scope, now after `iam-role-concurrency` (DEC-25, §7d),
which closes a security gap before the commands are exposed over HTTP. New project `src/NEvo.Iam.Web` (DEC-10; R-I6), referencing
`NEvo.Iam`, `NEvo.Messaging.Web` and `NEvo.Web.Authorization`. Add it to `NEvo.sln`; NuGet
audit enabled.

## Scope

- `MapNevoIam(prefix = "/iam")` returning a `RouteGroupBuilder` with minimal-API endpoints over the
  IAM commands and queries of `iam-management-commands`, dispatched through NEvo messaging so
  that message-level `[RequirePermission<…>]` enforcement applies; endpoints also require
  authentication and may add `RequirePermission<T>()` as an edge check.
- Status mapping follows `NEvo.Messaging.Web` (403 for `UnauthorizedAccessException`, 404 for
  `ResourceNotFoundException`, 500 otherwise). `IamConcurrencyConflictException` follows the
  same mapping (500, §7d); the endpoints never repeat a command themselves.
- Registration must not let a host omit security-critical pieces (audit, anti-escalation): the
  endpoints depend on `AddNevoIam` and fail clearly at startup without it (R-I6).

## Tests (new project `tests/NEvo.Iam.Web.Tests` using a test host)

- Each endpoint: unauthenticated → 401, missing permission → 403, granted → success.
- Anti-escalation attempt through HTTP → 403 and an unchanged store, with exactly one
  `Denied` `FinalOutcome` record.
- Missing `AddNevoIam` → clear startup failure.

## Docs

- New `docs/reference/packages/NEvo.Iam.Web.md`.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check` (stale
  generated indexes are an owner follow-up, not a blocker).
