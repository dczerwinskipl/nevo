# Authorization frames, snapshot lifetime, authorizer and point checks

Second foundation Task in `src/NEvo.Authorization` (DEC-09, R-F6, R-F7, R-F9, R-F10, R-F12).

## Scope

- Frames (architecture §1): `IExecutionIdentityScope.Begin` on an AsyncLocal frame stack; each
  frame owns one `AccessSnapshotMemo`; disposal restores the previous frame with its memo intact;
  memos are never shared. DI-scope root frame created from `IExecutionIdentitySource`s.
- `AccessSnapshotMemo` (architecture §3): lazy, refresh when older than `AccessSnapshotMaxAge`
  measured with the DI `TimeProvider` (`TryAddSingleton(TimeProvider.System)`), one in-flight
  resolution shared by concurrent callers, failures and cancellation not memoized, an expired
  snapshot is discarded and never used.
- Execution-state seam (architecture §2a): `IAuthorizationExecutionState`,
  `IAuthorizationExecutionStateProvider`, default `FrameExecutionStateProvider` (`TryAddScoped`,
  recording no-op).
- Resolution pipeline (architecture §4): subject check against capabilities
  (`SubjectResolutionNotSupported`), provider call, `GrantNormalizer`, diagnostics logged,
  registry filtering. A provider `Left` or exception → `AccessResolutionException`.
- `ICurrentIdentity` registration (identity only; `IdentityUnavailableException` at construction,
  so event-sourcing decision-method injection keeps its contract).
- `IAuthorizer`, `PermissionRequest` (`GetAccessAsync`, `EnsureGrantedAsync`, `EnsureAsync<T>`),
  `PermissionAccess` handle bound to `(frame, permission)`: `IsGrantedAsync`, `GetGrantsAsync`,
  `IsAllowedAsync`, `EnsureAsync`. Every operation gets a fresh snapshot; a handle used outside its
  frame throws `AuthorizationConfigurationException`; every operation records usage through the
  seam. No synchronous checks.
- Bindings and conditions (api-draft "bindings and conditions"): `IScopeBindingProvider`,
  `ScopeBindingBuilder`, `ResourceBindingBuilder<T>` (dimension, kind-2 `Condition`, kind-3
  `PointOnlyCondition`), `ConditionContext`, `IPointCondition<T>`, `AddScopeBindings`.
- Predicate composition (architecture §5): one predicate per `(p, T)` with constants inlined;
  composed expression and compiled delegate cached on the snapshot instance; grant-independent
  parts cached globally. Null member values are never contained. `IsAllowedAsync` throws for
  kind-3; `EnsureAsync` evaluates kind-3 after `P`.
- Error and cancellation contracts of api-draft for these APIs.

## Out of scope

`PermissionAccess.Query` and `AuthorizedQuery<T>` (next Task); messaging and HTTP adapters.

## Tests (`tests/NEvo.Authorization.Tests`)

- DEC-09 with a fake `TimeProvider`: no provider call on frame creation; one resolution on first
  need; refresh after expiry evaluated with new grants; failed refresh fails closed and never uses
  expired grants; cancellation not memoized; concurrent callers share one resolution.
- Point-check rows of the clock table (architecture §3b steps 1–6, 8, 14 for `EnsureAsync`/
  `IsAllowedAsync`, using an in-memory provider).
- Frames: nested `Begin(A)`/`Begin(B)` keep separate memos; claim-derived local roles differ;
  outer memo restored after dispose; handle used under another frame throws.
- AC3: unavailable provider, missing grants → denial or `Left`, never allow.
- AC4 through point checks; kind-2 and kind-3 conditions on scoped and unscoped permissions.

## Docs

- `docs/reference/packages/NEvo.Authorization.md`: frames, snapshot lifetime, direct checks.

## Verification

- `dotnet build NEvo.sln`, `dotnet test NEvo.sln`, `nevo-specflow docs check`.
