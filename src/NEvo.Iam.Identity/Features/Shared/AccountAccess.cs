using Microsoft.AspNetCore.Identity;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Iam.Identity.Accounts;
using NEvo.Messaging.Context;
using OpenIddict.Abstractions;

namespace NEvo.Iam.Identity.Features;

/// <summary>What the account commands share: the lookup, Identity's results and the revocation of what an account holds.</summary>
internal sealed class AccountAccess(
    UserManager<IamUser> users, IamDbContext db, PrincipalGuard principals,
    IOpenIddictTokenManager tokens, IOpenIddictAuthorizationManager authorizations)
{
    private readonly IamDbContext _db = Check.Null(db);
    private readonly PrincipalGuard _principals = Check.Null(principals);

    public UserManager<IamUser> Users { get; } = Check.Null(users);

    public static string Target(string accountId) => PrincipalGuard.User + ":" + accountId;

    /// <summary>The account as stored now, which the actor may manage (§7a anti-escalation); otherwise the failure.</summary>
    public async Task<Either<Exception, IamUser>> ManageableAsync(string accountId, CancellationToken cancellationToken)
    {
        var user = string.IsNullOrEmpty(accountId) ? null : await Users.FindByIdAsync(accountId);
        if (user is not null)
        {
            await _db.Entry(user).ReloadAsync(cancellationToken);
            if (_db.Entry(user).State == Microsoft.EntityFrameworkCore.EntityState.Detached)
                user = null;
        }

        if (user is null)
            return new ResourceNotFoundException($"Account '{accountId}' does not exist.");
        if (await _principals.EnsureManageableAsync(PrincipalGuard.User, user.Id, cancellationToken) is { } denied)
            return denied;
        return user;
    }

    /// <summary>
    /// Ends the sessions of the account (security stamp) and revokes its authorizations and tokens, as tracked changes inside the
    /// running operation. Already issued access tokens stay valid until they expire.
    /// </summary>
    public async Task RevokeAsync(IamUser user, CancellationToken cancellationToken)
    {
        Ensure(await Users.UpdateSecurityStampAsync(user));
        await tokens.RevokeBySubjectAsync(user.Id, cancellationToken);
        await authorizations.RevokeBySubjectAsync(user.Id, cancellationToken);
    }

    /// <summary>A refused Identity write (validation, concurrency) fails the operation, which rolls back.</summary>
    public static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new IamAccountOperationException([.. result.Errors.Select(e => e.Code)]);
    }
}
