using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;
using NEvo.Iam.Management;

namespace NEvo.Iam.Features;

/// <summary>
/// The authorization checks every IAM command makes in-process with the local provider: the command's own permission and
/// anti-escalation (DEC-17, no administrator exemption). Scoped, shared by the command slices.
/// </summary>
internal sealed class AntiEscalationGuard(IAuthorizer authorizer, IPermissionRegistry registry)
{
    private readonly IAuthorizer _authorizer = Check.Null(authorizer);
    private readonly IPermissionRegistry _registry = Check.Null(registry);

    /// <summary>The actor is granted <paramref name="permission"/>; otherwise the denial.</summary>
    public async Task<Exception?> RequireAsync(PermissionDescriptor permission, CancellationToken cancellationToken)
        => (await _authorizer.For(permission).EnsureGrantedAsync(cancellationToken)).Failed(out var denied, out _) ? denied : null;

    /// <summary>The actor holds at least one grant of each permission (any scope): one can only name what one holds.</summary>
    public async Task<Exception?> EnsureHeldAsync(IEnumerable<PermissionDescriptor> permissions, CancellationToken cancellationToken)
    {
        foreach (var permission in permissions)
        {
            if ((await ActorGrantsAsync(permission, cancellationToken)).Failed(out var error, out var held))
                return error;
            if (held.Count == 0)
                return new PermissionDeniedException(permission.Id);
        }

        return null;
    }

    /// <summary>
    /// When the change results in effective grants, the actor needs <c>iam.access.manage</c>, and each resulting grant must be
    /// covered by one of the actor's own effective grants.
    /// </summary>
    public async Task<Exception?> EnsureCoveredAsync(IReadOnlyList<Grant> resulting, CancellationToken cancellationToken)
    {
        if (resulting.Count == 0)
            return null;
        if (await RequireAsync(ManageAccess.Descriptor, cancellationToken) is { } denied)
            return denied;

        return await EnsureGrantsCoveredAsync(resulting, cancellationToken);
    }

    /// <summary>
    /// Every grant is covered by one of the actor's own effective grants. It asks for no permission of its own: an operation on a
    /// principal that already holds these grants (an account or client of <c>NEvo.Iam.Identity</c>) gives nobody a new grant.
    /// </summary>
    public async Task<Exception?> EnsureGrantsCoveredAsync(IReadOnlyList<Grant> grants, CancellationToken cancellationToken)
    {
        foreach (var group in grants.GroupBy(g => g.Permission))
        {
            if (_registry.Find(group.Key).IfNoneUnsafe((PermissionDescriptor?)null) is not { } descriptor)
                return new PermissionDeniedException(group.Key);

            if ((await ActorGrantsAsync(descriptor, cancellationToken)).Failed(out var error, out var held))
                return error;
            if (group.Any(wanted => !held.Any(own => Covers(own, wanted))))
                return new PermissionDeniedException(group.Key);
        }

        return null;
    }

    /// <summary><paramref name="own"/> covers <paramref name="wanted"/>: same permission and, per dimension, <c>Unrestricted</c> or a superset.</summary>
    public static bool Covers(Grant own, Grant wanted)
        => own.Permission == wanted.Permission
           && wanted.Constraints.All(c => own.Constraints.TryGetValue(c.Key, out var held) && Covers(held, c.Value))
           && own.Constraints.Keys.All(wanted.Constraints.ContainsKey);

    /// <summary>The coverage rule of anti-escalation and of DEC-03 subsets.</summary>
    public static bool Covers(ScopeConstraint held, ScopeConstraint wanted) => (held, wanted) switch
    {
        (ScopeConstraint.Unrestricted, _) => true,
        (ScopeConstraint.Values h, ScopeConstraint.Values w) => w.Items.All(h.Items.Contains),
        _ => false
    };

    private async Task<Either<Exception, IReadOnlyList<Grant>>> ActorGrantsAsync(PermissionDescriptor permission, CancellationToken cancellationToken)
    {
        if ((await _authorizer.For(permission).GetAccessAsync(cancellationToken)).Failed(out var accessError, out var access))
            return accessError;
        return await access.GetGrantsAsync(cancellationToken);
    }
}
