# Public API draft

This draft covers the approved model only (decisions.md). Signatures are binding in shape.
Small naming adjustments during implementation must keep the semantics in
architecture.md. Representative snippets are compiled as part of the first foundation
Task. A deviation found then is reported, not silently patched (escalation rule).

Every current public type of `NEvo.Authorization`, `NEvo.Messaging.Authorization` and
`NEvo.Web.Authorization` is **removed** (DEC-12):

| Removed | Replaced by |
|---|---|
| `AuthDataScope`, `Role<T>`, `IRole`, `IRoleProvider<T>` | Scope dimensions, `LocalRoles` |
| `Permission<T>`, `IPermission`, `PermissionExtensions.Wildcard` | `IPermissionDefinition`, `Grant`, `ScopeConstraint.Unrestricted` |
| `IPermissionProvider<T>`, `PermissionProvider<T>`, `IPermissionMapper<T>` | `IAccessProvider`, `GrantNormalizer` |
| `IUserProvider<,>`, `User<T>`, `ICurrentUser<,>`, `CurrentUser<,>`, `CurrentUserUnavailableException` | `ExecutionIdentity`, `ICurrentIdentity`, `IdentityUnavailableException` |
| `UserContext<,>`, `UserContextMiddleware<,,>`, `MessageContextExtensions.GetUserContext` | `AuthorizationFeature`, `AuthorizationContextMiddleware` |
| `AllowPermissionAttribute`, `IDataScopeMessageValidator`, `ValidatePermissionMiddleware<,>` | `RequirePermissionAttribute<T>`, scope bindings, `PermissionEnforcementMiddleware` |
| `ClaimRoleProvider<T>`, `ClaimUserProvider<,>`, `DefaultClaimUserProvider<T>`, `IUserClaimsProvider`, `UserClaimsProvider`, `ClaimsExtensions`, `AddClaimsAuthorization<,,,>` | `HttpExecutionIdentitySource`, `LocalRoles.AssignFromClaim` |

## Package placement & dependencies

| Package | Public surface | New references |
|---|---|---|
| `NEvo.Transactions` (new, DEC-19, DEC-20) | Application surface: `ITransactionalExecutor`, `TransactionPolicy`, `TransactionalOptions`, `AddTransactionalExecution`. Library extension points: `IExecutionLifecycleObserver` + completion records, `IExecutionScopeAccessor`, `IExecutionScope`, `ExecutionOutcomeTree`. Moved from `NEvo.Messaging.Transactions`: `ITransactionProvider`, `ITransactionBoundary`, `ITransactionContext`, `TransactionOptions`, `TransactionPropagation`, `TransactionCompletionState`, `TransactionRetryMode`, `TransactionRetryOptions`, transaction exceptions; `ResolvedTransactionPolicy` → `TransactionPolicy` | `NEvo.Core`, `Microsoft.Extensions.DependencyInjection.Abstractions`, `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.Options` |
| `NEvo.EntityFramework` (changed) | `EfTransactionProvider : ITransactionProvider` (moved from `NEvo.Messaging.EntityFramework`); the existing `AddEntityFrameworkTransactions<TDbContext>()` now also registers the provider and the engine | `NEvo.Transactions` |
| `NEvo.Authorization` | Identity, permissions, registry, scopes, grants, normalizer, bindings, `IAuthorizer`, providers, local roles, exceptions, `AuthorizedQuery<T>`, `IAuthorizedQueryExecutor` (built-in LINQ-to-objects executor), `AddNevoAuthorization` | none |
| `NEvo.Authorization.EntityFramework` (new) | `AddEntityFrameworkQueries` (EF Core `IAuthorizedQueryExecutor`: lists, scalars, bulk delete/update) | `NEvo.Authorization`, `Microsoft.EntityFrameworkCore.Relational` (latest 10.0.x, DEC-13; store-column metadata for the update proof; owner decision on note 9ebf31ff) |
| `NEvo.Messaging` | `ReservedHeaders`, `IInboundHeaderPolicy`; transaction types now imported from `NEvo.Transactions`; `TransactionalAttribute.ToPolicy()`; `TransactionalMessagingOptions` shared defaults forward to `TransactionalOptions` (policy resolution, the attribute and message-specific defaults stay) | `NEvo.Transactions` |
| `NEvo.Messaging.Authorization` | `AuthorizationFeature`, middlewares, `AddMessageAuthorization` builder extension | none |
| `NEvo.Web.Authorization` | HTTP identity source, policy adapter, `RequirePermission<T>()` endpoint extension, `AddHttpIdentity` | none |
| `NEvo.Audit` (new, DEC-22) | `IAuditedExecutor`, `IAuditLog`, `AuditEvent`, `AuditOutcome`, `[Audited]`, `IAuditReasonCode`, `AuditOptions`, `AddNevoAudit`; extension points `NEvo.Audit.Extensibility` (full API: **audit.md §6**) | `NEvo.Transactions`, `NEvo.Authorization`, `Microsoft.Extensions.Diagnostics.HealthChecks.Abstractions` |
| `NEvo.Audit.EntityFramework` (new) | `AddEntityFrameworkLog<TContext>`, `ApplyNevoAudit`, `AuditRecord`, `AuditRecords()` | `NEvo.Audit`, `NEvo.EntityFramework`, `Microsoft.EntityFrameworkCore.Relational` |
| `NEvo.Messaging.Audit` (new) | `AddMessageAudit`, `MessageAuditOptions` | `NEvo.Audit`, `NEvo.Messaging` |
| `NEvo.Transactions` / `NEvo.EntityFramework` (additions, audit.md §8) | `ExecutionScopeOutcome.IsReplacedAttempt`, `ExecutionOutcomeTree.IsReplacedWork`, `ExecutionScopeEntries<T>`, `IExecutionScopeEntry` (extensibility); coordinator commit-ownership interceptor | none |
| `NEvo.Iam` | IAM options, provider, catalog, roles, access, audit contracts, CQRS messages | `NEvo.Authorization`, `NEvo.Messaging.Cqrs`, `NEvo.EntityFramework`, `Microsoft.EntityFrameworkCore.Relational` |
| `NEvo.Iam.Web` | `MapNevoIam()` | `NEvo.Iam`, `NEvo.Messaging.Web`, `NEvo.Web.Authorization` |
| `NEvo.Iam.Identity` | `AddNevoIamIdentity`, `MapNevoIamIdentity` | `NEvo.Iam`, `NEvo.Web.Authorization`, `OpenIddict.AspNetCore` (latest), `OpenIddict.EntityFrameworkCore` (latest), `Microsoft.AspNetCore.Identity.EntityFrameworkCore` (10.0.x latest) |

## Public types and interfaces

### API audiences (design-review 16, DEC-21)

Application code needs only the **application-facing** namespaces. Extension points live in
`*.Extensibility` namespaces, so ordinary development never sees execution scopes, snapshot
management, transaction coordination or lifecycle observers.

| Audience | Namespace | Types |
|---|---|---|
| Application | `NEvo.Authorization` | permission definitions (`IPermissionDefinition`, `Permission.Define`, `ScopeDimension<T>`, `PermissionId`, `PermissionDescriptor`), `RequirePermissionAttribute<T>`, bindings (`IScopeBindingProvider`, `ScopeBindingBuilder`, `ConditionContext`, `IPointCondition<T>`), `IAuthorizer`, `PermissionRequest`, `AuthorizedQuery<T>`, `AuthorizedOrderedQuery<T>`, `AuthorizedUpdateSetters<T>`, `Principal`, `ExecutionIdentity`, `ICurrentIdentity`, `IExecutionIdentityScope` (trusted jobs), `Grant`, the exceptions, `NevoAuthorizationBuilder`, `NevoAuthorizationOptions`, the local-roles builders |
| Application (advanced) | `NEvo.Authorization` | `PermissionAccess`: an explicit handle for early failure, grant inspection and frame pinning |
| Application | `NEvo.Authorization.EntityFramework` | `AsNoTracking()` and `Include(...)` on recipes; `AddEntityFrameworkQueries()` |
| Application | `NEvo.Transactions` | `ITransactionalExecutor`, `TransactionPolicy`, `TransactionPropagation`, `TransactionRetryMode`, `TransactionalOptions`, `TransactionRetryOptions`, the transaction exceptions, `AddTransactionalExecution()` |
| Application | `NEvo.Messaging.Transactions` | `[Transactional]`, `TransactionalMessagingOptions` (unchanged) |
| Application | `NEvo.Core` | `RequireSome` (existing helper; one overload added) |
| Extension point | `NEvo.Authorization.Extensibility` | `IAccessProvider`, `AccessRequest`, `AccessSource`, `RoleDefinition`, `RoleAssignment`, `AccessProviderCapabilities`, `GrantNormalizer` and its results, `AccessSnapshot`, `AccessSnapshotMemo`, `IAuthorizationExecutionState(Provider)`, `IExecutionIdentitySource`, `IExecutionIdentityAccessor`, `IPermissionRegistry`, `ScopeConstraint`, `GrantProvenance`, `IAuthorizedQueryExecutor`, `AuthorizedUpdatePlan<T>`, `AuthorizedAssignment<T>`, `IAuthorizedAssignmentVisitor<T, TResult>`, `ProtectedPath`, `UpdateDisjointness` |
| Extension point | `NEvo.Transactions.Extensibility` | `ITransactionProvider`, `ITransactionBoundary`, `ITransactionContext`, `TransactionOptions`, `TransactionCompletionState`, `IExecutionScope`, `IExecutionScopeAccessor`, `ExecutionItems`, `IExecutionLifecycleObserver` and its records, `ExecutionOutcomeTree` |

Every snippet under "Consumer usage examples" uses application namespaces only.


### NEvo.Authorization: identity

```csharp
namespace NEvo.Authorization;

public enum PrincipalKind { User, Service, System }

public sealed record Principal(PrincipalKind Kind, string Id)   // Id non-empty; (Kind, Id) is the identity key
{
    public string ToKey();                          // "user:<id>" | "service:<id>" | "system:<id>"
    public static Principal ParseKey(string key);   // throws ArgumentException on malformed key (programmer/config error)
}

public sealed record ExecutionIdentity(Principal Actor, Option<Principal> Subject)
{
    public Principal Effective => Subject.IfNone(Actor);
    [JsonIgnore] public ClaimsPrincipal? ActorClaims { get; init; }   // in-memory only, never serialized/propagated
    public static ExecutionIdentity For(Principal actor, ClaimsPrincipal? claims = null);
    public static ExecutionIdentity System(string jobName);           // PrincipalKind.System
}

public interface IExecutionIdentitySource
{
    int Priority { get; }                         // lower = asked first
    Option<ExecutionIdentity> TryGetIdentity();
}

public interface IExecutionIdentityAccessor { Option<ExecutionIdentity> Identity { get; } }

public interface IExecutionIdentityScope        // trusted code only: background jobs, hosted consumers, tests
{
    /// Opens a new authorization frame (identity + its own empty memo) on the AsyncLocal frame stack.
    /// Disposing restores the previous frame unchanged (its memo included). Frames never share memos.
    IDisposable Begin(ExecutionIdentity identity);
}

/// Identity only — no grants. Resolution fails with IdentityUnavailableException (thrown at
/// construction, as CurrentUser does today) so ES decision-method injection keeps its contract.
public interface ICurrentIdentity { ExecutionIdentity Identity { get; } }
```

### NEvo.Authorization: permissions and scopes

```csharp
public readonly record struct PermissionId           // ^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+$
{
    public string Value { get; }
    public static PermissionId Parse(string value);   // throws ArgumentException (programmer error)
}

public abstract class ScopeDimension(string id)       // id: ^[a-z][a-z0-9-]*$
{
    public string Id { get; } = id;
    public abstract Type ValueType { get; }
}

public sealed class ScopeDimension<T>(string id) : ScopeDimension(id) where T : IParsable<T>
{
    public override Type ValueType => typeof(T);
    // wire value <-> T using invariant culture; unparseable wire value => constraint invalid (fails closed)
}

public sealed record PermissionDescriptor(
    PermissionId Id,
    string DisplayName,
    string? Group,
    IReadOnlyList<ScopeDimension> Dimensions)
{
    public bool IsScoped => Dimensions.Count > 0;
}

public static class Permission
{
    public static PermissionDescriptorBuilder Define(string id, string displayName);
}
public sealed class PermissionDescriptorBuilder
{
    public PermissionDescriptorBuilder InGroup(string group);
    public PermissionDescriptorBuilder ScopedBy(params ScopeDimension[] dimensions);
    public static implicit operator PermissionDescriptor(PermissionDescriptorBuilder builder);
}

public interface IPermissionDefinition
{
    static abstract PermissionDescriptor Descriptor { get; }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequirePermissionAttribute<TPermission> : Attribute, IRequirePermission
    where TPermission : IPermissionDefinition
{
    public PermissionDescriptor Permission => TPermission.Descriptor;
}
public interface IRequirePermission { PermissionDescriptor Permission { get; } }   // non-generic read access

public interface IPermissionRegistry
{
    IReadOnlyCollection<PermissionDescriptor> All { get; }
    Option<PermissionDescriptor> Find(PermissionId id);
}
```

### NEvo.Authorization: grants, snapshot, providers

```csharp
namespace NEvo.Authorization.Extensibility;   // extension points (Grant stays in NEvo.Authorization)

public abstract record ScopeConstraint
{
    public sealed record Values(IReadOnlySet<string> Items) : ScopeConstraint;   // empty = no access
    public sealed record Unrestricted() : ScopeConstraint;                        // explicit only
}

// Grant itself is declared in NEvo.Authorization (application data returned by GetGrantsAsync):
public sealed record Grant(
    PermissionId Permission,
    IReadOnlyDictionary<string, ScopeConstraint> Constraints,   // key = ScopeDimension.Id
    GrantProvenance? Provenance = null);

public sealed record GrantProvenance(string Source, string? RoleId, string? AssignmentId);

public sealed record AccessSnapshot(
    ExecutionIdentity Identity,
    IReadOnlyList<Grant> Grants,          // normalized, registry-filtered
    DateTimeOffset ResolvedAt,
    string? Revision);

[Flags]
public enum AccessProviderCapabilities { None = 0, Grants = 1, SubjectResolution = 2 /* 4 reserved: Decisions */ }

public sealed record AccessRequest(ExecutionIdentity Identity);

public interface IAccessProvider
{
    AccessProviderCapabilities Capabilities { get; }
    /// Returns raw access input; the framework normalizes it. Must not return Right on outage.
    Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken);
}

/// Raw, pre-normalization input (roles, assignments, direct grants) — shared by local RBAC and IAM.
public sealed record AccessSource(
    IReadOnlyList<RoleDefinition> Roles,
    IReadOnlyList<RoleAssignment> Assignments,
    IReadOnlyList<Grant> DirectGrants,
    string? Revision);

public sealed record RoleDefinition(string RoleId, IReadOnlyCollection<PermissionId> Permissions);

public sealed record RoleAssignment(
    string AssignmentId,
    string RoleId,
    IReadOnlyDictionary<string, ScopeConstraint> Scope,                                  // S
    IReadOnlyDictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>> Restrictions); // R[p] ⊆ S

public static class GrantNormalizer
{
    public static NormalizationResult Normalize(AccessSource source, IPermissionRegistry registry);
}
public sealed record NormalizationResult(IReadOnlyList<Grant> Grants, IReadOnlyList<GrantDiagnostic> Diagnostics);
public sealed record GrantDiagnostic(GrantDiagnosticKind Kind, string Message, GrantProvenance? Provenance);
public enum GrantDiagnosticKind
{
    UnknownPermission, UndeclaredDimension, MissingDeclaredDimension,
    RestrictionNotSubset, UnparseableValue, UnknownRole,
    RestrictionOnUngrantedPermission   // local roles only (DEC-34)
}
```

### NEvo.Authorization: bindings and conditions

```csharp
public interface IScopeBindingProvider { void Configure(ScopeBindingBuilder bindings); }

public sealed class ScopeBindingBuilder
{
    public ResourceBindingBuilder<T> For<T>();
}
public sealed class ResourceBindingBuilder<T>
{
    // dimension membership: grant values ∋ selector(resource)
    public ResourceBindingBuilder<T> Dimension<TValue>(ScopeDimension<TValue> dimension, Expression<Func<T, TValue>> selector)
        where TValue : IParsable<TValue>;

    // kind-2: expressible condition, ANDed into the grant predicate for that permission
    public ResourceBindingBuilder<T> Condition<TPermission>(Expression<Func<T, ConditionContext, bool>> condition)
        where TPermission : IPermissionDefinition;

    // kind-3: point-only; Query/IsAllowedAsync for TPermission on T throw (use EnsureAsync)
    public ResourceBindingBuilder<T> PointOnlyCondition<TPermission, TCondition>()
        where TPermission : IPermissionDefinition
        where TCondition : class, IPointCondition<T>;
}

public sealed record ConditionContext(Principal Actor, Principal Effective);   // values inlined as constants

public interface IPointCondition<in T>
{
    Task<Either<Exception, bool>> EvaluateAsync(T resource, ConditionContext context, CancellationToken cancellationToken);
}
```

### NEvo.Authorization: execution-state seam (no messaging reference)

```csharp
namespace NEvo.Authorization.Extensibility;   // extension points (Grant stays in NEvo.Authorization)

/// Thread-safe holder of ONE frame's snapshot (DEC-09: lazy, refresh on expiry, fail closed).
/// - Resolves only when called (never on frame creation).
/// - If missing, or older than maxAge: resolves/refreshes; concurrent callers share one in-flight call.
/// - On refresh failure/cancellation returns Left and keeps NO usable expired snapshot for authorization
///   (the expired snapshot is discarded; Current becomes None).
/// - Failures and cancellation are not memoized.
public sealed class AccessSnapshotMemo
{
    public Option<AccessSnapshot> Current { get; }   // diagnostics only; authorization always goes through GetOrResolveAsync
    public Task<Either<Exception, AccessSnapshot>> GetOrResolveAsync(
        Func<CancellationToken, Task<Either<Exception, AccessSnapshot>>> resolve,
        TimeSpan maxAge, CancellationToken cancellationToken);
}

/// The innermost authorization frame.
public interface IAuthorizationExecutionState
{
    Option<ExecutionIdentity> Identity { get; }
    AccessSnapshotMemo Memo { get; }                   // belongs to this frame only
    void RecordAccessUse(PermissionId permission);    // no-op when no handler invocation is tracked
}

public interface IAuthorizationExecutionStateProvider   // default: AsyncLocal frame stack + DI-scope root frame;
{                                                       // Messaging.Authorization adds the handler-tracking sink
    IAuthorizationExecutionState Current { get; }
}
```

### NEvo.Authorization: authorizer and access

```csharp
namespace NEvo.Authorization;

public interface IAuthorizer   // scoped
{
    PermissionRequest For<TPermission>() where TPermission : IPermissionDefinition;
    PermissionRequest For(PermissionDescriptor permission);   // throws AuthorizationConfigurationException if not registered
}

/// The common path. Every operation uses the CURRENT frame and a snapshot fresh at the operation's start (DEC-09).
public readonly struct PermissionRequest
{
    public PermissionDescriptor Permission { get; }

    /// Grant-free recipe over `source`; synchronous, no I/O. Bound to the frame current at this call (like a handle).
    /// Throws AuthorizationConfigurationException for a missing binding, a kind-3 condition for (Permission, T) or a source
    /// whose provider has no executor. Without an established identity every terminal returns Left(IdentityUnavailableException).
    public AuthorizedQuery<T> Query<T>(IQueryable<T> source);

    public Task<Either<Exception, Unit>> EnsureGrantedAsync(CancellationToken cancellationToken);                 // presence
    public Task<Either<Exception, Unit>> EnsureAsync<TResource>(TResource resource, CancellationToken cancellationToken);   // scope + kind-2 + kind-3
    public Task<Either<Exception, bool>> IsAllowedAsync<TResource>(TResource resource, CancellationToken cancellationToken); // scope + kind-2

    /// Advanced: an explicit handle (early identity/resolution failure, grant inspection, frame pinning).
    public Task<Either<Exception, PermissionAccess>> GetAccessAsync(CancellationToken cancellationToken);
}

/// Advanced handle bound to (frame, permission) — NOT to a snapshot. Every operation obtains the frame's snapshot
/// fresh at the operation's start (refreshing an expired one; DEC-09) and fails closed if that fails.
/// No synchronous checks exist. Using a handle under another frame throws AuthorizationConfigurationException.
public sealed class PermissionAccess
{
    public PermissionDescriptor Permission { get; }
    public ExecutionIdentity Identity { get; }

    public Task<Either<Exception, bool>> IsGrantedAsync(CancellationToken cancellationToken);                 // ≥1 applicable grant
    public Task<Either<Exception, IReadOnlyList<Grant>>> GetGrantsAsync(CancellationToken cancellationToken); // inspection
    public AuthorizedQuery<T> Query<T>(IQueryable<T> source);                                                  // same recipe as PermissionRequest.Query
    public Task<Either<Exception, bool>> IsAllowedAsync<T>(T resource, CancellationToken cancellationToken); // scope + kind-2
    public Task<Either<Exception, Unit>> EnsureAsync<T>(T resource, CancellationToken cancellationToken);    // + kind-3
}

/// Immutable, grant-free query recipe. Exposes no IQueryable/IEnumerable/IAsyncEnumerable/enumerator.
/// Every terminal is ONE authorization operation: frame check → fresh snapshot (refresh on expiry; DEC-09)
/// → source.Where(P) → spliced shapes → terminal operator → provider executor that buffers/reads and DISPOSES
/// the reader before the task completes. Repeated calls re-authorize. Results are materialized data.
public class AuthorizedQuery<T>       // constructor internal; only NEvo.Authorization creates recipes
{
    // ---- Typed shaping: each operator IS a quoted Then step (same allowlist validation, same mutation-safe flag:
    //      Where keeps it, every other operator clears it). Rejected operators have no method.
    public AuthorizedQuery<T> Where(Expression<Func<T, bool>> predicate);           // extra IQueryable roots allowed only here
    public AuthorizedOrderedQuery<T> OrderBy<TKey>(Expression<Func<T, TKey>> key);
    public AuthorizedOrderedQuery<T> OrderByDescending<TKey>(Expression<Func<T, TKey>> key);
    public AuthorizedQuery<T> Skip(int count);
    public AuthorizedQuery<T> Take(int count);
    public AuthorizedQuery<T> Distinct();
    public AuthorizedQuery<TOut> Select<TOut>(Expression<Func<T, TOut>> selector);
    public AuthorizedQuery<IGrouping<TKey, T>> GroupBy<TKey>(Expression<Func<T, TKey>> key);
    public AuthorizedQuery<TOut> SelectMany<TOut>(Expression<Func<T, IEnumerable<TOut>>> navigation);   // navigation of the element only

    /// Escape hatch for the remaining allowlisted operators (SkipWhile, TakeWhile, TakeLast, DistinctBy, ThenInclude, ...).
    /// Quoted, never invoked; validated here before any snapshot or I/O (architecture §3b rules 1–5). Violations throw
    /// AuthorizationConfigurationException.
    public AuthorizedQuery<TOut> Then<TOut>(Expression<Func<IQueryable<T>, IQueryable<TOut>>> shape);

    // ---- Terminals (materialized; absence is Option, never a nullable default)
    public Task<Either<Exception, IReadOnlyList<T>>> ToListAsync(CancellationToken cancellationToken);   // List<T>
    public Task<Either<Exception, Option<T>>> FirstOrNoneAsync(CancellationToken cancellationToken);
    public Task<Either<Exception, Option<T>>> SingleOrNoneAsync(CancellationToken cancellationToken);    // >1 row → Left(InvalidOperationException)
    public Task<Either<Exception, int>> CountAsync(CancellationToken cancellationToken);
    public Task<Either<Exception, long>> LongCountAsync(CancellationToken cancellationToken);
    public Task<Either<Exception, bool>> AnyAsync(CancellationToken cancellationToken);

    // Element selectors are validated like shapes: they must not reference a query.
    public Task<Either<Exception, TValue>> SumAsync<TValue>(Expression<Func<T, TValue>> selector, CancellationToken cancellationToken)
        where TValue : struct, INumber<TValue>;                                                         // empty → 0
    public Task<Either<Exception, Option<TValue>>> MinAsync<TValue>(Expression<Func<T, TValue>> selector, CancellationToken cancellationToken);
    public Task<Either<Exception, Option<TValue>>> MaxAsync<TValue>(Expression<Func<T, TValue>> selector, CancellationToken cancellationToken);
    public Task<Either<Exception, Option<double>>> AverageAsync<TValue>(Expression<Func<T, TValue>> selector, CancellationToken cancellationToken)
        where TValue : struct, INumber<TValue>;
    public Task<Either<Exception, Option<decimal>>> AverageAsync(Expression<Func<T, decimal>> selector, CancellationToken cancellationToken);

    // Bulk: EF executor only; mutation-safe (Where-only) recipes only; affected row count. Otherwise
    // AuthorizationConfigurationException before any I/O. ExecuteUpdateAsync additionally enforces the
    // bulk-setter policy: the executor must PROVE (on the source's actual mapping) that no setter target can change
    // a path read by a dimension binding of T or a kind-2 condition of (Permission, T); Overlap or Unprovable
    // throws AuthorizationConfigurationException before any I/O (both overloads; values are irrelevant).
    // Scope-changing updates use Query(..).SingleOrNoneAsync + EnsureAsync(destination) + save.
    public Task<Either<Exception, int>> ExecuteDeleteAsync(CancellationToken cancellationToken);
    public Task<Either<Exception, int>> ExecuteUpdateAsync(Action<AuthorizedUpdateSetters<T>> setters, CancellationToken cancellationToken);
}

public sealed class AuthorizedOrderedQuery<T> : AuthorizedQuery<T>
{
    public AuthorizedOrderedQuery<T> ThenBy<TKey>(Expression<Func<T, TKey>> key);
    public AuthorizedOrderedQuery<T> ThenByDescending<TKey>(Expression<Func<T, TKey>> key);
}

/// User-facing, write-only builder. Its content becomes an immutable AuthorizedUpdatePlan<T>.
public sealed class AuthorizedUpdateSetters<T>
{
    public AuthorizedUpdateSetters<T> SetProperty<TProperty>(Expression<Func<T, TProperty>> property, TProperty value);
    public AuthorizedUpdateSetters<T> SetProperty<TProperty>(Expression<Func<T, TProperty>> property, Expression<Func<T, TProperty>> value);
}
```

```csharp
namespace NEvo.Core;   // existing class EitherAsyncExtensions; one overload added (same semantics as the EitherAsync one)

public static Task<Either<TLeft, TRight>> RequireSome<TLeft, TRight>(this Task<Either<TLeft, Option<TRight>>> source, Func<TLeft> onNone);
```

```csharp
namespace NEvo.Authorization.Extensibility;   // query-executor extension point; not needed by application code

/// Immutable, validated plan handed to executors. Created only by NEvo.Authorization (internal constructor):
/// non-empty, unique targets, value expressions validated (no additional roots).
public sealed class AuthorizedUpdatePlan<T>
{
    public IReadOnlyList<AuthorizedAssignment<T>> Assignments { get; }
}

public enum AuthorizedAssignmentKind { Constant, Computed }

public abstract class AuthorizedAssignment<T>          // sealed generic subclasses are internal
{
    public LambdaExpression Target { get; }              // e.g. x => x.Status or x => EF.Property<Guid>(x, "CompanyKey")
    public Type PropertyType { get; }
    public AuthorizedAssignmentKind Kind { get; }
    public object? ConstantValue { get; }                // Kind == Constant
    public LambdaExpression? ValueExpression { get; }    // Kind == Computed
    public abstract TResult Accept<TResult>(IAuthorizedAssignmentVisitor<T, TResult> visitor);  // typed, reflection-free
}

public interface IAuthorizedAssignmentVisitor<T, out TResult>
{
    TResult VisitConstant<TProperty>(Expression<Func<T, TProperty>> target, TProperty value);
    TResult VisitComputed<TProperty>(Expression<Func<T, TProperty>> target, Expression<Func<T, TProperty>> value);
}

/// A complete member-access path read by a binding or kind-2 condition of (Permission, T). Segment 0 is rooted at
/// the resource parameter; each further segment is rooted at a nested lambda parameter ranging over the previous
/// segment's (collection) navigation, e.g. [i => i.Lines, l => l.Product.CategoryId]. Executors must resolve
/// EVERY step (not just the first navigation) against the actual store.
public sealed class ProtectedPath
{
    public IReadOnlyList<LambdaExpression> Segments { get; }   // empty when Unanalyzable
    public string? UnanalyzableReason { get; }                // whole-entity use, additional root, unbound nested lambda
    public bool IsUnanalyzable => UnanalyzableReason is not null;
    public string Origin { get; }                              // e.g. "binding Company of Invoice" / "condition #2 of (update, Invoice)"
}

public abstract record UpdateDisjointness
{
    public sealed record Proven() : UpdateDisjointness;
    public sealed record Overlap(ProtectedPath Protected, LambdaExpression Target, string Column) : UpdateDisjointness;  // "schema.table.column"
    public sealed record Unprovable(string Reason) : UpdateDisjointness;
}

/// Extension point: one executor per query provider, selected by source.Provider. CONTRACT: the returned task
/// completes only after full materialization (rows buffered into List<T>, scalar or row count read) AND
/// disposal of every reader/command/enumerator, including on exception and cancellation; never returns a lazy
/// sequence; never retains the expression. Provider/database errors → returned as Left by AuthorizedQuery.
public interface IAuthorizedQueryExecutor
{
    bool CanExecute(IQueryProvider provider);
    /// Provider operators that do not change row membership (EF: AsNoTracking, Include, ThenInclude, TagWith, ...).
    IReadOnlySet<MethodInfo> PassThroughShapeOperators { get; }
    /// Model-aware, I/O-free proof that no assignment target can change any protected path, against the ACTUAL
    /// mapping of `source` (EF: EntityQueryRootExpression.EntityType of source.Expression; every path step resolved
    /// to relational IColumns incl. shadow FKs, table splitting and self-references; read ∩ write columns must be
    /// empty; views/SQL queries, computed or on-update columns, declared triggers, non-relational models → Unprovable). Return Proven only for a real proof; otherwise Overlap/Unprovable.
    /// An exception is treated as Unprovable. Only Proven lets ExecuteUpdateAsync run.
    UpdateDisjointness ProveUpdateDisjoint<TElement>(IQueryable<TElement> source,
        IReadOnlyList<ProtectedPath> protectedPaths, AuthorizedUpdatePlan<TElement> plan);
    Task<List<TElement>> ToListAsync<TElement>(IQueryable<TElement> query, CancellationToken cancellationToken);
    Task<TResult> ExecuteScalarAsync<TResult>(IQueryProvider provider, Expression scalarExpression, CancellationToken cancellationToken);
    bool SupportsBulk { get; }
    Task<int> ExecuteDeleteAsync<TElement>(IQueryable<TElement> query, CancellationToken cancellationToken);
    /// Executes the plan exactly as given (translate each assignment via Accept(visitor)).
    Task<int> ExecuteUpdateAsync<TElement>(IQueryable<TElement> query, AuthorizedUpdatePlan<TElement> plan, CancellationToken cancellationToken);
}
// Built in (NEvo.Authorization): EnumerableQueryExecutor (EnumerableQuery<T> / AsQueryable(); synchronous, no bulk).
```

### NEvo.Authorization.EntityFramework (new)

```csharp
public static class AuthorizationEntityFrameworkBuilderExtensions
{
    /// Registers EntityFrameworkQueryExecutor for EF Core IAsyncQueryProvider sources:
    /// lists via AsAsyncEnumerable with `await using` into List<T>; scalars via IAsyncQueryProvider.ExecuteAsync;
    /// bulk via ExecuteDeleteAsync / ExecuteUpdateAsync.
    public static NevoAuthorizationBuilder AddEntityFrameworkQueries(this NevoAuthorizationBuilder builder);
}

namespace NEvo.Authorization.EntityFramework;
/// EF pass-through shaping on recipes; each is a validated Then step (executor pass-through operators).
public static class AuthorizedQueryEntityFrameworkExtensions
{
    public static AuthorizedQuery<T> AsNoTracking<T>(this AuthorizedQuery<T> query) where T : class;
    public static AuthorizedQuery<T> Include<T, TProperty>(this AuthorizedQuery<T> query, Expression<Func<T, TProperty>> navigation) where T : class;
}
```

### NEvo.Authorization: local roles

```csharp
public sealed class LocalRolesBuilder
{
    public LocalRoleBuilder Role(string roleId);
    public LocalRolesBuilder AssignFromClaim(string claimType = "role");      // claim value = roleId, unscoped
    public LocalRolesBuilder AssignFromClaim(string claimType, Action<AssignmentBuilder> configure);   // every role of this claim type gets the configured scope
    public LocalRolesBuilder AssignFromScopedClaim(string claimType = "role");   // claim value = "roleId;dimension=v1,v2;permission.id:dimension=v1": one role with its own scope (DEC-28)
    public LocalRolesBuilder Assign(Principal principal, string roleId, Action<AssignmentBuilder>? configure = null);
    public LocalRolesBuilder Grant(Principal principal, PermissionId permission, Action<ConstraintBuilder>? configure = null);
    public LocalRolesBuilder BindConfiguration(IConfigurationSection section);   // same model from appsettings
}
public sealed class LocalRoleBuilder
{
    public LocalRoleBuilder Grants<TPermission>() where TPermission : IPermissionDefinition;
}
public sealed class AssignmentBuilder
{
    public AssignmentBuilder Scope<T>(ScopeDimension<T> dimension, params T[] values) where T : IParsable<T>;
    public AssignmentBuilder ScopeUnrestricted(ScopeDimension dimension);
    public AssignmentBuilder Restrict<TPermission, T>(ScopeDimension<T> dimension, params T[] values)
        where TPermission : IPermissionDefinition where T : IParsable<T>;
}
```

`LocalRoleAccessProvider.Capabilities` is `Grants | SubjectResolution` when no
`AssignFromClaim`/`AssignFromScopedClaim` is configured. Otherwise it is `Grants` only, because
claim-based assignments can only describe the actor.

**Claim-assigned roles and scope (DEC-28).** The plain `AssignFromClaim("role")` is unscoped, so
a scoped permission gets no access through it (`MissingDeclaredDimension`, fail closed). Scope
reaches a claim-assigned role in exactly two explicit ways, both reusing `RoleAssignment`,
`ScopeConstraint` and `GrantNormalizer`:
- `AssignFromClaim(type, a => a.Scope(...).Restrict<...>(...))`: configured scope, applied to every
  role value of that claim type; it is configuration, never derived from other claims.
- `AssignFromScopedClaim(type)`: **each claim value is one assignment** that carries its role and
  that role's own scope: `roleId[;dimension=v1,v2|*][;permission.id:dimension=v1,v2|*]`. The first
  kind of segment is the assignment scope (`*` is the explicit `Unrestricted`; an empty list means
  no access), the second a per-permission restriction that must be a subset of the scope (otherwise
  the whole assignment is ignored with a `RestrictionNotSubset` diagnostic). Values never contain
  `;`, `,`, `=` or `:`. A malformed value, an unknown role, a duplicate dimension or an invalid
  permission id contributes nothing (fail closed). Two values for one role are two separate
  assignments, so their scopes are never merged. A separate `company` claim is **not** a scope
  source: independent role and scope claims are never crossed. Claims are trusted only because the
  host validated the token. A claim type is assigned in one way only; assigning it with two
  different scopings throws `AuthorizationConfigurationException`. `BindConfiguration` also accepts
  `ScopedClaimType`. Startup `StrictGrantDiagnostics` validates the shape of the plain and the
  configured form; scoped claim values are only known per request.

A restriction on a permission the role does not grant is an error, never ignored:
- in a scoped claim value, that value contributes nothing;
- in `Assign(...).Restrict<...>` and `BindConfiguration`, the assignment contributes nothing when
  its role does not grant the permission (DEC-34);
- in `AssignFromClaim(type, configure)`, the claim source contributes nothing when **no** defined
  role grants the permission. When some role does, the restriction applies to the roles that grant
  it, and the others are not affected (DEC-34).

The last two give the diagnostic `RestrictionOnUngrantedPermission`: startup fails with
`StrictGrantDiagnostics`, otherwise a Warning is logged at startup.

### NEvo.Authorization: exceptions

```csharp
public class PermissionDeniedException(PermissionId permission) : UnauthorizedAccessException   // message has no resource data
{ public PermissionId Permission { get; } }
public sealed class IdentityUnavailableException(string message) : UnauthorizedAccessException(message);
public sealed class AccessResolutionException(AccessResolutionFailure failure, string message, Exception? inner = null) : Exception
{ public AccessResolutionFailure Failure { get; } }
public enum AccessResolutionFailure { ProviderUnavailable, SubjectResolutionNotSupported, InvalidProviderResponse }   // initial resolution and refresh alike
public sealed class AuthorizationConfigurationException(string message) : InvalidOperationException(message);
```

### NEvo.Messaging: reserved headers

```csharp
namespace NEvo.Messaging.Context;

public static class ReservedHeaders
{
    public const string Prefix = "nevo-auth-";                 // case-insensitive
    public static bool IsReserved(string key);
    /// Returns a copy without reserved keys plus the removed key names.
    public static (MessageContextHeaders Headers, IReadOnlyList<string> Removed) Strip(IReadOnlyDictionary<string, string> headers);
}

/// Intentional "not found" result of a handler. NEvo.Messaging.Web maps exactly this type (and subclasses) to 404.
/// Nothing else (e.g. KeyNotFoundException) maps to 404.
public class ResourceNotFoundException(string message) : Exception(message);

public interface IInboundHeaderPolicy   // default registration: admit-all (after stripping)
{
    Either<Exception, Unit> Admit(IReadOnlyList<string> removedReservedKeys, IMessageContext context);
}
```

Call sites, which change behaviour:
- `RoutesExtensions.MapMessagesEndpoints`: strip, then `Admit`, then copy.
- `OutboxMessagePublishStrategy`: persists stripped headers.
- `EntityFrameworkMessageOutbox`: strips on save (`:86`) and on restore (`:63-71`).
- `RestExternalMessageDispatchStrategy`: sends the stripped `messageContext.Headers`.

### NEvo.Messaging.Authorization

```csharp
namespace NEvo.Messaging.Authorization;

/// Inheritable context feature: references the authorization frame of this processing
/// (identity + that frame's memo). Shared by child contexts (retry attempts, nested and in-process
/// messages on the same frame). Never holds per-invocation state. Created WITHOUT a provider call.
public sealed class AuthorizationFeature
{
    public AuthorizationFeature() { }                         // GetFeature<T> requires new()
    public Option<ExecutionIdentity> Identity { get; }
    public AccessSnapshotMemo Memo { get; }                   // empty until first permission-based need
}

// internal sealed class HandlerAccessTracking : INonInheritableMessageContextFeature
//   per handler invocation/attempt; pushed and restored by PermissionEnforcementMiddleware (stack semantics);
//   records message-checked and consulted permissions for the guard.
// internal sealed class MessageExecutionStateProvider : IAuthorizationExecutionStateProvider
//   reads AuthorizationFeature + top HandlerAccessTracking via IMessageContextAccessor; falls back to the scoped default.

public sealed class AuthorizationContextMiddleware : IMessageProcessingMiddleware;           // stage 300
public sealed class PermissionEnforcementMiddleware : IMessageProcessingHandlerMiddleware;   // handler stage 200
public sealed class ScopedAccessGuardMiddleware : IMessageProcessingHandlerMiddleware;       // order Inbox + 50 = 450 (inside handler transaction AND handler inbox; duplicates never reach it)
public sealed class DelegationRejectedException() : UnauthorizedAccessException("Delegated identity headers are not accepted.");
public sealed class ScopedAccessNotEnforcedException(PermissionId permission) : InvalidOperationException;
```

### NEvo.Web.Authorization

```csharp
namespace NEvo.Web.Authorization;

public sealed class HttpIdentityOptions
{
    public string SubjectClaimType { get; set; } = "sub";
    public string ClientIdClaimType { get; set; } = "client_id";
    public string PrincipalKindClaimType { get; set; } = "principal_kind";   // values "user" | "service"
    // resolution order: principal_kind claim → client_id with (no sub or sub == client_id) → sub → none
}
// HttpExecutionIdentitySource : IExecutionIdentitySource (internal; Priority 300)
// PermissionPolicyProvider / PermissionRequirementHandler (internal)

namespace Microsoft.AspNetCore.Builder;
public static class PermissionEndpointExtensions
{
    // TPermission is explicit; the builder type is fixed per overload (C# cannot partially infer generics).
    public static RouteHandlerBuilder RequirePermission<TPermission>(this RouteHandlerBuilder builder)
        where TPermission : IPermissionDefinition;
    public static RouteGroupBuilder RequirePermission<TPermission>(this RouteGroupBuilder builder)
        where TPermission : IPermissionDefinition;
}
```

### NEvo.Transactions (new; DEC-19, DEC-20, architecture §2b)

```csharp
namespace NEvo.Transactions;

// Moved unchanged from NEvo.Messaging.Transactions (namespace change only):
//   NEvo.Transactions (application): TransactionPropagation, TransactionRetryMode, TransactionRetryOptions,
//     TransactionConfigurationException, TransactionGuaranteeException, TransactionAbortedException,
//     TransactionCommitOutcomeUncertainException.
//   NEvo.Transactions.Extensibility: ITransactionProvider, ITransactionBoundary, ITransactionContext, TransactionOptions
//     (provider input), TransactionCompletionState. ITransactionContext is injectable; it and Messaging's
//     context.GetTransactionContext() view the single ambient transaction.

// ================================ Application surface ================================

/// THE transaction policy for both paths (moved from Messaging's ResolvedTransactionPolicy, same members and semantics).
/// [Transactional(...)] produces it via TransactionalAttribute.ToPolicy(). Null members take TransactionalOptions defaults.
public sealed record TransactionPolicy(
    TransactionPropagation Propagation = TransactionPropagation.Required,
    IsolationLevel? IsolationLevel = null,
    string? StoreKey = null,
    TransactionRetryMode RetryMode = TransactionRetryMode.Default)
{
    public static TransactionPolicy Required { get; } = new();
    public static TransactionPolicy RequiresNew { get; } = new(TransactionPropagation.RequiresNew);
    public static TransactionPolicy Supports { get; } = new(TransactionPropagation.Supports);
    public static TransactionPolicy Suppress { get; } = new(TransactionPropagation.Suppress);
}

/// Defaults shared by direct execution and Messaging (TransactionalMessagingOptions' shared properties forward here).
public sealed class TransactionalOptions
{
    public IsolationLevel? DefaultIsolationLevel { get; set; }
    public string? DefaultStoreKey { get; set; }
    /// Applies to RE-EXECUTABLE units only: message handlers and service-resolved work. Closures are never retried, so
    /// changing this default never makes a closure call fail.
    public TransactionRetryMode DefaultRetryMode { get; set; } = TransactionRetryMode.Disabled;
    public TransactionRetryOptions Retry { get; } = new();
}

/// Unit of work. Same engine, semantics and defaults as a transactional message handler; no IMessageContext, no Messaging.
/// Right commits (after the checkpoint flush) when this call owns the transaction; Left rolls back (or marks a joined
/// transaction rollback-only); a thrown exception becomes Left. Strict AbortOnly, join-compatibility, retry and cancellation
/// semantics: architecture §2b.
public interface ITransactionalExecutor
{
    /// CLOSURE: a transactional block in the caller's DI scope. Default policy: Required + store/isolation defaults.
    /// Single attempt (never retried). Joins only a transaction owned by the same DI scope, else Left(TransactionGuaranteeException).
    Task<Either<Exception, T>> ExecuteAsync<T>(
        Func<CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default);

    /// CLOSURE with an explicit policy: Propagation Required|Supports and RetryMode Default|Disabled only; RequiresNew,
    /// Suppress or Enabled throw ArgumentException at the call (any context) — use the service-resolved overload.
    Task<Either<Exception, T>> ExecuteAsync<T>(TransactionPolicy policy,
        Func<CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default);

    /// SERVICE-RESOLVED: a re-executable unit, like a handler. TService is resolved from the scope the engine chose (the
    /// owner's scope when joining/opening in place, an isolated scope, or a fresh scope per retry attempt). Any policy;
    /// global retry defaults apply. TService = IServiceProvider gives the scope itself.
    Task<Either<Exception, T>> ExecuteAsync<TService, T>(
        Func<TService, CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
        where TService : notnull;
    Task<Either<Exception, T>> ExecuteAsync<TService, T>(TransactionPolicy policy,
        Func<TService, CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
        where TService : notnull;
}

public static class TransactionalExecutionServiceCollectionExtensions
{
    /// Engine, ITransactionalExecutor, ITransactionContext, TransactionalOptions (one instance). Idempotent; a repeated call
    /// only applies configure. Called by AddEntityFrameworkTransactions<T>() and AddTransactionalMessaging().
    public static IServiceCollection AddTransactionalExecution(this IServiceCollection services,
        Action<TransactionalOptions>? configure = null);
}

// ============================ Library extension points ============================
namespace NEvo.Transactions.Extensibility;   // not needed by application code; NEvo.Iam uses them for its outcome audit

public enum ExecutionScopeKind { Operation, Attempt }
public interface IExecutionScope
{
    Guid ScopeId { get; }
    string? Name { get; }
    ExecutionScopeKind Kind { get; }
    IExecutionScope? Parent { get; }
    IExecutionScope Root { get; }
    bool IsIsolated { get; }                              // RequiresNew / Suppress-with-active: parent transaction not visible
    ITransactionBoundary? OwnedTransaction { get; }       // Operation: opened by this scope
    ITransactionBoundary? ActiveTransaction { get; }      // owned or joined
    ITransactionBoundary? BoundaryTransaction { get; }    // Attempt: transaction opened directly inside the attempt
    int AttemptNumber { get; }                            // Attempt: 1..n; Operation: 0
    ExecutionItems Items { get; }                         // thread-safe typed bag for library data
}
public sealed class ExecutionItems
{
    public T GetOrAdd<T>(Func<T> factory) where T : class;
    public bool TryGet<T>([NotNullWhen(true)] out T? value) where T : class;
    public void Set<T>(T? value) where T : class;
}
public interface IExecutionScopeAccessor { IExecutionScope? Current { get; } }

/// Registered in DI (AddSingleton/TryAddEnumerable); invoked sequentially by the engine; exceptions are logged and never
/// change results; CancellationToken.None.
public interface IExecutionLifecycleObserver
{
    ValueTask OnTransactionCompletedAsync(TransactionCompleted completed, CancellationToken cancellationToken) => default;
    ValueTask OnAttemptCompletedAsync(AttemptCompleted completed, CancellationToken cancellationToken) => default;
    ValueTask OnOperationCompletedAsync(OperationCompleted completed, CancellationToken cancellationToken) => default;  // once per root
}
public sealed record TransactionCompleted(IExecutionScope Scope, Guid TransactionId, string? StoreKey, TransactionCompletionState State, Exception? Error);
public sealed record AttemptCompleted(IExecutionScope Attempt, Either<Exception, Unit> Result, TransactionCompletionState? BoundaryTransactionState, bool WillRetry);
public sealed record OperationCompleted(IExecutionScope Root, Either<Exception, Unit> Result, ExecutionOutcomeTree Tree);
public sealed class ExecutionOutcomeTree
{
    public IReadOnlyList<ExecutionScopeOutcome> Scopes { get; }   // pre-order; immutable snapshot taken after the root completed
}
public sealed record ExecutionScopeOutcome(
    IExecutionScope Scope,
    Either<Exception, Unit> Result,
    Guid? TransactionId, TransactionCompletionState? TransactionState,   // owned (Operation) or boundary (Attempt) transaction
    bool IsSuperseded);                                                  // attempt followed by a retry of the same Operation, or beneath one

// There is no public attempt API: attempts are created only by the engine's retry loop.
```

```csharp
// NEvo.Messaging (changed, same DX): TransactionalAttribute gains ToPolicy(); IMessageTransactionPolicyContributor returns
// TransactionPolicy; TransactionalMessagingOptions.DefaultIsolationLevel / DefaultStoreKey / DefaultRetryMode / Retry forward
// to TransactionalOptions; AddTransactionalMessaging() calls AddTransactionalExecution().
public sealed partial class TransactionalAttribute
{
    public TransactionPolicy ToPolicy();
}

// NEvo.EntityFramework (changed): AddEntityFrameworkTransactions<TDbContext>(storeKey?) / AddEntityFrameworkTransactions(builder)
// also register EfTransactionProvider and call AddTransactionalExecution().
// NEvo.Messaging.EntityFramework: AddEntityFrameworkMessageTransactions(...) forwards to AddEntityFrameworkTransactions(...).
```

Usage examples for both paths: architecture §2b, "Usage examples".

### NEvo.Iam (outline: messages and options; entities stay internal)

> **DEC-22.** The audit types in this section are replaced by `NEvo.Audit` (**audit.md §6,
> §9**):
> - `IIamOperations` → `IAuditedExecutor` on store `"nevo-iam"`;
> - `IIamAuditWriter`/`IamAuditRecord` → `IAuditLog`/`AuditEvent`;
> - `IamAuditOutcome` → `AuditOutcome`;
> - `IamFailureAuditEntry`/`IIamFailureAuditWriter` → NEvo.Audit internals;
> - `IamOperationContext` → `IAuditLog.Current`.
>
> `audit.md` wins on any difference. The non-audit IAM API below is unchanged.

```csharp
namespace NEvo.Iam;

public sealed class IamOptions
{
    public string ApplicationSource { get; set; } = default!;          // catalog source id of this host
    public string? BootstrapAdministratorSubject { get; set; }          // Iam:Bootstrap:AdministratorSubject, "kind:id"
    public string BootstrapNonce { get; set; } = "initial";             // Iam:Bootstrap:Nonce; a new value = one recovery run
    public IList<string> BootstrapGrants { get; } = new List<string>();  // Iam:Bootstrap:Grants: registered permission ids granted directly to the
                                                                        // bootstrap subject, Unrestricted on declared dimensions, atomically with the run
                                                                        // (DEC-17); BUSINESS permissions only: unknown/Missing/malformed id or an IAM
                                                                        // management permission (NEvo.Iam/NEvo.Iam.Identity) → validation fails, no state and
                                                                        // no success audit written, one independent bootstrap.validation-failed failure record;
                                                                        // consumed nonce → no grants; never applied to later-registered permissions
    public string? SystemRoleUpgrade { get; set; }                      // Iam:SystemRoleUpgrade: approves ONE version (template hash) of the
                                                                        // iam-administrator definition (DEC-26); unset or not matching → nothing
                                                                        // changes and the host starts; the version is in the startup Warning
    public TimeSpan AuditRetention { get; set; } = TimeSpan.Zero;       // zero = keep
    public TimeSpan FailureAuditTimeout { get; set; } = TimeSpan.FromSeconds(10);  // independent failure-audit write; not the request token
}
public sealed class IamBuilder
{
    /// The single IAM persistence boundary (DEC-18): registers IamDbContext (scoped), coordinator store "nevo-iam",
    /// enlistment and IamTransactionGuard. The host chooses a RELATIONAL provider, connection and options; the database
    /// may be separate from business data. Must be called exactly once.
    public IamBuilder UseDbContext(Action<DbContextOptionsBuilder> configure);
    public IamBuilder AddRoleTemplate(string templateId, string displayName, Action<LocalRoleBuilder> permissions);
}

// Persistence and audit (DEC-18, architecture §7b)
public static class IamPersistence { public const string StoreKey = "nevo-iam"; }
public sealed class IamDbContext : DbContext { /* model composed from IIamModelContributor; schema "iam"; no public DbSets */ }
public interface IIamModelContributor { void Configure(ModelBuilder modelBuilder); }   // NEvo.Iam, NEvo.Iam.Identity; not a host extension point

public enum IamAuditOutcome { Succeeded, Denied, Failed, OutcomeUnknown }   // describes the security EVENT; OutcomeUnknown = commit outcome uncertain
public sealed record IamAuditRecord(
    string Operation,                         // e.g. "iam.role.assigned", "identity.password.reset", "oauth.client.secret-rotated"
    IamAuditOutcome Outcome,
    SubjectRef? Actor,
    string? Affected,                         // subject "kind:id" or resource id
    string? ReasonCode,                       // failures: "permission-denied", "validation", "lockout", ...
    IReadOnlyDictionary<string, string>? Details);   // never passwords, tokens, secrets, keys, recovery codes
// OperationId, timestamp, correlation id and application context are added by the writers (current IAM operation,
// TimeProvider, IMessageContext). Success records carry the OperationId of the operation that wrote them.

/// Unit of audit (architecture §7b): a THIN wrapper over NEvo.Transactions' ITransactionalExecutor (no own transaction logic).
/// Allocates the IAM entry on the current execution scope, calls ExecuteAsync<IServiceProvider, T>(policy with StoreKey = IamPersistence.StoreKey;
/// Required for hosted, RequiresNew for interactive flows), attributes every security-managed change (SaveChanges,
/// ExecuteUpdate/ExecuteDelete) to it, and on Right flushes and requires >= 1 success record with ITS OperationId, else
/// Left(IamAuditMissingException). Its final outcome is classified by IamOutcomeObserver from the foundation's ExecutionOutcomeTree.
/// Logical entry: allocated BEFORE enforcement (handler stage 150 for IAM handlers; first step of RunAsync for interactive and
/// hosted operations), with a fresh OperationId and captured actor and correlation metadata. Execution scope: opened only for an
/// actual invocation (handler stage 460, inside the handler inbox).
public interface IIamOperations
{
    Task<Either<Exception, TResult>> RunAsync<TResult>(string operation,
        Func<IamOperationContext, CancellationToken, Task<Either<Exception, TResult>>> body, CancellationToken cancellationToken,
        TransactionPolicy? policy = null);   // NEvo.Transactions; default Required on IamPersistence.StoreKey; interactive flows pass RequiresNew
}
public sealed class IamOperationContext
{
    public Guid OperationId { get; }
    public Guid? ParentOperationId { get; }
    public string Operation { get; }
    public IServiceProvider Services { get; }   // the scope the engine chose (caller's, isolated or attempt scope)
}

/// Immutable, finalized input of the failure writer (built by IamOutcomeObserver from the foundation's ExecutionOutcomeTree, superseded joined work discarded).
public sealed record IamFailureAuditEntry(
    Guid OperationId,                 // persisted as-is; also the key of the OutcomeUnknown success-record lookup
    Guid? ParentOperationId,
    string Operation,
    IamAuditOutcome Outcome,          // Denied | Failed | OutcomeUnknown
    string ReasonCode,                // e.g. permission-denied, audit-write-failed, audit-missing, rolled-back-with-enclosing, commit-uncertain
    SubjectRef? Actor,                // captured at entry allocation from the authorization frame
    string? Affected,
    string? MessageId,
    string? CorrelationId,
    string? CausationId,
    string? ApplicationContext,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt,
    IReadOnlyDictionary<string, string>? Details);  // never credential material

/// Success-path audit: stamps the current OperationId and adds the record to the operation's IamDbContext; committed atomically
/// with the audited change (records may describe Denied security EVENTS, e.g. authentication.failed, that commit with their
/// state change). Throws IamTransactionRequiredException without an open IAM operation and coordinator transaction.
public interface IIamAuditWriter { void Record(IamAuditRecord record); }

/// Failure audit: called ONCE per failed entry of the final outcome tree (only the last attempt of each message boundary; siblings and RequiresNew kept) by IamOutcomeObserver
/// (IExecutionLifecycleObserver.OnOperationCompletedAsync, once per root) AFTER the final outcome (retries done, committed/rolled back). New DI scope + fresh IamDbContext + own coordinator
/// transaction in AUDIT-ONLY mode (only Added Denied/Failed/OutcomeUnknown audit rows; no management writes; no recursion);
/// for OutcomeUnknown first checks for a success record with the OperationId (found → nothing written). Never uses the failed
/// operation's context or tracked state; bounded by IamOptions.FailureAuditTimeout (not the caller's token). A Left is also logged
/// (Error), counted (nevo.iam.audit.failure_write_errors) and reflected in the "nevo-iam-audit" health check; callers keep
/// returning the ORIGINAL failure.
public interface IIamFailureAuditWriter { Task<Either<Exception, Unit>> RecordAsync(IamFailureAuditEntry entry); }

public sealed class IamTransactionRequiredException(string message) : InvalidOperationException(message);      // security write outside the boundary
public sealed class IamTransactionGuaranteeException(string message) : InvalidOperationException(message);     // independent begin/commit on IamDbContext
public sealed class IamAuditMissingException(string operation) : InvalidOperationException(operation);         // security change without success audit
public sealed class IamPersistenceConfigurationException(string message) : InvalidOperationException(message); // startup: rejected configuration

// Permissions (unscoped at level 3)
public sealed class ReadCatalog : IPermissionDefinition { /* iam.catalog.read */ }
public sealed class ReadRoles : IPermissionDefinition { /* iam.roles.read */ }
public sealed class ManageRoles : IPermissionDefinition { /* iam.roles.manage */ }
public sealed class ReadAccess : IPermissionDefinition { /* iam.access.read */ }
public sealed class ManageAccess : IPermissionDefinition { /* iam.access.manage */ }
public sealed class ReadAudit : IPermissionDefinition { /* iam.audit.read */ }

// CQRS (each carries [RequirePermission<…>]); wire DTOs use string ids only
public sealed record CreateRole(string RoleId, string DisplayName, IReadOnlyList<string> Permissions) : Command;
public sealed record UpdateRolePermissions(string RoleId, IReadOnlyList<string> Permissions) : Command;
public sealed record ApplyRoleTemplateProposal(string ProposalId) : Command;
public sealed record DismissRoleTemplateProposal(string ProposalId) : Command;
public sealed record AssignRole(SubjectRef Subject, string RoleId, ScopeDto Scope, IReadOnlyDictionary<string, ScopeDto>? Restrictions) : Command;
public sealed record RevokeAssignment(string AssignmentId) : Command;
public sealed record GrantPermission(SubjectRef Subject, string Permission, ScopeDto Scope) : Command;
public sealed record RevokeGrant(string GrantId) : Command;
public sealed record GetCatalog() : Query<CatalogDto>;
public sealed record GetRoles() : Query<IReadOnlyList<RoleDto>>;
public sealed record GetSubjectAccess(SubjectRef Subject) : Query<SubjectAccessDto>;   // assignments + effective grants with provenance
public sealed record GetAuditLog(DateTimeOffset? From, int Take) : Query<IReadOnlyList<AuditEntryDto>>;
public sealed record SubjectRef(string Kind, string Id);   // Kind: "user" | "service" | "system"; (Kind, Id) is the key
public sealed record ScopeDto(IReadOnlyDictionary<string, ScopeValueDto> Dimensions);
public sealed record ScopeValueDto(IReadOnlyList<string>? Values, bool Unrestricted);
```

The DTO shapes are finalized in the IAM Task. The command list above is binding.

> **DEC-23, DEC-24.** Neither decision changes the public API of this delivery. The shared
> effective-access computation is internal (architecture §7c). `ExecutionIdentity` gets no
> tenant or other context property, and the trusted execution context has no public type yet
> (architecture §8a). `IIamModelContributor` and the module hooks of `IamBuilder` stay
> closed to hosts until a later Specification defines the module contract (architecture §9).

> **DEC-25.** One new public type in `NEvo.Iam`, and no changed signature. The IAM commands
> that change a role's permissions or assignments can return it (architecture §7d):
>
> ```csharp
> /// <summary>Another operation changed the role after this one read it; nothing was saved. Send the command again.</summary>
> public sealed class IamConcurrencyConflictException : InvalidOperationException, IAuditReasonCode
> {
>     public IamConcurrencyConflictException(string roleId, Exception innerException);
>     public string RoleId { get; }
>     public string AuditReasonCode { get; }   // "concurrency-conflict"
> }
> ```

> **DEC-26, DEC-27.** One new public member, `IamOptions.SystemRoleUpgrade`. The startup
> synchronization, its bounded repeat and the upgrade step are internal and have no other
> option (architecture §7e). `DismissRoleTemplateProposal` can also return
> `IamConcurrencyConflictException`.

> **DEC-31.** `IamAccessProvider` withholds the IAM management permissions from a user identity
> without `amr` = `mfa` outside Development (architecture §7f). Its constructor becomes internal;
> `UseNevoIam()` is the only way to register it. Startup fails with
> `AuthorizationConfigurationException` when an IAM management permission is registered with
> another `IAccessProvider`. Code that acts as a user without an HTTP request passes the validated
> claims: `ExecutionIdentity.For(principal, claims)`. There is no new public type and no option.

> **DEC-35.** No signature changes. `EntityFrameworkMessageInbox` takes no part in an EF transaction
> on a different connection when its context is registered for another store:
> `IsAlreadyProcessedAsync` gives `Right(false)` and `RegisterProcessedAsync` gives `Right(Unit)`
> without a write. On the same connection it joins, as today (architecture §7g).

## DI registration & configuration

All entry points are `ServiceCollectionExtensions` in `Microsoft.Extensions.DependencyInjection`,
with `TryAdd*` defaults (coding conventions).

```csharp
public static class AuthorizationServiceCollectionExtensions          // NEvo.Authorization
{
    public static IServiceCollection AddNevoAuthorization(this IServiceCollection services, Action<NevoAuthorizationBuilder> configure);
}
public sealed class NevoAuthorizationBuilder
{
    public IServiceCollection Services { get; }
    public NevoAuthorizationBuilder AddPermission<TPermission>() where TPermission : IPermissionDefinition;
    public NevoAuthorizationBuilder AddPermissionsFrom(Assembly assembly);   // only IPermissionDefinition types in that assembly
    public NevoAuthorizationBuilder AddScopeBindings<TProvider>() where TProvider : class, IScopeBindingProvider;
    public NevoAuthorizationBuilder UseLocalRoles(Action<LocalRolesBuilder> configure);
    public NevoAuthorizationBuilder UseAccessProvider<TProvider>() where TProvider : class, IAccessProvider;
    public NevoAuthorizationBuilder Configure(Action<NevoAuthorizationOptions> configure);
}
public sealed class NevoAuthorizationOptions
{
    public TimeSpan AccessSnapshotMaxAge { get; set; } = TimeSpan.FromMinutes(5);   // freshness measured with TimeProvider from DI (TryAddSingleton(TimeProvider.System)); tests inject a fake
    public bool StrictGrantDiagnostics { get; set; }   // local roles: diagnostics fail startup
}

// NEvo.Messaging.Authorization
public static NevoAuthorizationBuilder AddMessageAuthorization(this NevoAuthorizationBuilder builder,
    Action<MessageAuthorizationOptions>? configure = null);   // registers middlewares at their stages + IInboundHeaderPolicy
public sealed class MessageAuthorizationOptions { public bool EnableScopedAccessGuard { get; set; } }

// NEvo.Web.Authorization
public static NevoAuthorizationBuilder AddHttpIdentity(this NevoAuthorizationBuilder builder,
    Action<HttpIdentityOptions>? configure = null);           // HttpContextAccessor + identity source + policy adapter

// NEvo.Iam / NEvo.Iam.Web / NEvo.Iam.Identity
public static IServiceCollection AddNevoIam(this IServiceCollection services, IConfiguration configuration, Action<IamBuilder> configure);
public static NevoAuthorizationBuilder UseNevoIam(this NevoAuthorizationBuilder builder);       // IamAccessProvider + IAM permissions
public static RouteGroupBuilder MapNevoIam(this IEndpointRouteBuilder endpoints, string prefix = "/iam");
public static IServiceCollection AddNevoIamIdentity(this IServiceCollection services, IConfiguration configuration,
    Action<IamIdentityBuilder>? configure = null);
public static IEndpointRouteBuilder MapNevoIamIdentity(this IEndpointRouteBuilder endpoints);

// NEvo.Iam.Identity: Identity UserOnlyStore<IamUser, IamDbContext, string> and OpenIddict UseDbContext<IamDbContext>() are
// registered BY AddNevoIamIdentity (the host must not call AddEntityFrameworkStores/UseEntityFrameworkCore for them).
// Interactive account writes go through these services (coordinator transaction + success audit; failures audited):
/// Each call = one IAM operation in one coordinator transaction. Failed/LockedOut/NotAllowed are Right results whose counter,
/// lockout transition and Denied audit events COMMIT atomically; no cookie/session for them. After Committed: Succeeded →
/// application cookie (SignInWithClaimsAsync); RequiresTwoFactor → ONLY the short-lived TwoFactorUserIdScheme challenge
/// (never the application scheme; authenticates nothing). Any transaction failure (incl. uncertain commit, cancellation)
/// → Left and no cookie. The failure counter is reset only by a complete sign-in (DEC-30).
/// UI contract: Succeeded → redirect; RequiresTwoFactor → second-factor page (a challenge transition, not a
/// failure; only reachable with the correct password); MfaEnrollmentRequired → enrollment page (only the enrollment cookie, scheme
/// "Nevo.Iam.MfaEnrollment", which authenticates nothing; DEC-29); Failed / LockedOut / NotAllowed / Left → one generic failure response.
public interface IIamSignInService
{
    Task<Either<Exception, IamSignInResult>> PasswordSignInAsync(string userName, string password, bool persistent, CancellationToken cancellationToken);
    /// Second step: requires the TwoFactorUserIdScheme challenge; separate operation/transaction; the APPLICATION cookie is
    /// issued only for a valid code AFTER Committed (and the challenge cleared). Missing/expired challenge → Right(Failed).
    Task<Either<Exception, IamSignInResult>> TwoFactorSignInAsync(string code, bool persistent, CancellationToken cancellationToken);
    Task<Either<Exception, Unit>> SignOutAsync(CancellationToken cancellationToken);
}
public interface IIamAccountSelfService
{
    Task<Either<Exception, Unit>> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken cancellationToken);
    Task<Either<Exception, Unit>> RequestPasswordResetAsync(string userNameOrEmail, CancellationToken cancellationToken);   // same response for unknown accounts
    Task<Either<Exception, Unit>> ResetPasswordAsync(string userId, string token, string newPassword, CancellationToken cancellationToken);
    Task<Either<Exception, MfaEnrollment>> BeginMfaEnrollmentAsync(string? authorizationCode, CancellationToken cancellationToken);   // the code is required with the enrollment cookie
    Task<Either<Exception, IReadOnlyList<string>>> CompleteMfaEnrollmentAsync(string code, CancellationToken cancellationToken);  // recovery codes, shown once
    Task<Either<Exception, Unit>> RemoveMfaAsync(string code, CancellationToken cancellationToken);
}
/// Enrollment codes for trusted host code. It performs NO authorization check; administrators use IssueMfaEnrollmentCode.
/// A new code replaces the previous one; only its hash is stored (DEC-33).
public interface IIamMfaEnrollmentAuthorization
{
    Task<Either<Exception, string>> CreateCodeAsync(string userId, CancellationToken cancellationToken);
}
public enum IamSignInResult { Succeeded, RequiresTwoFactor, MfaEnrollmentRequired, LockedOut, NotAllowed, Failed }   // Failed/LockedOut/NotAllowed: Denied events committed with their state change; RequiresTwoFactor: challenge; MfaEnrollmentRequired: enrollment cookie only
public sealed record MfaEnrollment(string SharedKey, string AuthenticatorUri);
// Exceptions: IamAccountOperationException (Identity's or NEvo's error codes), IamRateLimitExceededException

// Management command (iam.accounts.manage), POST /accounts/mfa-enrollment-code with the account id; the endpoint generates the
// code and returns it once, with Cache-Control: no-store. ToString() leaves the code out (as RotateClientSecret does).
public sealed record IssueMfaEnrollmentCode(string AccountId, string Code) : Command;
public sealed record MfaEnrollmentCodeResponse(string AccountId, string Code, int ExpiresInSeconds);

public sealed class IamIdentityOptions   // section "Iam:Identity"
{
    // Sign-in and MFA
    public TimeSpan TwoFactorChallengeLifetime { get; set; } = TimeSpan.FromMinutes(5);   // TwoFactorUserIdScheme cookie
    public TimeSpan MfaEnrollmentLifetime { get; set; } = TimeSpan.FromMinutes(5);        // enrollment cookie and pending enrollment
    public TimeSpan MfaEnrollmentCodeLifetime { get; set; } = TimeSpan.FromHours(1);
    public string? BootstrapMfaEnrollmentCode { get; set; }                               // secret, at least 32 characters
    public TimeSpan PasswordResetTokenLifetime { get; set; } = TimeSpan.FromHours(1);
    public int AccountRequestLimit { get; set; } = 20;                                    // per remote address and window
    public TimeSpan AccountRequestWindow { get; set; } = TimeSpan.FromMinutes(1);
    // Clients (new, DEC-32): complete redirect and post-logout URIs, compared exactly; empty outside Development = none trusted
    public IList<string> TrustedRedirectUris { get; } = [];
    // Tokens
    public Uri? Issuer { get; set; }
    public string Audience { get; set; } = "nevo";
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(30);
    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(7);
    public int TokenRequestLimit { get; set; } = 60;
    public TimeSpan TokenRequestWindow { get; set; } = TimeSpan.FromMinutes(1);
    public TimeSpan PruningInterval { get; set; } = TimeSpan.FromHours(1);
    public TimeSpan PruningMinimumAge { get; set; } = TimeSpan.FromDays(14);
}
```

IAM persistence startup validation (DEC-18; `IamPersistenceConfigurationException`) fails when:
- Identity stores or OpenIddict stores are registered against anything other than `IamDbContext` or NEvo's descriptors;
- `IamDbContext` is missing, duplicated, not `Scoped`, not enlisted under `IamPersistence.StoreKey`, or `UseDbContext`
  is called more than once;
- another DbContext or a shared-connection factory is registered under `"nevo-iam"`, or an IAM handler declares a
  different transaction store;
- `IIamAuditWriter` or `IIamFailureAuditWriter` is replaced or decorated;
- the configured provider is not relational (`Database.IsRelational()` false, e.g. InMemory).

Startup validation (via `ValidateOnStart`) fails when any of the following holds:
- duplicate `PermissionId`s, or the same id with different descriptors;
- an invalid id or dimension format;
- a `[RequirePermission<T>]` on any handler-extracted message type or handler method whose
  `T` is not registered;
- more than one `IAccessProvider`, or none;
- a `For<TMessage>()` binding registration for a message type that carries
  `[RequirePermission<T>]` does not cover every declared dimension of `T`;
- `StrictGrantDiagnostics` is on and local-role diagnostics exist;
- `NEvo.Iam.Identity` runs outside Development without signing and encryption
  certificates;
- an entry of `Iam:Identity:TrustedRedirectUris` is invalid (architecture §7f). An empty list only
  logs a Warning.

**Example: trusted redirect URIs** (DEC-32). The host lists each address; administrators then
register clients that use them:

```json
{
  "Iam": {
    "Identity": {
      "TrustedRedirectUris": [
        "https://app.example.com/signin-oidc",
        "https://app.example.com/signout-callback-oidc",
        "com.example.app:/callback"
      ]
    }
  }
}
```

## Error & cancellation contracts

| API | Success | Runtime failure (`Left`) | Throws (programmer error) |
|---|---|---|---|
| `PermissionRequest.GetAccessAsync` | a `PermissionAccess` handle (resolves or refreshes the frame snapshot; the handle stays usable for the frame's lifetime) | `IdentityUnavailableException`, `AccessResolutionException`, `OperationCanceledException` | `AuthorizationConfigurationException` if the permission is not registered |
| `PermissionRequest.EnsureGrantedAsync` | `Unit` | the above plus `PermissionDeniedException` | same |
| `PermissionRequest.EnsureAsync<T>` / `PermissionAccess.EnsureAsync<T>` | `Unit` | the above plus `PermissionDeniedException`, and any `Left` from an `IPointCondition` (propagated) | a binding for a declared dimension is missing for `T` |
| `PermissionRequest.Query<T>` / `PermissionAccess.Query<T>` / typed operators / `AuthorizedQuery.Then` | a grant-free recipe; no I/O (a request-created recipe is bound to the current frame) | none (missing identity surfaces at the terminal) | a missing binding, a kind-3 condition for `(p, T)` or no executor for the source's provider (`Query`); a non-allowlisted operator or an additional root outside a predicate (`Then`): `AuthorizationConfigurationException` |
| `AuthorizedQuery` terminals (`ToListAsync`, `FirstOrNoneAsync`, `SingleOrNoneAsync`, `CountAsync`, `LongCountAsync`, `AnyAsync`, `Sum/Min/Max/AverageAsync`, `ExecuteDeleteAsync`, `ExecuteUpdateAsync`) | a materialized value over `source.Where(P)` then the shapes, on a snapshot fresh at the call's start; the reader is disposed before completion | `IdentityUnavailableException`, `AccessResolutionException` (resolution or refresh failed; distinct from an empty result), `OperationCanceledException` (the reader is disposed), provider or database errors, `InvalidOperationException` for >1 row in `SingleOrNoneAsync`; `IdentityUnavailableException` for a recipe created without identity; absence is `Right(None)`, never `Left` | the handle's frame not current; an invalid selector; a bulk call on LINQ-to-objects or on a non-mutation-safe recipe; a bulk update whose disjointness proof is `Overlap` or `Unprovable` (including an empty plan or duplicate targets): `AuthorizationConfigurationException`, before any I/O |
| `PermissionRequest.IsAllowedAsync<T>` / `PermissionAccess.IsAllowedAsync<T>` / `IsGrantedAsync` / `GetGrantsAsync` | a value from a fresh snapshot (scope plus kind-2 for `IsAllowedAsync`) | the same as the terminals, without provider errors | a frame not current; `IsAllowedAsync`: also a kind-3 condition (use `EnsureAsync`) |
| Any authorization operation, **including repeated operations on a retained handle**, when the frame's snapshot is older than `AccessSnapshotMaxAge` | evaluated against the **refreshed** snapshot | `AccessResolutionException` or `OperationCanceledException` if the refresh fails (expired grants are never used) | none |
| `ITransactionalExecutor.ExecuteAsync` (closure) | the work's `Right`, committed if this call owns the transaction | the work's `Left` (rolled back, or the joined transaction marked rollback-only); `TransactionAbortedException`; `TransactionGuaranteeException` (store/isolation mismatch, or a transaction owned by another DI scope); `TransactionConfigurationException` (no provider); `TransactionCommitOutcomeUncertainException`; `OperationCanceledException`; an exception thrown by the work | `ArgumentException` for an explicit `RequiresNew`, `Suppress` or `RetryMode.Enabled` policy |
| `ITransactionalExecutor.ExecuteAsync<TService, T>` | the same | the same, after the last attempt when retried | none |
| `IAccessProvider.ResolveAsync` | `AccessSource` | must return `Left` (never an empty `Right`) on outage | none |
| `ICurrentIdentity` (DI resolution) | an instance with `Identity` | n/a | `IdentityUnavailableException` at construction |
| Middlewares | `next()` | `IdentityUnavailableException`, `PermissionDeniedException`, `AccessResolutionException`, `DelegationRejectedException`, `ScopedAccessNotEnforcedException` | none |

Cancellation:
- Every async API takes a `CancellationToken` and passes it to providers and point
  conditions.
- `OperationCanceledException` is returned as `Left` unwrapped. It is never memoized and
  never converted to a denial.
- A provider must not swallow cancellation.

Thread safety: the snapshot memo is safe for concurrent use by parallel event handlers
(single resolution, shared task).

## Consumer usage examples

These examples are one compilation unit. They were compiled (`net10.0`, nullable enabled,
warnings as errors) against the application-facing signatures of this draft, the existing
NEvo messaging signatures, LanguageExt.Core 4.4.8 and EF Core 10.0.16. The framework Task
keeps them compiling as a samples project (architecture F11).
- They use **application namespaces only**.
- The common path needs no handle, no transaction API inside handlers, and no knowledge of
  scopes, snapshots or observers.
- The same handler code runs under local roles and under embedded IAM (§7).

```csharp
using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Core;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Events;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using static LanguageExt.Prelude;

namespace Shop.Invoicing;

// ===================================================================================================================
// 0. Domain, permissions and bindings (shared by every example)
// ===================================================================================================================
public enum InvoiceStatus { Draft, Issued, Paid, Archived }

public sealed class Invoice
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Number { get; private set; } = "";
    public Guid CompanyId { get; private set; }
    public decimal Amount { get; private set; }
    public InvoiceStatus Status { get; private set; }
    public List<InvoiceLine> Lines { get; } = [];

    public static Invoice Create(Guid companyId, string number, decimal amount) =>
        new() { CompanyId = companyId, Number = number, Amount = amount };
    public void ChangeAmount(decimal amount) => Amount = amount;
    public void ChangeCompany(Guid companyId) => CompanyId = companyId;
}
public sealed class InvoiceLine { public Guid Id { get; set; } public string Product { get; set; } = ""; public decimal Amount { get; set; } }

public sealed class ShopDbContext(DbContextOptions<ShopDbContext> options) : DbContext(options)
{
    public DbSet<Invoice> Invoices => Set<Invoice>();
}

public static class InvoiceScopes { public static readonly ScopeDimension<Guid> Company = new("company"); }

public sealed class ReadInvoices : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.read", "Read invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company); }
public sealed class CreateInvoices : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.create", "Create invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company); }
public sealed class UpdateInvoices : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.update", "Update invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company); }
public sealed class DeleteInvoices : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.delete", "Delete invoices").InGroup("invoices").ScopedBy(InvoiceScopes.Company); }
public sealed class ExportReports : IPermissionDefinition   // unscoped
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("reports.export", "Export reports"); }

public sealed record InvoiceTarget(Guid CompanyId);           // a destination checked with EnsureAsync

public sealed class InvoiceBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder b)
    {
        b.For<Invoice>().Dimension(InvoiceScopes.Company, i => i.CompanyId);
        b.For<InvoiceTarget>().Dimension(InvoiceScopes.Company, t => t.CompanyId);
        b.For<CreateInvoice>().Dimension(InvoiceScopes.Company, c => c.CompanyId);   // checked on the message, before the handler
    }
}

public sealed class InvoiceNotFoundException(Guid id) : ResourceNotFoundException($"Invoice {id} not found.");

public sealed record InvoiceDto(Guid Id, string Number, decimal Amount);
public sealed record InvoicePage(IReadOnlyList<InvoiceDto> Items, int Total);
public sealed record CompanyTotal(Guid CompanyId, decimal Total);

// ===================================================================================================================
// 1. Basic unscoped authorization
// ===================================================================================================================
public sealed record ReportFile(string Name, byte[] Content);
public interface IReportGenerator { Task<Either<Exception, ReportFile>> ExportAsync(CancellationToken ct); }

[RequirePermission<ExportReports>]                                     // message level: 403 before the handler runs
public sealed record ExportReport : Query<ReportFile>;

public sealed class ExportReportHandler(IReportGenerator reports) : IQueryHandler<ExportReport, ReportFile>
{
    public Task<Either<Exception, ReportFile>> HandleAsync(ExportReport query, IMessageContext context, CancellationToken ct) =>
        reports.ExportAsync(ct);                                       // nothing authorization-related left to write
}

public sealed class ReportService(IAuthorizer authorizer, IReportGenerator reports)   // the same check without Messaging
{
    public Task<Either<Exception, ReportFile>> ExportAsync(CancellationToken ct) =>
        authorizer.For<ExportReports>().EnsureGrantedAsync(ct)
            .BindAsync(_ => reports.ExportAsync(ct));
}

// ===================================================================================================================
// 2. Scoped collection reads: filtering, pagination, aggregation
// ===================================================================================================================
[RequirePermission<ReadInvoices>]                                      // no grant at all -> 403; otherwise rows are filtered
public sealed record GetInvoices(int Skip, int Take) : Query<InvoicePage>;

public sealed class GetInvoicesHandler(IAuthorizer authorizer, ShopDbContext db) : IQueryHandler<GetInvoices, InvoicePage>
{
    public Task<Either<Exception, InvoicePage>> HandleAsync(GetInvoices query, IMessageContext context, CancellationToken ct)
    {
        var issued = authorizer.For<ReadInvoices>()
            .Query(db.Invoices)                                        // recipe: no I/O, no IQueryable exposed
            .Where(i => i.Status != InvoiceStatus.Draft);

        return issued
            .OrderBy(i => i.Number)
            .Skip(query.Skip).Take(query.Take)
            .Select(i => new InvoiceDto(i.Id, i.Number, i.Amount))
            .ToListAsync(ct)                                           // WHERE(P) AND Status <> Draft ORDER BY .. OFFSET .. LIMIT
            .BindAsync(items => issued.CountAsync(ct)                  // COUNT over the same authorized filter
                .MapAsync(total => new InvoicePage(items, total)));
    }
}

public sealed class InvoiceStatistics(IAuthorizer authorizer, ShopDbContext db)
{
    public Task<Either<Exception, IReadOnlyList<CompanyTotal>>> TotalsByCompanyAsync(CancellationToken ct) =>
        authorizer.For<ReadInvoices>().Query(db.Invoices)
            .GroupBy(i => i.CompanyId)
            .Select(g => new CompanyTotal(g.Key, g.Sum(i => i.Amount)))
            .ToListAsync(ct);                                          // one GROUP BY over authorized rows only

    public Task<Either<Exception, decimal>> OpenAmountAsync(CancellationToken ct) =>
        authorizer.For<ReadInvoices>().Query(db.Invoices)
            .Where(i => i.Status == InvoiceStatus.Issued)
            .SumAsync(i => i.Amount, ct);                              // 0 when nothing is visible

    public Task<Either<Exception, Option<decimal>>> LargestInvoiceAsync(CancellationToken ct) =>
        authorizer.For<ReadInvoices>().Query(db.Invoices)
            .MaxAsync(i => i.Amount, ct);                              // None when nothing is visible (value type, still distinguishable)
}

// ===================================================================================================================
// 3. Reading a single resource
// ===================================================================================================================
[RequirePermission<ReadInvoices>]
public sealed record GetInvoice(Guid InvoiceId) : Query<InvoiceDto>;

public sealed class GetInvoiceHandler(IAuthorizer authorizer, ShopDbContext db) : IQueryHandler<GetInvoice, InvoiceDto>
{
    // Right(dto)                      -> 200
    // Left(InvoiceNotFoundException)  -> 404: absent OR not visible to this caller (no existence leak)
    // Left(PermissionDenied / IdentityUnavailable) -> 403;  Left(AccessResolution / database error) -> 500
    public Task<Either<Exception, InvoiceDto>> HandleAsync(GetInvoice query, IMessageContext context, CancellationToken ct) =>
        authorizer.For<ReadInvoices>().Query(db.Invoices)
            .AsNoTracking()
            .Where(i => i.Id == query.InvoiceId)
            .Select(i => new InvoiceDto(i.Id, i.Number, i.Amount))
            .SingleOrNoneAsync(ct)                                     // Either<Exception, Option<InvoiceDto>>
            .RequireSome(() => new InvoiceNotFoundException(query.InvoiceId));
}

// ===================================================================================================================
// 4. Create, update, delete
// ===================================================================================================================
[RequirePermission<CreateInvoices>]                                    // scope checked on the message (binding of CreateInvoice)
public sealed record CreateInvoice(Guid CompanyId, string Number, decimal Amount) : Command;

public sealed class CreateInvoiceHandler(ShopDbContext db) : ICommandHandler<CreateInvoice>
{
    public Task<Either<Exception, Unit>> HandleAsync(CreateInvoice command, IMessageContext context, CancellationToken ct)
    {
        db.Invoices.Add(Invoice.Create(command.CompanyId, command.Number, command.Amount));
        return UnitExt.DefaultEitherTask;                              // commands are Required: flushed and committed on Right
    }
}

[RequirePermission<UpdateInvoices>]
public sealed record ChangeInvoiceAmount(Guid InvoiceId, decimal Amount) : Command;

public sealed class ChangeInvoiceAmountHandler(IAuthorizer authorizer, ShopDbContext db) : ICommandHandler<ChangeInvoiceAmount>
{
    public Task<Either<Exception, Unit>> HandleAsync(ChangeInvoiceAmount command, IMessageContext context, CancellationToken ct) =>
        authorizer.For<UpdateInvoices>().Query(db.Invoices)
            .Where(i => i.Id == command.InvoiceId)
            .SingleOrNoneAsync(ct)                                     // tracked entity, loaded through the update permission
            .RequireSome(() => new InvoiceNotFoundException(command.InvoiceId))
            .MapAsync(invoice => { invoice.ChangeAmount(command.Amount); return unit; });
}

[RequirePermission<UpdateInvoices>]
public sealed record MoveInvoice(Guid InvoiceId, Guid NewCompanyId) : Command;

public sealed class MoveInvoiceHandler(IAuthorizer authorizer, ShopDbContext db) : ICommandHandler<MoveInvoice>
{
    public Task<Either<Exception, Unit>> HandleAsync(MoveInvoice command, IMessageContext context, CancellationToken ct)
    {
        var update = authorizer.For<UpdateInvoices>();
        return update.Query(db.Invoices)
            .Where(i => i.Id == command.InvoiceId)
            .SingleOrNoneAsync(ct)
            .RequireSome(() => new InvoiceNotFoundException(command.InvoiceId))
            .BindAsync(invoice => update.EnsureAsync(new InvoiceTarget(command.NewCompanyId), ct)   // destination: 403 if not granted
                .MapAsync(_ => { invoice.ChangeCompany(command.NewCompanyId); return unit; }));
    }
}

[RequirePermission<DeleteInvoices>]
public sealed record DeleteInvoice(Guid InvoiceId) : Command;

public sealed class DeleteInvoiceHandler(IAuthorizer authorizer, ShopDbContext db) : ICommandHandler<DeleteInvoice>
{
    public Task<Either<Exception, Unit>> HandleAsync(DeleteInvoice command, IMessageContext context, CancellationToken ct) =>
        authorizer.For<DeleteInvoices>().Query(db.Invoices)
            .Where(i => i.Id == command.InvoiceId)
            .SingleOrNoneAsync(ct)
            .RequireSome(() => new InvoiceNotFoundException(command.InvoiceId))
            .MapAsync(invoice => { db.Invoices.Remove(invoice); return unit; });
}

[RequirePermission<DeleteInvoices>]
public sealed record PurgeDrafts : Command;

public sealed class PurgeDraftsHandler(IAuthorizer authorizer, ShopDbContext db) : ICommandHandler<PurgeDrafts>
{
    public Task<Either<Exception, Unit>> HandleAsync(PurgeDrafts command, IMessageContext context, CancellationToken ct) =>
        authorizer.For<DeleteInvoices>().Query(db.Invoices)
            .Where(i => i.Status == InvoiceStatus.Draft)
            .ExecuteDeleteAsync(ct)                                    // one DELETE ... WHERE P AND Status = Draft
            .MapAsync(_ => unit);
}

[RequirePermission<UpdateInvoices>]
public sealed record ArchivePaid : Command;

public sealed class ArchivePaidHandler(IAuthorizer authorizer, ShopDbContext db) : ICommandHandler<ArchivePaid>
{
    public Task<Either<Exception, Unit>> HandleAsync(ArchivePaid command, IMessageContext context, CancellationToken ct) =>
        authorizer.For<UpdateInvoices>().Query(db.Invoices)
            .Where(i => i.Status == InvoiceStatus.Paid)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, InvoiceStatus.Archived), ct)   // never a scope-bearing member
            .MapAsync(_ => unit);
}

// ===================================================================================================================
// 5. Direct transactional execution (no Messaging involved)
// ===================================================================================================================
public sealed class InvoiceService(ITransactionalExecutor transactions, IAuthorizer authorizer, ShopDbContext db)
{
    // The common case: a block in the caller's scope. Joins an active transaction or opens one; Right commits, Left rolls back.
    public Task<Either<Exception, Guid>> CreateAsync(Guid companyId, string number, decimal amount, CancellationToken ct) =>
        transactions.ExecuteAsync(token =>
            authorizer.For<CreateInvoices>().EnsureAsync(new InvoiceTarget(companyId), token)
                .MapAsync(_ =>
                {
                    var invoice = Invoice.Create(companyId, number, amount);
                    db.Invoices.Add(invoice);
                    return invoice.Id;
                }), ct);
}

// A unit that may need its own transaction or retries: dependencies come from the scope the engine chose.
public interface IAuditLog { Task<Either<Exception, Unit>> AppendAsync(string entry, CancellationToken ct); }

public sealed class LoginAuditService(ITransactionalExecutor transactions)
{
    public Task<Either<Exception, Unit>> RecordFailedLoginAsync(string userName, CancellationToken ct) =>
        transactions.ExecuteAsync<IAuditLog, Unit>(TransactionPolicy.RequiresNew,       // survives the caller's rollback
            (audit, token) => audit.AppendAsync($"failed login: {userName}", token), ct);
}

public sealed class StockReservation(ShopDbContext db)
{
    public Task<Either<Exception, Unit>> ReserveAsync(Guid invoiceId, CancellationToken ct)
    {
        db.Invoices.Local.FirstOrDefault(i => i.Id == invoiceId);   // placeholder for real reservation work on this scope's context
        return UnitExt.DefaultEitherTask;
    }
}

public sealed class ReservationJob(ITransactionalExecutor transactions)
{
    // Retried on transient failures when retry is enabled (globally or here); each attempt gets a fresh scope and StockReservation.
    public Task<Either<Exception, Unit>> RunAsync(Guid invoiceId, CancellationToken ct) =>
        transactions.ExecuteAsync<StockReservation, Unit>(
            (reservation, token) => reservation.ReserveAsync(invoiceId, token), ct);
}

// ===================================================================================================================
// 6. Nested Messaging and direct transactional execution (one transaction, either direction)
// ===================================================================================================================
public sealed record IssueInvoice(Guid CompanyId, string Number, decimal Amount) : Command;
public sealed record InvoiceIssued(Guid InvoiceId) : Event;

public sealed class IssueInvoiceHandler(InvoiceService invoices, IEventPublisher events) : ICommandHandler<IssueInvoice>
{
    // Direction 1: a direct call inside a handler joins the message transaction.
    public Task<Either<Exception, Unit>> HandleAsync(IssueInvoice command, IMessageContext context, CancellationToken ct) =>
        invoices.CreateAsync(command.CompanyId, command.Number, command.Amount, ct)
            .BindAsync(id => events.PublishAsync(new InvoiceIssued(id), ct));
}

public sealed record InvoiceImportLine(Guid CompanyId, string Number, decimal Amount);

public sealed class InvoiceImport(ITransactionalExecutor transactions, ICommandDispatcher commands)
{
    // Direction 2: commands dispatched inside direct execution join its transaction; any Left rolls back the whole import.
    public Task<Either<Exception, Unit>> ImportAsync(IReadOnlyList<InvoiceImportLine> lines, CancellationToken ct) =>
        transactions.ExecuteAsync(token =>
            lines.Fold(UnitExt.DefaultEitherTask, (previous, line) =>
                previous.BindAsync(_ => commands.DispatchAsync(new CreateInvoice(line.CompanyId, line.Number, line.Amount), token))), ct);
}

[Transactional(TransactionPropagation.RequiresNew, Retry = TransactionRetryMode.Enabled)]   // explicit override, same policy model
public sealed class RecordPaymentHandler(ShopDbContext db) : ICommandHandler<RecordPayment>
{
    public Task<Either<Exception, Unit>> HandleAsync(RecordPayment command, IMessageContext context, CancellationToken ct)
    {
        db.Invoices.Local.FirstOrDefault(i => i.Id == command.InvoiceId)?.ChangeAmount(0m);   // placeholder
        return UnitExt.DefaultEitherTask;
    }
}
public sealed record RecordPayment(Guid InvoiceId, decimal Amount) : Command;

// ===================================================================================================================
// 7. Registration: local roles (levels 1-2) versus embedded IAM (level 3) — application code above is identical
// ===================================================================================================================
public static class Registration
{
    static readonly Guid CompanyA = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    static readonly Guid CompanyB = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    public static void Common(WebApplicationBuilder builder)
    {
        builder.Services.AddDbContext<ShopDbContext>(o => o.UseSqlite(builder.Configuration.GetConnectionString("Shop")));
        builder.Services.AddEntityFrameworkTransactions<ShopDbContext>();     // coordinator + provider + ITransactionalExecutor
        builder.Services.AddTransactionalExecution(o =>                        // optional; defaults shared by both paths
            o.DefaultRetryMode = TransactionRetryMode.Enabled);               // safe: applies to re-executable units only
        builder.Services.AddMessages();
        builder.Services.AddCommands();
        builder.Services.AddQueries();
        builder.Services.AddEvents();
        builder.Services.AddTransactionalMessaging();                         // same engine, same defaults
    }

    public static void LocalRoles(WebApplicationBuilder builder)
    {
        Common(builder);
        builder.Services.AddNevoAuthorization(auth => auth
            .AddPermissionsFrom(typeof(ReadInvoices).Assembly)
            .AddScopeBindings<InvoiceBindings>()
            .AddEntityFrameworkQueries()
            .AddMessageAuthorization()
            .AddHttpIdentity()
            .UseLocalRoles(roles =>
            {
                roles.Role("accountant").Grants<ReadInvoices>().Grants<CreateInvoices>().Grants<UpdateInvoices>();
                roles.Role("reporter").Grants<ExportReports>();
                roles.AssignFromClaim("role");                                 // unscoped roles from the token
                roles.Assign(new Principal(PrincipalKind.User, "anna"), "accountant", a => a
                    .Scope(InvoiceScopes.Company, CompanyA, CompanyB)
                    .Restrict<UpdateInvoices, Guid>(InvoiceScopes.Company, CompanyA));
            }));
    }

    public static void EmbeddedIam(WebApplicationBuilder builder)
    {
        Common(builder);
        builder.Services.AddNevoAuthorization(auth => auth
            .AddPermissionsFrom(typeof(ReadInvoices).Assembly)
            .AddScopeBindings<InvoiceBindings>()
            .AddEntityFrameworkQueries()
            .AddMessageAuthorization()
            .AddHttpIdentity()
            .UseNevoIam());                                                    // the only line that differs in AddNevoAuthorization
        builder.Services.AddNevoIam(builder.Configuration, iam => iam
            .UseDbContext(o => o.UseSqlite(builder.Configuration.GetConnectionString("Iam")))
            .AddRoleTemplate("accountant", "Accountant", r => r.Grants<ReadInvoices>().Grants<CreateInvoices>().Grants<UpdateInvoices>()));
    }

    public static void Endpoints(WebApplication app)
    {
        app.MapGet("/reports/export", (ReportService reports, CancellationToken ct) => reports.ExportAsync(ct))
           .RequirePermission<ExportReports>();                                // HTTP edge check, complements message checks
        app.MapNevoIam();                                                      // embedded IAM only
    }
}
```

Outcomes of the single-resource read (§3):
- `Right(dto)` → 200;
- `Left(InvoiceNotFoundException)` → 404, for a row that is absent or not visible;
- `Left(PermissionDeniedException)` or `Left(IdentityUnavailableException)` → 403;
- `Left(AccessResolutionException)` or a database error → 500.

The bulk update in §4 may not write a scope-bearing member (bulk-setter policy). A
company move uses `MoveInvoiceHandler`. Trusted background code opens its own frame with
`identityScope.Begin(ExecutionIdentity.System("job"))` before dispatching.

## Compatibility & migration notes

- **Breaking by design (DEC-12).** There is no compatibility layer and no migration guide.
  Every current type listed at the top is removed in the same release that adds the
  replacements.
- **First Task (DEC-14)** fixes R-D1 and R-D2 in the *current* types before removal:
  - `ValidatePermissionMiddleware` matches `PermissionName`;
  - `UserContextMiddleware` ignores the `user-context` header (it is an ordinary header).

  Its regression tests (AC1, R1–R2) are re-targeted to the new middlewares when the
  rewrite lands.
- **Behaviour changes that affect even applications without authorization:**
  - reserved headers are stripped;
  - REST egress uses context headers;
  - Every `NEvo.Messaging.Web` endpoint, including `/dispatch`, maps
    `UnauthorizedAccessException` to 403 and the new `NEvo.Messaging.ResourceNotFoundException`
    to 404. Every other `Left`, including `KeyNotFoundException`, keeps the existing 500.
- **Event sourcing:** decision methods that took `ICurrentUser<TId,TUser>` take
  `ICurrentIdentity`. No change in `NEvo.Ddd.EventSourcing` itself. Its tests are updated.
- **Examples:**
  - `NEvo.ExampleApp.Identity.Api` is replaced by a host on `NEvo.Iam.Identity`.
  - ServiceA and Documents are rewritten on the Invoice-style reference.
  - ServiceB's `/dispatch` requires authorization (service client credentials).
- **Dependencies (DEC-13):**
  - `OpenIddict.*` moves from 5.6.0 to the latest stable `net10.0`-compatible major, with
    its API migration done in `NEvo.Iam.Identity`.
  - The Identity EF store uses the latest `10.0.x`.
  - NuGet audit is enabled on the new projects.
