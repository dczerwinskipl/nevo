# Remove legacy authorization and build the Invoice reference module (levels 1–2)

Completes the rewrite (DEC-12) and delivers the level 1–2 reference scenario (R-I9 part, AC5,
AC6 a/b).

## Scope

- Remove every legacy public type listed in api-draft "Removed" from `NEvo.Authorization`,
  `NEvo.Messaging.Authorization` and `NEvo.Web.Authorization` (no shims). Remove or rewrite their
  tests (`tests/NEvo.Messaging.Authorization.Tests`, `tests/NEvo.Web.Authorization.Tests`).
- Event sourcing: tests that injected `ICurrentUser<TId,TUser>` into decision methods use
  `ICurrentIdentity` (`tests/NEvo.Ddd.EventSourcing.Tests`: `ParameterInjectingAggregate`,
  `AggregateDeciderParameterInjectionTests`, `ExplicitHandlerPermissionCompositionTests`). No change
  in `src/NEvo.Ddd.EventSourcing` beyond comments.
- Rework `examples/ExampleApp` ServiceA and Documents onto an Invoice-style module (api-draft
  "Consumer usage examples"): definitions, bindings incl. the approval-limit kind-2 condition,
  messages with `[RequirePermission<T>]`, list / read-by-id / create / `MoveInvoice` / delete /
  approve handlers using `IAuthorizer`, `Query`/`Then`/terminals and `EnsureAsync`,
  `InvoiceNotFoundException : ResourceNotFoundException`.
  - Composition is selected by configuration: (a) claims-based local roles (`AssignFromClaim`) and
    (b) subject-keyed local roles. Handlers are identical in both.
  - Prefer reworking existing example projects. If a separate shared module project is really
    needed (for reuse by the IAM host or tests), record a note for the owner instead of adding a
    new project silently.
  - Remove `RoleDataScope`, `SayHelloPermissionMapper`, the approver mapper and other legacy usage.
- Fix any example or test broken by the removal; Identity.Api is not touched here (replaced in
  `iam-identity-openiddict`).

## Tests

- AC5 Invoice scenario (accountant: read A,B; create/update A; approve B; no delete) for
  message-level, handler-level and direct checks; filtered list before paging and count;
  read-by-id without existence leak (404); create target check; update with destination change;
  delete denied; approval-limit rule. Point and collection checks agree. Use SQLite.
- AC6 (a) and (b): the same handlers pass the scenario under both compositions.
- AC9 end to end on the example endpoints (403 / 404).

## Docs

- `examples/ExampleApp/**/WALKTHROUGH.md` files touched by the rework. The durable usage guide is
  rewritten in `document-authorization-and-iam`.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`; `nevo-specflow docs check` if `docs/` changed.
- Search the repository for the removed type names; none remain outside Specifications.
