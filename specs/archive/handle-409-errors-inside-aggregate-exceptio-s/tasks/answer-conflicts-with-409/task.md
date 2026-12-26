# Answer a concurrency conflict with 409

## Goal

A user whose operation loses a concurrency conflict gets 409 with the general code, without any code in the module. An event at
`/dispatch` still gets 500.

## Scope

- **`NEvo.Messaging.Web`:** the mapping of `RoutesExtensions` follows the answer table and sends `nevoOutcome: refused` and
  `nevoCode: concurrency-conflict`. `/dispatch` does not look for a conflict when the message is an `Event`.
- **`NEvo.Iam.Identity`:** `IamIdentityManagementEndpoints.Result` gives the same answer, with `ConcurrencyConflictException.Find`.
- `NEvo.Iam.Web` uses `ToHttpResult` and needs no change of its own.

Outside this Task: the booking system, and joining with PR #73. If PR #73 is on `main` before this Task ends, follow "Joining
with PR #73" in the design.

## Acceptance

- AC1 to AC5, AC8, AC9, AC13 to AC15 through HTTP endpoints, with a real version conflict on SQLite. AC2 also shows that nothing
  is stored and that the same command succeeds when repeated.
- AC10: 409 by default, and also when the retries of `RetryOnConcurrencyConflict` are used up.
- AC6 and AC12. A 404 cannot have a cause, so its test covers the 404 alone.
- AC7: an IAM role conflict at an endpoint of `NEvo.Iam.Web` and of `NEvo.Iam.Identity`, and an event sourcing conflict at a
  command endpoint.
- Every row of the answer table has a test. A 403 inside another error stays 500.
- The `detail` is the message of the conflict, without text of EF Core or of a wrapper.
- Tests on both sides compare the members of the 409, so the two mappings cannot drift apart.
- `NEvo.Messaging.Web` has no reference to EF Core, and `NEvo.Iam.Identity` none to `NEvo.Messaging.Web`.

## Tests

`NEvo.Messaging.EntityFramework.Tests`, `NEvo.Messaging.Web.Tests`, `NEvo.Iam.Web.Tests`, `NEvo.Iam.Identity.Tests`,
`NEvo.Ddd.EventSourcing.Tests`. The last one has no reference to `NEvo.Messaging.Web` yet; adding it to the test project is fine.

## Documentation

- Package references: `NEvo.Messaging.Web` (status table and limitations), `NEvo.Iam`, `NEvo.Iam.Web`, `NEvo.Iam.Identity`. All
  four state the old 500.
- `development.messaging-pipeline` and `development.event-sourcing`: the HTTP mapping.
- Guides: events (what 409 does not promise, and that repeating can run a successful handler twice), event sourcing,
  authorization, troubleshooting.
- Say where clients read it: a conflict was 500 and is now 409, so a client or resilience handler that repeats every 5xx no longer
  repeats it.

## Verification

`dotnet build` and `dotnet test` from the root, and `nevo-specflow docs check`.
