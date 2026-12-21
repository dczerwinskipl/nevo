---
id: packages.nevo-authorization
type: reference
title: NEvo.Authorization
status: current
dependencies:
  - NEvo.Core
summary: >
  Core authorization abstractions: user/role/permission provider contracts and a
  data-scope-aware role/permission model. Transport-agnostic — consumed by both
  NEvo.Messaging.Authorization and NEvo.Web.Authorization.
read_when:
  - inspecting NEvo.Authorization public contracts and DI registration
---

# NEvo.Authorization

## Purpose

`NEvo.Authorization` defines the provider abstractions (`IUserProvider<TId>`,
`IRoleProvider<T>`, `IPermissionProvider<T>`) and data model (`User<T>`, `Role<T>`,
`Permission<T>`, `AuthDataScope`) that concrete, transport-specific packages implement.
It has no knowledge of HTTP or messaging — those concerns live in
[`NEvo.Web.Authorization`](NEvo.Web.Authorization.md) and
[`NEvo.Messaging.Authorization`](NEvo.Messaging.Authorization.md) respectively.

## When to use

As the shared abstraction layer whenever you need role/permission modeling independent
of transport — most consumers reach it indirectly through `NEvo.Web.Authorization` or
`NEvo.Messaging.Authorization` rather than implementing its interfaces directly.

## When not to use

If you don't need authorization at all, skip this package and its dependents entirely
— nothing else in NEvo requires it.

## Responsibilities

- Define the user contract (`IUserProvider<TId>` → `Option<User<TId>>`).
- Define the role contract, generic over a data scope (`IRoleProvider<T>` →
  `IEnumerable<Role<T>>`, `T : AuthDataScope`).
- Define the permission contract and its default role→permission mapping mechanism
  (`IPermissionProvider<T>`, the concrete `PermissionProvider<T>`, and the
  `IPermissionMapper<T>` a consumer implements to map a role to permissions).
- Define `AuthDataScope` — the abstract base every role/permission's generic scope type
  derives from, letting roles/permissions carry domain-specific scoping data (e.g. a
  tenant or organization ID) without this package knowing what that data is.

## Dependencies

Depends only on `NEvo.Core` among NEvo packages (one `ProjectReference`), plus the Microsoft.Extensions
packages already used elsewhere in the repository: `Hosting.Abstractions` (DI and configuration abstractions,
`ValidateOnStart`) and `Options`.

## Permission model (new)

The grant-centric model lives next to the legacy types (which stay until the legacy removal Task). All of it
is in the `NEvo.Authorization` namespace and has no ASP.NET Core or EF dependency.

- **Identity.** `Principal(Kind, Id)` with a canonical key `user:<id>` / `service:<id>` / `system:<id>`
  (`ToKey` / `ParseKey`; the id is case-sensitive and may contain `:`; `user:x` and `service:x` are different
  principals). `ExecutionIdentity(Actor, Subject)`, `IExecutionIdentitySource`, `IExecutionIdentityAccessor`.
- **Definitions.** A class implementing `IPermissionDefinition` exposes a static `PermissionDescriptor` built with
  `Permission.Define("invoices.read", "Read invoices").InGroup(..).ScopedBy(dimension)`. Ids match
  `^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+$`; `ScopeDimension<T>` ids match `^[a-z][a-z0-9-]*$` and `T : IParsable<T>`
  (wire values are parsed with the invariant culture). `[RequirePermission<T>]` marks messages and handlers.
- **Registration.** `services.AddNevoAuthorization(auth => auth.AddPermission<T>() / AddPermissionsFrom(assembly)
  / UseLocalRoles(..) / UseAccessProvider<T>() / Configure(..))`. `AddPermissionsFrom` scans only the named
  assembly and its concrete, non-generic `IPermissionDefinition` types (any visibility). Startup validation (`ValidateOnStart`)
  throws `AuthorizationConfigurationException` for duplicate or conflicting ids, invalid id or dimension formats,
  one dimension id declared with different value types, zero or more than one unkeyed `IAccessProvider`, and, with
  `StrictGrantDiagnostics`, local-role diagnostics.
- **Grants.** `Grant(PermissionId, constraints: dimension -> ScopeConstraint.Values | Unrestricted)`;
  `AccessSource` (roles, assignments, direct grants) is what an `IAccessProvider` returns.
- **`GrantNormalizer.Normalize(source, registry)`** (pure): per assignment, `constraints = S ∩ R[p]` (a restriction
  that is not a subset of the scope invalidates the whole assignment; an absent scope dimension counts as empty);
  grants are an additive union and are never merged, so correlated dimensions stay correlated. A constrained
  dimension the permission does not declare makes the grant inapplicable, a declared dimension missing from the
  grant, an empty `Values` or an unparseable value gives no access, and unregistered permissions and unknown roles
  are dropped. Every dropped element yields a `GrantDiagnostic`, except a grant whose `Values` set is empty, which is silently dropped (no access).
- **Local roles.** `UseLocalRoles(r => ...)`: `Role("id").Grants<T>()`, `Assign(principal, role, a => a.Scope(..).Restrict<T,V>(..))`,
  `Grant(principal, permissionId, c => ..)`, `AssignFromClaim("role")` (claim value = role id, unscoped) and
  `BindConfiguration(section)` (keys: `ClaimType`, `Roles:{id}:Permissions`, `Assignments`, `Grants`; `"*"` = unrestricted).
  `LocalRoleAccessProvider.Capabilities` is `Grants | SubjectResolution`, or `Grants` only when `AssignFromClaim` is used.
- **Exceptions.** `PermissionDeniedException`, `IdentityUnavailableException`, `AccessResolutionException`
  (`AccessResolutionFailure`), `AuthorizationConfigurationException`.

- **Frames.** `IExecutionIdentityScope.Begin(identity)` (trusted code only: jobs, hosted consumers, tests) opens an
  authorization frame on an AsyncLocal stack; the innermost frame is current. A frame owns one pinned
  `ExecutionIdentity` and one `AccessSnapshotMemo`; memos are never shared, and disposing the returned handle
  restores the previous frame with its memo intact (so claim-derived roles can never leak between identities).
  Without an active frame the DI scope gets a root frame from the registered `IExecutionIdentitySource`s (lowest
  `Priority` first). `ICurrentIdentity` exposes the identity only and throws `IdentityUnavailableException` at
  construction when there is none. The seam is `IAuthorizationExecutionStateProvider.Current` →
  `IAuthorizationExecutionState` (identity, memo, `RecordAccessUse`); the default `FrameExecutionStateProvider`
  (`TryAddScoped`) records nothing, a messaging package may replace it.
- **Snapshot lifetime (DEC-09).** Creating a frame never calls the provider. `AccessSnapshotMemo.GetOrResolveAsync`
  resolves lazily on the first operation that needs grants and refreshes when `now − ResolvedAt >
  AccessSnapshotMaxAge` (default 5 minutes, measured with the DI `TimeProvider`, registered with `TryAddSingleton`).
  Concurrent callers share one in-flight resolution; one caller cancelling does not cancel the others. Failures and
  cancellation are never memoized, and an expired snapshot is discarded and never used: a failed refresh returns
  `Left(AccessResolutionException)` (or `OperationCanceledException`).
- **Resolution pipeline.** Delegated subject without `SubjectResolution` → `SubjectResolutionNotSupported`; provider
  call (a `Left` or exception → `AccessResolutionException`); `GrantNormalizer`; diagnostics logged as warnings;
  grants for unregistered permissions dropped.
- **Direct checks.** `IAuthorizer.For<TPermission>()` (or `For(descriptor)`; an unregistered permission throws)
  returns a `PermissionRequest`: `GetAccessAsync`, `EnsureGrantedAsync` (presence) and `EnsureAsync(resource)`.
  `PermissionAccess` is a handle bound to `(frame, permission)`, not to a snapshot: every operation
  (`IsGrantedAsync`, `GetGrantsAsync`, `IsAllowedAsync`, `EnsureAsync`) obtains a fresh snapshot, so a retained handle
  never evaluates expired grants. Using a handle outside its frame throws `AuthorizationConfigurationException`.
  There are no synchronous checks. Denial is `Left(PermissionDeniedException)` (permission id only), an unavailable
  provider is `Left(AccessResolutionException)`, never an allow.
- **Bindings and conditions.** `AddScopeBindings<TProvider>()` registers an `IScopeBindingProvider`;
  `bindings.For<T>().Dimension(dim, x => x.Member)` binds a dimension, `.Condition<TPermission>((x, ctx) => ..)` adds an
  expressible (kind-2) condition and `.PointOnlyCondition<TPermission, TCondition>()` a point-only (kind-3)
  `IPointCondition<T>`. One predicate per `(permission, T)` is composed: OR over applicable grants of (AND over the
  declared dimensions) AND all kind-2 conditions; grant values and the `ConditionContext` are inlined as constants and
  the compiled delegate is cached on the snapshot instance. A null member is never contained. `IsAllowedAsync`
  evaluates scope and kind-2 and throws when kind-3 conditions exist; `EnsureAsync` also evaluates every kind-3 condition
  after the predicate. A declared dimension without a binding for `T` throws `AuthorizationConfigurationException`.

`PermissionAccess.Query` / `AuthorizedQuery<T>`, messaging and HTTP adapters are added by later Tasks.

## Public surface (legacy)

Grounded directly in `src/NEvo.Authorization/**/*.cs`.

```csharp
public abstract record AuthDataScope;

public record User<T>(T Id, string UserName);

public interface IUserProvider<TId>
{
    Option<User<TId>> GetUser();
}
```

```csharp
public interface IRole { string Name { get; } }
public record Role<T>(string Name, T DataScope) : IRole where T : AuthDataScope;

public interface IRoleProvider<T> where T : AuthDataScope
{
    IEnumerable<Role<T>> GetRoles();
}
```

```csharp
public interface IPermission { string Name { get; } }
public record Permission<T>(string Name, T DataScope) : IPermission where T : AuthDataScope;

public interface IPermissionProvider<T> where T : AuthDataScope
{
    IEnumerable<IPermission> GetPermissions(IEnumerable<Role<T>> roles);
}

public interface IPermissionMapper<T> where T : AuthDataScope
{
    bool CanMapRole(Role<T> role);
    IEnumerable<IPermission> MapRole(Role<T> role);
}
```

`PermissionProvider<T>` (the default `IPermissionProvider<T>`) takes an
`IEnumerable<IPermissionMapper<T>>` and, for each role, applies every mapper whose
`CanMapRole` returns true — a consumer's own domain defines the actual role→permission
rules by implementing `IPermissionMapper<T>`, not this package. Multiple mappers can be
registered together and combined for a single role.

`PermissionExtensions` provides wildcard-aware data-scope string matching
(`"*".AllowedForAll()`, `value.AllowedFor(other)`) — a convention for `AuthDataScope`
subtypes that carry a string scope value, not an enforced part of the type itself.

## Configuration

The legacy types have no DI registration extension (the new model registers through `AddNevoAuthorization`, above). Consumers register concrete
implementations of the three provider interfaces — most commonly via
[`NEvo.Web.Authorization`](NEvo.Web.Authorization.md)'s `AddClaimsAuthorization<TId,
TRoleDataScope>()`, which registers `PermissionProvider<TRoleDataScope>` (this
package's own implementation) alongside its own `IUserProvider`/`IRoleProvider`.

## Limitations

- No built-in role or permission persistence/storage — this package only defines the
  contracts. Where roles/permissions actually come from (claims, a database, a remote
  service) is entirely up to the provider implementation.
- `AuthDataScope` is an empty abstract marker record — it carries no shared members of
  its own; all scope data lives on the concrete subtype a consumer defines.

## Related packages

- [`NEvo.Core`](NEvo.Core.md) — the only dependency.
- [`NEvo.Web.Authorization`](NEvo.Web.Authorization.md) — implements
  `IUserProvider`/`IRoleProvider` by adapting ASP.NET Core claims, and reuses this
  package's `PermissionProvider<T>` directly.
- [`NEvo.Messaging.Authorization`](NEvo.Messaging.Authorization.md) — consumes all
  three provider interfaces to populate a message-pipeline `UserContext<TId>` and
  enforce `[AllowPermission]` checks.

## Examples and tests

`tests/NEvo.Authorization.Tests/` covers the permission model: principal keys, definitions, the normalizer, registry
and startup validation, and local roles. The legacy abstractions are exercised indirectly through
[`NEvo.Web.Authorization`](NEvo.Web.Authorization.md)'s test suite
(`tests/NEvo.Web.Authorization.Tests/`).
