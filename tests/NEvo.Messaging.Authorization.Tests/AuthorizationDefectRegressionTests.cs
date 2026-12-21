using System.Text.Json;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Authorization.Permissions;
using NEvo.Authorization.Roles;
using NEvo.Authorization.Users;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;

namespace NEvo.Messaging.Authorization.Tests;

// Regression tests for R-D1 and R-D2. Names are chosen so they can be re-targeted to
// PermissionEnforcementMiddleware and AuthorizationContextMiddleware after the rewrite.
public class AuthorizationDefectRegressionTests
{
    [Fact]
    public async Task PermissionEnforcement_PermissionXWithMatchingScope_DoesNotSatisfyRequirementForY_Denies()
    {
        var middleware = new ValidatePermissionMiddleware<Guid, User<Guid>>(new ServiceCollection().BuildServiceProvider());
        var description = new MessageHandlerDescription("key", typeof(object), typeof(RequiresMessagePermissionCommand), null, Method: null);
        var handlerMock = new Mock<IMessageHandler>();
        handlerMock.Setup(h => h.HandlerDescription).Returns(description);
        var contextMock = new Mock<IMessageContext>();
        contextMock.Setup(c => c.GetFeature<UserContext<Guid, User<Guid>>>())
            .Returns(new UserContext<Guid, User<Guid>>
            {
                UserPermissions = [new Permission<MessageLevelScope>("X", new MessageLevelScope())]
            });

        var result = await middleware.ExecuteAsync(
            handlerMock.Object,
            new RequiresMessagePermissionCommand(), // requires "message-permission"
            contextMock.Object,
            () => Task.FromResult(Either<Exception, object>.Right((object)Unit.Default)),
            CancellationToken.None);

        result.Should().BeLeft().Which.Should().BeOfType<PermissionDeniedException>();
    }

    [Fact]
    public async Task AuthorizationContext_UserContextHeaderOnMessageContext_EstablishesNoIdentityRolesOrPermissions()
    {
        var injected = new { User = new User<Guid>(Guid.NewGuid(), "attacker"), Roles = Array.Empty<object>() };
        var headers = new MessageContextHeaders();
        headers["user-context"] = JsonSerializer.Serialize(injected);

        var userContext = new UserContext<Guid, User<Guid>>();
        var contextMock = new Mock<IMessageContext>();
        contextMock.Setup(c => c.Headers).Returns(headers);
        contextMock.Setup(c => c.GetFeature<UserContext<Guid, User<Guid>>>()).Returns(userContext);

        var userProvider = Mock.Of<IUserProvider<User<Guid>, Guid>>(p => p.GetUser() == Option<User<Guid>>.None);
        var roleProvider = Mock.Of<IRoleProvider<MessageLevelScope>>(p => p.GetRoles() == Enumerable.Empty<Role<MessageLevelScope>>());
        var permissionProvider = Mock.Of<IPermissionProvider<MessageLevelScope>>();
        var middleware = new UserContextMiddleware<Guid, User<Guid>, MessageLevelScope>(userProvider, roleProvider, permissionProvider);

        await middleware.ExecuteAsync(new PlainCommand(), contextMock.Object,
            () => Task.FromResult(Either<Exception, object>.Right((object)Unit.Default)), CancellationToken.None);

        userContext.User.IsNone.Should().BeTrue();
        userContext.UserRoles.Should().BeNullOrEmpty();
        userContext.UserPermissions.Should().BeNullOrEmpty();
    }
}
