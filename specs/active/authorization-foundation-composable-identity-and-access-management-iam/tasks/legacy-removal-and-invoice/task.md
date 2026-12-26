# Remove legacy authorization and build the Invoice reference module (levels 1–2)

Replaces the cancelled Task `legacy-removal-invoice-example`, with the same scope, now written
against the refined consumer API of `authorization-consumer-api` (DEC-21) and the
`NEvo.Transactions` names of `transactions-foundation`. Completes the rewrite (DEC-12) and
delivers the level 1–2 reference scenario (R-I9 part, AC5, AC6 a/b). This is the **consumer
cutover**: after this Task no example depends on the legacy `Identity.Api` issuer or its JSON
role claims, so `identity-openiddict-server` can replace that issuer afterwards without
breaking a consumer.

## Scope

- Remove every legacy public type listed in api-draft "Removed" from `NEvo.Authorization`,
  `NEvo.Messaging.Authorization` and `NEvo.Web.Authorization` (no shims). Remove or rewrite their
  tests (`tests/NEvo.Messaging.Authorization.Tests`, `tests/NEvo.Web.Authorization.Tests`).
- Event sourcing: tests that injected `ICurrentUser<TId,TUser>` into decision methods use
  `ICurrentIdentity` (`tests/NEvo.Ddd.EventSourcing.Tests`: `ParameterInjectingAggregate`,
  `AggregateDeciderParameterInjectionTests`, `ExplicitHandlerPermissionCompositionTests`). No change
  in `src/NEvo.Ddd.EventSourcing` beyond comments.
- Rework `examples/ExampleApp` ServiceA and Documents onto an Invoice-style module following
  api-draft "Consumer usage examples" §0–§4 (the code compiled in the samples project):
  definitions, bindings incl. the approval-limit kind-2 condition, messages with
  `[RequirePermission<T>]`, list / read-by-id / create / `MoveInvoice` / delete / approve
  handlers using the **common path** (`authorizer.For<P>().Query(db.Invoices)` with typed
  operators, `EnsureAsync`, `IsAllowedAsync`), **`Option` terminals with `RequireSome`** for
  "load or 404" (`SingleOrNoneAsync(ct).RequireSome(() => new InvoiceNotFoundException(id))`),
  and `InvoiceNotFoundException : ResourceNotFoundException`. Use application namespaces only;
  the advanced handle only where the samples use it.
  - Prefer reworking existing example projects. If a separate shared module project is really
    needed (for reuse by the IAM host or tests), record a note for the owner instead of adding a
    new project silently.
  - Remove `RoleDataScope`, `SayHelloPermissionMapper`, the approver mapper, `DemoAuthentication`
    and other legacy usage.

## Reference modes, trusted claims source and entry points

The composition is selected by one configuration key (for example `Authorization:Mode`) with two
modes in this Task. Handlers are identical in both.

| Mode | Access source | Trusted identity and claims source |
|---|---|---|
| `claims-roles` (a) | `LocalRoles.AssignFromClaim("role")` | JWT bearer tokens validated by the host (`Microsoft.AspNetCore.Authentication.JwtBearer`, already central). In Development the issuer is the host's own `dotnet user-jwts` signing key from user secrets, and tokens carry `sub` and plain `role` claims (no JSON scopes). Outside Development the host must configure an external trusted issuer (authority and audience) whose tokens carry role claims, or startup fails. Role claims are trusted **only** because the host validated the issuer's signature. Headers and request data never supply roles. |
| `local-roles` (b) | Subject-keyed `LocalRoles.Assign(Principal, ...)` from configuration | The same validated JWT scheme. Only `sub` (and `principal_kind`, if present) is used. Role claims are ignored. |

- Neither mode uses the legacy `Identity.Api` issuer. The NEvo.Iam.Identity issuer
  intentionally emits no role claims (architecture §7), so it is **not** a source for mode (a).
  Using it for mode (b) and the embedded mode is wired in `reference-example-iam`.
- **Documented entry points:** one launch profile per mode in the example's
  `Properties/launchSettings.json`, plus a walkthrough section per mode with the
  `dotnet user-jwts create --role ...` / `--claim sub=...` commands to obtain a token.

## Tests

- AC5 Invoice scenario (accountant: read A,B; create/update A; approve B; no delete) for
  message-level, handler-level and direct checks; filtered list before paging and count;
  read-by-id without existence leak (404 for absent and invisible rows, through
  `RequireSome`); create target check; update with destination change; delete denied;
  approval-limit rule. Point and collection checks agree. Use SQLite.
- AC6 (a) and (b) **through the documented entry points**: start the example host
  (`WebApplicationFactory<Program>`) with the same configuration key and values the launch
  profiles set. Call its HTTP endpoints with bearer tokens signed by a test signing key
  configured the way `user-jwts` configures the host, so real JWT validation runs. Run the
  same scenario in both modes.
- Negative: an unsigned or foreign-signed token with `role` claims → 401; a `role`
  claim in mode (b) grants nothing; a client header cannot add roles.
- AC9 end to end on the example endpoints (403 / 404).

## Docs

- `examples/ExampleApp/**/WALKTHROUGH.md` files touched by the rework, with the entry points
  above. The durable usage guide is rewritten in `docs-authorization-iam`.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`; `nevo-specflow docs check` if `docs/` changed.
- Search the repository for the removed type names; none remain outside Specifications.
