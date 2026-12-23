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
- **Restrictions on ungranted permissions.** In local roles, restricting a permission that is not granted (a mistyped
  id, say) is a configuration mistake: ignoring it would leave the intended permission with the whole scope.

  | Form | It is a mistake when | What then contributes nothing |
  |---|---|---|
  | `Assign`, `BindConfiguration` `Assignments` | the assignment's role does not grant the permission | that assignment |
  | `AssignFromClaim(type, configure)` | no defined role grants the permission | everything from that claim type |
  | `AssignFromScopedClaim` | the value's role does not grant the permission | that claim value (no diagnostic) |

  When some role grants it, `AssignFromClaim(type, configure)` applies each role's restrictions to the permissions that
  role grants; a role that grants none of them is not affected. The first two forms are checked once, after all roles
  are known, and each mistake is one `GrantDiagnosticKind.RestrictionOnUngrantedPermission` diagnostic: with
  `StrictGrantDiagnostics` startup fails, otherwise each is logged once as a Warning at startup. `GrantNormalizer` does
  not report it, so a stored assignment of another provider may keep such a restriction, which has no effect.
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
- **API audiences (DEC-21).** Application code uses the `NEvo.Authorization` namespace only. Extension points
  live in `NEvo.Authorization.Extensibility`: `IAccessProvider`, `AccessRequest`, `AccessSource`, `RoleDefinition`,
  `RoleAssignment`, `AccessProviderCapabilities`, `GrantNormalizer` (and `NormalizationResult`, `GrantDiagnostic`,
  `GrantDiagnosticKind`), `AccessSnapshot`, `AccessSnapshotMemo`, `IAuthorizationExecutionState(Provider)`,
  `IExecutionIdentitySource`, `IExecutionIdentityAccessor`, `IPermissionRegistry`, `ScopeConstraint`,
  `GrantProvenance`, `IAuthorizedQueryExecutor`, `AuthorizedUpdatePlan<T>`, `AuthorizedAssignment<T>`,
  `IAuthorizedAssignmentVisitor<T, TResult>`, `ProtectedPath` and `UpdateDisjointness`. `Grant` and the application
  types (`IAuthorizer`, `PermissionRequest`, `PermissionAccess`, `AuthorizedQuery<T>`, `AuthorizedOrderedQuery<T>`,
  `AuthorizedUpdateSetters<T>`, identities, exceptions, builders) stay in `NEvo.Authorization`.
- **Direct checks (common path, no handle).** `IAuthorizer.For<TPermission>()` (or `For(descriptor)`; an unregistered
  permission throws) returns a `PermissionRequest`. Every operation uses the current frame and a snapshot fresh at its
  start: `EnsureGrantedAsync` (presence), `EnsureAsync(resource)` (scope, kind-2, kind-3), `IsAllowedAsync(resource)`
  (scope and kind-2) and `Query(source)` (below). `GetAccessAsync` returns the advanced handle.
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

- **Authorized queries.** `authorizer.For<T>().Query(source)` (or the advanced `access.Query(source)`, which returns
  the same recipe) returns an `AuthorizedQuery<T>`: an immutable, grant-free recipe with no I/O. The recipe is bound
  to the frame current when `Query` is called: executed under another innermost frame it throws
  `AuthorizationConfigurationException`. Created without an identity it is still returned, and every terminal returns
  `Left(IdentityUnavailableException)` with no snapshot resolution and no SQL. It exposes no `IQueryable`, `IEnumerable`, `IAsyncEnumerable` or enumerator, so user code never holds an
  authorized sequence (not even in a callback) and nothing deferred survives a call. `Query` throws
  `AuthorizationConfigurationException` for a missing binding, a kind-3 condition for `(permission, T)`, or a source
  whose `IQueryProvider` has no registered `IAuthorizedQueryExecutor` (the message names the provider type).
  - **Typed operators.** `Where`, `OrderBy`/`OrderByDescending` (returning `AuthorizedOrderedQuery<T>`, which adds
    `ThenBy`/`ThenByDescending`), `Skip`, `Take`, `Distinct`, `Select`, `GroupBy` and `SelectMany` (a navigation of the
    element only) are each exactly a quoted `Then` step: the same expression, the same allowlist validation (rules 1-5
    below; additional roots only in `Where`) and the same mutation-safe flag (`Where` keeps it, every other operator
    clears it). An operator the allowlist rejects has no method, and the recipe has no `IQueryable`, enumerator or
    `AsQueryable()`; query syntax works through the matching method names.
  - **`Then`.** `Then` stays the escape hatch for the remaining allowlisted operators (`SkipWhile`, `TakeWhile`,
    `TakeLast`, `DistinctBy`, `ThenInclude`, ...). `Then(q => q.OrderBy(..).Skip(..).Take(..))` adds a quoted shaping step. The expression is never
    invoked: at execution its parameter is replaced by `source.Where(P)`. It is validated at once, before any snapshot
    or I/O, and does not depend on grants. Rules: (1) a call chain whose innermost source is the parameter, used exactly
    once; (2) only allowlisted operators (`Where`, `SkipWhile`, `TakeWhile`, `Skip`, `Take`, `SkipLast`, `TakeLast`,
    `Distinct`, `DistinctBy`, `OfType`, the ordering operators, non-indexed `Select`, `Cast`, `GroupBy` without a
    comparer, and `SelectMany` over a navigation of its own parameter) plus the executor's pass-through operators;
    `Concat`, `Union`, `Intersect`, `Except`, `Join`, `GroupJoin`, `Zip`, `Append`, `Prepend`, `DefaultIfEmpty`,
    `AsQueryable`, `IgnoreQueryFilters` and `FromSql*` are rejected because they add or substitute rows; (3) an
    additional `IQueryable` root (a captured `DbSet`, `db.Set<X>()`, another query) is admitted only inside the lambdas
    of `Where`, `SkipWhile` and `TakeWhile`, and rejected in every selector, key and terminal selector; (4) navigations
    through a lambda's own parameter are allowed. Every output element therefore derives from an authorized row, a
    group of authorized rows or a navigation of one. Combine two authorized sets with two recipes joined in memory.
  - **Terminals** are closed and each is one authorization operation: `ToListAsync` (a buffered `List<T>`),
    `FirstOrNoneAsync` and `SingleOrNoneAsync` (`Option<T>`; more than one row for `Single` is
    `Left(InvalidOperationException)`), `CountAsync`, `LongCountAsync`, `AnyAsync`, `SumAsync` (empty is 0),
    `MinAsync` and `MaxAsync` (`Option<TValue>`), `AverageAsync` (`Option<double>`, `Option<decimal>` for a `decimal`
    selector), `ExecuteDeleteAsync` and `ExecuteUpdateAsync`. `Either` cannot carry a null result, so "no row" is
    `None`, never `Left`, and a projected `null` element is `None` too (a value of 0 is `Some(0)`).
    `RequireSome(() => new NotFoundException(..))` from `NEvo.Core` turns `Right(None)` of a single-row read into
    `Left`, so absent and invisible rows look the same. A terminal checks the frame (a handle outside its frame throws), gets a
    fresh snapshot (`Left(AccessResolutionException)` or `OperationCanceledException` on failure, never an empty
    result), builds `Where(P)` on the root first, then the shapes, then the terminal operator, and runs the executor,
    which must finish materialization and dispose every reader before the task completes. Provider and database errors
    come back as `Left`. Repeating a recipe re-authorizes each time. There is no generic terminal callback; write a grouped
    aggregate as a shape (`GroupBy(..).Select(g => new { g.Key, Total = g.Sum(..) })`) followed by `ToListAsync`.
  - **Why no `IQueryable` is returned.** An authorized `IQueryable` would escape the snapshot's freshness and the frame
    (a reader or lazy sequence could be enumerated after revocation or after the frame ended). Materialized data stays
    usable after the call.
  - **Executors.** `IAuthorizedQueryExecutor` is chosen by `source.Provider`. Contract: complete materialization and
    disposal of every reader, command and enumerator before the task completes (also on exception and cancellation);
    never return a lazy sequence; never retain an expression; return `Proven` from `ProveUpdateDisjoint` only for a
    real proof against the actual mapping of the given source (otherwise `Overlap` or `Unprovable`); execute an update
    plan exactly as given. Executors are trusted code, like a query provider. The built-in `EnumerableQueryExecutor`
    handles LINQ-to-objects (`EnumerableQuery<T>`, `AsQueryable()`) synchronously and has no bulk support.
  - **Bulk operations** run only on recipes made of `Where` steps (plus pass-through `TagWith`/`AsTracking`), only on an
    executor with `SupportsBulk`, and return the affected row count. Otherwise they throw before the frame check and any
    I/O. `ExecuteUpdateAsync(setters)` turns the write-only `AuthorizedUpdateSetters<T>` into an immutable
    `AuthorizedUpdatePlan<T>` (internal constructor; an empty plan or a repeated target throws; value expressions may
    not reference a query). An executor translates each `AuthorizedAssignment<T>` through
    `Accept(IAuthorizedAssignmentVisitor<T, TResult>)` without reflection, for both the constant and the computed form.
  - **Bulk-setter policy (fail closed).** A filtered `UPDATE` checks only the rows' current state, so an update must
    never change a member that the permission's scope or conditions read. Before the frame check, the snapshot or any
    I/O, the core computes the `ProtectedPath`s of `(permission, T)` without a model: every dimension binding selector
    and every kind-2 condition, as whole member chains (`i => i.Project.Customer.RegionId` is one segment); a nested lambda
    over a collection continues the path with a new segment (`[i => i.Lines, l => l.Product.CategoryId]`). A binding or
    condition that uses the parameter other than as the start of a member chain, contains an additional query root, or
    has a nested lambda whose parameter is not bound to a member chain is `Unanalyzable(reason)`. The core then asks
    `executor.ProveUpdateDisjoint(source, paths, plan)`; an exception counts as `Unprovable`. Only `Proven` runs the
    update; `Overlap` and `Unprovable` (and any unanalyzable path) throw `AuthorizationConfigurationException` naming the
    protected path, the target and the reason. The proof examines targets, never values, so both setter forms are
    covered. Scope-changing updates use the checked per-resource path: load with `Query(..).SingleOrNoneAsync`,
    `EnsureAsync` on the destination, mutate the entity and save in the handler transaction.
  - **Lazy-loading caveat.** Related data reached through a navigation of an authorized row is not authorized
    separately. Lazy-loading proxies load it with no authorization filter, so they are outside the contract; use
    explicit `Include` or a projection.

Compiled consumer examples (api-draft §0-§4, §6, and the local-roles registration of §7) live in
`samples/NEvo.Documentation.Samples` and run on SQLite in `tests/NEvo.Documentation.Samples.Tests`. The EF Core
executor is documented in [`NEvo.Authorization.EntityFramework`](NEvo.Authorization.EntityFramework.md).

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
and startup validation, local roles, frames, point checks and authorized queries (`tests/NEvo.Authorization.TestExecutor/` is a
separate-assembly executor that uses only the public API). The legacy abstractions are exercised indirectly through
[`NEvo.Web.Authorization`](NEvo.Web.Authorization.md)'s test suite
(`tests/NEvo.Web.Authorization.Tests/`).
