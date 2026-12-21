# Message authorization pipeline: context, enforcement, guard and inbound header policy

New message authorization in `src/NEvo.Messaging.Authorization` (R-F5, DEC-08, DEC-09;
architecture §2 and §2a). References stay `NEvo.Authorization` + `NEvo.Messaging`.

## Scope

- `AuthorizationFeature` (inheritable; frame identity + memo; created without a provider call).
- `AuthorizationContextMiddleware` at message stage 300: reuse the feature when its frame is the
  innermost frame; install a feature for a differing innermost frame and restore the previous one
  in `finally`; otherwise open a frame from the HTTP identity source; `None` without identity.
  Never reads headers.
- `PermissionEnforcementMiddleware` at handler stage 200: pushes a fresh internal
  `HandlerAccessTracking` (`INonInheritableMessageContextFeature`) per invocation and attempt and
  restores it in `finally`; collects `[RequirePermission<T>]` from message type and handler method
  (AND); no requirements → no provider call; identity → lazy snapshot → applicable grant by id →
  message-level `EnsureAsync(message)` when a `For<TMessage>()` binding exists, else presence.
- Internal `MessageExecutionStateProvider` replacing the default seam provider, adding the top
  tracker as recording sink.
- `ScopedAccessGuardMiddleware` at `MessageProcessingHandlerStage.Inbox + 50` (opt-in
  `EnableScopedAccessGuard`), returning `Left(ScopedAccessNotEnforcedException)` after a `Right`
  when a required scoped permission was neither message-checked nor consulted.
- Inbound header policy registration: reject any inbound `nevo-auth-*` key with
  `DelegationRejectedException`; a legacy `user-context` key is stripped and logged, not rejected.
- `AddMessageAuthorization(options)`; startup validation: `[RequirePermission<T>]` on any
  handler-extracted message type or handler method references a registered permission; a
  `For<TMessage>()` binding of a message with requirements covers every declared dimension.
- The new types coexist with the legacy `UserContextMiddleware`/`ValidatePermissionMiddleware`
  until `replace-legacy-authorization-and-invoice-example` removes them. Keep the solution building.

## Tests

- Re-target the AC1/AC2 regression tests of `fix-authorization-defects` to the new middlewares.
- Inbound policy: `nevo-auth-*` → `DelegationRejectedException` (→ 403 through Messaging.Web);
  R1–R5 and R8 pass end to end with authorization installed.
- Lazy resolution with the message transaction enabled (architecture §3a "Verification"): no
  provider call for messages without requirements (provider down still succeeds); one resolution
  on first need, reused by retry and nested commands; refresh after expiry; failed refresh denies
  and rolls back the message transaction and its inbox row; denial is not retried.
- Frame switch: a message dispatched inside `Begin(B)` runs under B and the outer feature is
  restored.
- Guard (architecture verification table "Guard"): unchecked scoped first delivery rolls back and
  is not inbox-registered; duplicate stays `Right`; checked invocation passes; an unchecked sibling
  is rolled back even when a sibling, nested message or previous attempt consulted the permission.
- Conditions: false kind-2 and kind-3 conditions deny on the message path.
- Stage ordering tests updated (`PipelineStageOrderingTests`).

## Docs

- `docs/reference/packages/NEvo.Messaging.Authorization.md`, `docs/development/message-context.md`
  (`AuthorizationFeature`, tracker), `docs/development/messaging-pipeline.md` (stage placement,
  guard).

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
