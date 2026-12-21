using LanguageExt;
using NEvo.Authorization;
using NEvo.Authorization.Permissions;
using NEvo.Authorization.Roles;
using NEvo.Authorization.Users;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

using static LanguageExt.Prelude;

namespace NEvo.Messaging.Authorization;

/// <summary>
/// Populates the user context of the message. Register it as message middleware at
/// <see cref="MessageProcessingStage.Authorization"/>.
/// </summary>
public class UserContextMiddleware<TId, TUser, TRoleDataScope>(
    IUserProvider<TUser, TId> userProvider,
    IRoleProvider<TRoleDataScope> roleProvider,
    IPermissionProvider<TRoleDataScope> permissionProvider
) : IMessageProcessingMiddleware
    where TUser : User<TId>
    where TRoleDataScope : AuthDataScope
{
    private readonly IUserProvider<TUser, TId> _userProvider = Check.Null(userProvider);
    private readonly IRoleProvider<TRoleDataScope> _roleProvider = Check.Null(roleProvider);
    private readonly IPermissionProvider<TRoleDataScope> _permissionProvider = Check.Null(permissionProvider);

    public Task<Either<Exception, object>> ExecuteAsync(IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        var userContext = context.GetUserContext<TId, TUser>();
        ResolveUserWithRoles(context)
            .Iter((userWithRoles) => PopulateUserContext(userContext, userWithRoles));

        return next();
    }
    // Identity, roles and permissions come only from the registered providers; message headers
    // (client-controllable, e.g. "user-context") are never trusted.
    private Option<UserWithRoles> ResolveUserWithRoles(IMessageContext context) => FromProviders();

    private Option<UserWithRoles> FromProviders()
        => _userProvider
            .GetUser()
            .Map(user => new UserWithRoles(user, _roleProvider.GetRoles()));

    private void PopulateUserContext(UserContext<TId, TUser> userContext, UserWithRoles userWithRoles)
    {
        userContext.User = userWithRoles.User;
        userContext.UserRoles = userWithRoles.Roles;
        userContext.UserPermissions = _permissionProvider.GetPermissions(userWithRoles.Roles);
    }

    private record UserWithRoles(TUser User, IEnumerable<Role<TRoleDataScope>> Roles);
}

