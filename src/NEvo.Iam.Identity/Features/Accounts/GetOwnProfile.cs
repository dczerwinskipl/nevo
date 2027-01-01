using Microsoft.AspNetCore.Identity;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Iam.Identity;

/// <summary>What a signed-in user may know about the own account. No permission is needed: nobody can ask about somebody else.</summary>
internal sealed record OwnProfileDto(string UserName, string? Email, bool MfaEnabled, IReadOnlyList<OwnPermissionDto> Permissions);

/// <summary>One grant of a permission, as IAM enforces it now; a permission granted twice is there twice.</summary>
internal sealed record OwnPermissionDto(string Permission, string DisplayName, string? Group, ScopeDto Scope);

/// <summary>The signed-in user's own account and effective permissions.</summary>
internal sealed record GetOwnProfile : Query<OwnProfileDto>;

internal sealed class GetOwnProfileHandler(
    UserManager<IamUser> users, ICurrentIdentity current, IPermissionRegistry registry, IAuthorizer authorizer)
    : IQueryHandler<GetOwnProfile, OwnProfileDto>
{
    public async Task<Either<Exception, OwnProfileDto>> HandleAsync(
        GetOwnProfile query, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        // An application signs in too, with client credentials, but it has no profile.
        if (current.Identity.Effective is not { Kind: PrincipalKind.User } caller)
            return new ResourceNotFoundException("Only a signed-in user has a profile.");

        if (await users.FindByIdAsync(caller.Id) is not { } user)
            return new ResourceNotFoundException($"Account '{caller.Id}' does not exist.");

        // The grants are read once for the request, not for every permission.
        var permissions = new List<OwnPermissionDto>();
        foreach (var permission in registry.All.OrderBy(p => p.Id.Value, StringComparer.Ordinal))
        {
            var access = await authorizer.For(permission).GetAccessAsync(cancellationToken);
            var grants = await access.BindAsync(a => a.GetGrantsAsync(cancellationToken));
            if (grants.IsLeft)
                return grants.LeftAsEnumerable().First();

            grants.IfRight(list => permissions.AddRange(list.Select(grant => new OwnPermissionDto(
                permission.Id.Value, permission.DisplayName, permission.Group, Scope(grant)))));
        }

        return new OwnProfileDto(user.UserName ?? user.Id, user.Email, user.TwoFactorEnabled, permissions);
    }

    private static ScopeDto Scope(Grant grant) => new(grant.Constraints.ToDictionary(
        constraint => constraint.Key,
        constraint => constraint.Value is ScopeConstraint.Values values
            ? new ScopeValueDto([.. values.Items.Order(StringComparer.Ordinal)], false)
            : ScopeValueDto.All));
}
