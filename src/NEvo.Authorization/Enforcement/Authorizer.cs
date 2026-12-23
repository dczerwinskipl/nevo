using NEvo.Core;
using NEvo.Authorization.Extensibility;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace NEvo.Authorization;

public interface IAuthorizer
{
    PermissionRequest For<TPermission>() where TPermission : IPermissionDefinition;

    PermissionRequest For(PermissionDescriptor permission);
}

internal sealed class Authorizer(
    IAuthorizationExecutionStateProvider stateProvider,
    AccessSnapshotResolver resolver,
    IPermissionRegistry registry,
    BindingRegistry bindings,
    IOptions<NevoAuthorizationOptions> options,
    IServiceProvider services,
    IEnumerable<IAuthorizedQueryExecutor> executors) : IAuthorizer
{
    public PermissionRequest For<TPermission>() where TPermission : IPermissionDefinition
        => For(TPermission.Descriptor);

    public PermissionRequest For(PermissionDescriptor permission)
    {
        Check.Null(permission);
        var registered = registry.Find(permission.Id).IfNoneUnsafe((PermissionDescriptor?)null)
            ?? throw new AuthorizationConfigurationException($"Permission '{permission.Id}' is not registered.");
        return new PermissionRequest(this, registered);
    }

    internal IAuthorizationExecutionStateProvider StateProvider => stateProvider;

    internal TimeSpan MaxAge => options.Value.AccessSnapshotMaxAge;

    internal Task<Either<Exception, AccessSnapshot>> ResolveAsync(ExecutionIdentity identity, CancellationToken ct)
        => resolver.ResolveAsync(identity, ct);

    internal ResourceBindings<T>? BindingsFor<T>() => bindings.For<T>();

    internal IServiceProvider Services => services;

    internal IReadOnlyList<IAuthorizedQueryExecutor> Executors { get; } = executors.ToArray();
}

public readonly struct PermissionRequest
{
    private readonly Authorizer? _authorizer;

    internal PermissionRequest(Authorizer authorizer, PermissionDescriptor permission)
    {
        _authorizer = authorizer;
        Permission = permission;
    }

    public PermissionDescriptor Permission { get; }

    public async Task<Either<Exception, PermissionAccess>> GetAccessAsync(CancellationToken cancellationToken)
    {
        var authorizer = _authorizer ?? throw new InvalidOperationException("The permission request is not initialized.");
        var state = authorizer.StateProvider.Current;
        state.RecordAccessUse(Permission.Id);

        if (state.Identity.IsNone)
            return new IdentityUnavailableException("No execution identity is established for this execution.");

        var identity = state.Identity.IfNoneUnsafe((ExecutionIdentity?)null)!;
        var access = new PermissionAccess(authorizer, Permission, identity, state.Memo);

        // Resolving here makes a missing or failing provider visible at the operation that needed it.
        var snapshot = await access.SnapshotAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.Match<Either<Exception, PermissionAccess>>(Right: _ => access, Left: e => e);
    }

    /// <summary>
    /// Grant-free recipe over <paramref name="source"/>; synchronous, no I/O, nothing authorized yet. Bound to the frame
    /// current at this call: executed under another innermost frame it throws <see cref="AuthorizationConfigurationException"/>.
    /// Without an identity the recipe is still returned and every terminal gives <c>Left(IdentityUnavailableException)</c>.
    /// </summary>
    public AuthorizedQuery<T> Query<T>(IQueryable<T> source)
    {
        var authorizer = _authorizer ?? throw new InvalidOperationException("The permission request is not initialized.");
        Check.Null(source);
        var state = authorizer.StateProvider.Current;

        IQueryAuthority authority = state.Identity.IfNoneUnsafe((ExecutionIdentity?)null) is { } identity
            ? new PermissionAccess(authorizer, Permission, identity, state.Memo)
            : new MissingIdentityAuthority(authorizer, Permission, state.Memo);
        return PermissionAccess.CreateQuery(authorizer, authority, source);
    }

    /// <summary>Scope and kind-2 conditions for one resource, current frame, fresh snapshot.</summary>
    public async Task<Either<Exception, bool>> IsAllowedAsync<TResource>(TResource resource, CancellationToken cancellationToken)
    {
        var authorizer = _authorizer ?? throw new InvalidOperationException("The permission request is not initialized.");
        Check.Null(resource);
        PermissionAccess.ValidateForPoint(authorizer, Permission, resource);

        // One snapshot per operation: the handle's own check resolves it (no eager resolution here).
        var state = authorizer.StateProvider.Current;
        state.RecordAccessUse(Permission.Id);
        if (state.Identity.IfNoneUnsafe((ExecutionIdentity?)null) is not { } identity)
            return new IdentityUnavailableException("No execution identity is established for this execution.");

        return await new PermissionAccess(authorizer, Permission, identity, state.Memo).IsAllowedAsync(resource, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Either<Exception, Unit>> EnsureGrantedAsync(CancellationToken cancellationToken)
    {
        var access = await GetAccessAsync(cancellationToken).ConfigureAwait(false);
        if (access.TryGetLeft(out var failure, out var handle))
            return failure;

        var granted = await handle.IsGrantedAsync(cancellationToken).ConfigureAwait(false);
        if (granted.TryGetLeft(out failure, out var isGranted))
            return failure;

        return isGranted ? Unit.Default : new PermissionDeniedException(Permission.Id);
    }

    public async Task<Either<Exception, Unit>> EnsureAsync<TResource>(TResource resource, CancellationToken cancellationToken)
    {
        var authorizer = _authorizer ?? throw new InvalidOperationException("The permission request is not initialized.");
        Check.Null(resource);
        // Resource configuration is a programmer error: it must surface before any grant resolution can fail.
        PredicateComposer.ValidateForPredicate(Permission, authorizer.BindingsFor<TResource>());

        var access = await GetAccessAsync(cancellationToken).ConfigureAwait(false);
        if (access.TryGetLeft(out var failure, out var handle))
            return failure;

        return await handle.EnsureAsync(resource, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Handle bound to (frame, permission), not to a snapshot. Every operation obtains the frame's snapshot fresh at its
/// start (refreshing an expired one; DEC-09) and fails closed when that fails. No synchronous checks exist.
/// </summary>
public sealed class PermissionAccess : IQueryAuthority
{
    private readonly Authorizer _authorizer;
    private readonly AccessSnapshotMemo _memo;

    internal PermissionAccess(Authorizer authorizer, PermissionDescriptor permission, ExecutionIdentity identity, AccessSnapshotMemo memo)
    {
        _authorizer = authorizer;
        _memo = memo;
        Permission = permission;
        Identity = identity;
    }

    public PermissionDescriptor Permission { get; }

    public ExecutionIdentity Identity { get; }

    public async Task<Either<Exception, bool>> IsGrantedAsync(CancellationToken cancellationToken)
    {
        var snapshot = await SnapshotAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.Match<Either<Exception, bool>>(
            Right: s => PredicateComposer.ApplicableGrants(s, Permission).Count > 0,
            Left: e => e);
    }

    public async Task<Either<Exception, IReadOnlyList<Grant>>> GetGrantsAsync(CancellationToken cancellationToken)
    {
        var snapshot = await SnapshotAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.Match<Either<Exception, IReadOnlyList<Grant>>>(
            Right: s => PredicateComposer.ApplicableGrants(s, Permission).ToList(),
            Left: e => e);
    }

    /// <summary>
    /// Grant-free recipe over <paramref name="source"/>; no I/O, nothing authorized yet. Throws
    /// <see cref="AuthorizationConfigurationException"/> for a missing binding, a kind-3 condition for (permission, T) or a
    /// source whose provider has no registered executor.
    /// </summary>
    public AuthorizedQuery<T> Query<T>(IQueryable<T> source)
    {
        Check.Null(source);
        return CreateQuery(_authorizer, this, source);
    }

    internal static AuthorizedQuery<T> CreateQuery<T>(Authorizer authorizer, IQueryAuthority authority, IQueryable<T> source)
    {
        var permission = authority.Permission;
        var bindings = authorizer.BindingsFor<T>();
        PredicateComposer.ValidateForPredicate(permission, bindings);
        if (bindings is not null && bindings.PointConditions.TryGetValue(permission.Id, out var pointOnly) && pointOnly.Count > 0)
            throw new AuthorizationConfigurationException(
                $"Permission '{permission.Id}' has point-only conditions for '{typeof(T).FullName}'; a query cannot express them. Load with Query and call EnsureAsync per resource.");

        var provider = source.Provider;
        var executor = authorizer.Executors.FirstOrDefault(e => e.CanExecute(provider))
            ?? throw new AuthorizationConfigurationException(
                $"No IAuthorizedQueryExecutor is registered for the query provider '{provider.GetType().FullName}'.");

        return AuthorizedQuery<T>.Create(authority, source, executor, bindings);
    }

    internal static void ValidateForPoint<T>(Authorizer authorizer, PermissionDescriptor permission, T resource)
    {
        var bindings = authorizer.BindingsFor<T>();
        PredicateComposer.ValidateForPredicate(permission, bindings);
        if (bindings is not null && bindings.PointConditions.TryGetValue(permission.Id, out var pointOnly) && pointOnly.Count > 0)
            throw new AuthorizationConfigurationException(
                $"Permission '{permission.Id}' has point-only conditions for '{typeof(T).FullName}'; use EnsureAsync.");
    }

    /// <summary>Scope and kind-2 conditions. Throws <see cref="AuthorizationConfigurationException"/> when kind-3 conditions exist for (permission, T).</summary>
    public async Task<Either<Exception, bool>> IsAllowedAsync<T>(T resource, CancellationToken cancellationToken)
    {
        Check.Null(resource);
        EnsureCurrentFrame();
        var bindings = _authorizer.BindingsFor<T>();
        if (bindings is not null && bindings.PointConditions.TryGetValue(Permission.Id, out var pointOnly) && pointOnly.Count > 0)
            throw new AuthorizationConfigurationException(
                $"Permission '{Permission.Id}' has point-only conditions for '{typeof(T).FullName}'; use EnsureAsync.");
        PredicateComposer.ValidateForPredicate(Permission, bindings);

        var snapshot = await SnapshotAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.Match<Either<Exception, bool>>(
            Right: s => PredicateComposer.For(s, Permission, bindings).Compiled(resource),
            Left: e => e);
    }

    /// <summary>Scope, kind-2 conditions, then every kind-3 condition. Any false result gives <see cref="PermissionDeniedException"/>.</summary>
    public async Task<Either<Exception, Unit>> EnsureAsync<T>(T resource, CancellationToken cancellationToken)
    {
        Check.Null(resource);
        EnsureCurrentFrame();
        var bindings = _authorizer.BindingsFor<T>();
        PredicateComposer.ValidateForPredicate(Permission, bindings);

        var resolved = await SnapshotAsync(cancellationToken).ConfigureAwait(false);
        if (resolved.TryGetLeft(out var failure, out var snapshot))
            return failure;

        if (!PredicateComposer.For(snapshot, Permission, bindings).Compiled(resource))
            return new PermissionDeniedException(Permission.Id);

        if (bindings is not null && bindings.PointConditions.TryGetValue(Permission.Id, out var types))
        {
            var context = new ConditionContext(snapshot.Identity.Actor, snapshot.Identity.Effective);
            foreach (var type in types)
            {
                IPointCondition<T> condition;
                try
                {
                    condition = (IPointCondition<T>)ActivatorUtilities.GetServiceOrCreateInstance(_authorizer.Services, type);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return ex;
                }

                Either<Exception, bool> outcome;
                try
                {
                    outcome = await condition.EvaluateAsync(resource, context, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    return ex;
                }

                if (outcome.TryGetLeft(out failure, out var allowed))
                    return failure;
                if (!allowed)
                    return new PermissionDeniedException(Permission.Id);
            }
        }

        return Unit.Default;
    }

    async Task<Either<Exception, AccessSnapshot>> IQueryAuthority.SnapshotAsync(CancellationToken cancellationToken)
        => await SnapshotAsync(cancellationToken).ConfigureAwait(false);

    internal async Task<Either<Exception, AccessSnapshot>> SnapshotAsync(CancellationToken cancellationToken)
    {
        var state = EnsureCurrentFrame();
        state.RecordAccessUse(Permission.Id);
        return await _memo.GetOrResolveAsync(ct => _authorizer.ResolveAsync(Identity, ct), _authorizer.MaxAge, cancellationToken).ConfigureAwait(false);
    }

    private IAuthorizationExecutionState EnsureCurrentFrame()
    {
        var state = _authorizer.StateProvider.Current;
        if (!ReferenceEquals(state.Memo, _memo))
            throw new AuthorizationConfigurationException(
                $"The access handle for '{Permission.Id}' was used outside the frame it was created in.");
        return state;
    }
}

/// <summary>
/// The authority of a recipe created in a frame without an identity. It is bound to that frame like a handle: every
/// terminal fails closed with <see cref="IdentityUnavailableException"/> inside the frame, and executing it under another
/// frame throws <see cref="AuthorizationConfigurationException"/>.
/// </summary>
internal sealed class MissingIdentityAuthority(Authorizer authorizer, PermissionDescriptor permission, AccessSnapshotMemo memo) : IQueryAuthority
{
    public PermissionDescriptor Permission => permission;

    public Task<Either<Exception, AccessSnapshot>> SnapshotAsync(CancellationToken cancellationToken)
    {
        var state = authorizer.StateProvider.Current;
        if (!ReferenceEquals(state.Memo, memo))
            throw new AuthorizationConfigurationException(
                $"The query recipe for '{permission.Id}' was created in another frame and is executed outside it.");
        state.RecordAccessUse(permission.Id);
        return Task.FromResult<Either<Exception, AccessSnapshot>>(new IdentityUnavailableException("No execution identity is established for this execution."));
    }
}

internal static class EitherExtensions2
{
    public static bool TryGetLeft<T>(this Either<Exception, T> either, out Exception left, out T right)
    {
        Exception? l = null;
        T? r = default;
        either.Match(Right: v => r = v, Left: e => l = e);
        left = l!;
        right = r!;
        return l is not null;
    }
}
