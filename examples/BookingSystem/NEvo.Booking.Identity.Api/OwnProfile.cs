using Microsoft.AspNetCore.Identity;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Iam;
using NEvo.Iam.Identity;

namespace NEvo.Booking.Identity.Api;

/// <summary>What a signed-in user may know about the own account. No permission is needed: nobody can ask about somebody else.</summary>
public sealed record OwnProfile(string UserName, string? Email, bool MfaEnabled, IReadOnlyList<OwnPermission> Permissions);

/// <summary>One grant of a permission, as IAM enforces it now; a permission granted twice is there twice.</summary>
public sealed record OwnPermission(string Permission, string DisplayName, string? Group, ScopeDto Scope);

public static class OwnProfileEndpoint
{
    /// <summary>
    /// An endpoint of this example, for the admin console: the management API of NEvo.Iam has nothing about the caller. It is
    /// <c>me</c> below <paramref name="prefix"/>, which is the prefix the host gives to the rest of the management API.
    /// </summary>
    public static IEndpointConventionBuilder MapOwnProfile(this IEndpointRouteBuilder endpoints, string prefix = "/iam")
        => endpoints.MapGet($"{prefix}/me", async (
            UserManager<IamUser> users, ICurrentIdentity current, IPermissionRegistry registry, IAuthorizer authorizer,
            CancellationToken cancellationToken) =>
        {
            // An application signs in too, with client credentials, but it has no profile.
            if (current.Identity.Effective is not { Kind: PrincipalKind.User } caller || await users.FindByIdAsync(caller.Id) is not { } user)
                return Results.NotFound();

            // The grants are read once for the request, not for every permission.
            var permissions = new List<OwnPermission>();
            foreach (var permission in registry.All.OrderBy(p => p.Id.Value, StringComparer.Ordinal))
            {
                var access = (await authorizer.For(permission).GetAccessAsync(cancellationToken)).Match(value => value, error => throw error);
                var grants = (await access.GetGrantsAsync(cancellationToken)).Match(value => value, error => throw error);
                permissions.AddRange(grants.Select(grant => new OwnPermission(
                    permission.Id.Value, permission.DisplayName, permission.Group, Scope(grant))));
            }

            return Results.Ok(new OwnProfile(user.UserName ?? user.Id, user.Email, user.TwoFactorEnabled, permissions));
        }).RequireAuthorization().ExcludeFromDescription();

    private static ScopeDto Scope(Grant grant) => new(grant.Constraints.ToDictionary(
        constraint => constraint.Key,
        constraint => constraint.Value is ScopeConstraint.Values values
            ? new ScopeValueDto([.. values.Items.Order(StringComparer.Ordinal)], false)
            : ScopeValueDto.All));
}
