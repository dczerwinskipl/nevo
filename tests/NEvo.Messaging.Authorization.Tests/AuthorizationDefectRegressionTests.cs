using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Messaging.Context;
using NEvo.Authorization.Extensibility;
using AuthPermissionDenied = NEvo.Authorization.PermissionDeniedException;

namespace NEvo.Messaging.Authorization.Tests;

// Regression tests for R-D1 (permission matched by id) and R-D2 (message headers never establish identity),
// targeted at PermissionEnforcementMiddleware and AuthorizationContextMiddleware.
public class AuthorizationDefectRegressionTests
{
    [Fact]
    public async Task PermissionEnforcement_PermissionXWithMatchingScope_DoesNotSatisfyRequirementForY_Denies()
    {
        using var harness = new PipelineHarness();
        harness.Provider.Grants.Add(harness.Grant<ApproveOrders>(Companies.A)); // X, scope irrelevant to Y

        var result = await harness.DispatchAsync(new ReadCommand()); // requires Y = orders.read

        result.Should().BeLeft().Which.Should().BeOfType<AuthPermissionDenied>().Which.Permission.Should().Be(ReadOrders.Descriptor.Id);
        harness.Recorder.Handled.Should().BeEmpty();
    }

    [Fact]
    public async Task AuthorizationContext_UserContextHeaderOnMessageContext_EstablishesNoIdentityRolesOrPermissions()
    {
        using var harness = new PipelineHarness();
        harness.Identity.Identity = null;
        using var scope = harness.Root.CreateScope();
        var headers = new Dictionary<string, string>
        {
            ["user-context"] = "{\"User\":{\"Name\":\"attacker\"},\"Roles\":[]}",
            ["nevo-auth-actor"] = "attacker",
        };
        var context = new MessageContext(headers, scope.ServiceProvider);
        var middleware = scope.ServiceProvider.GetRequiredService<AuthorizationContextMiddleware>();
        Option<ExecutionIdentity> seen = ExecutionIdentity.System("sentinel");

        var result = await middleware.ExecuteAsync(new NoRequirementCommand(), context, () =>
        {
            seen = context.GetFeature<AuthorizationFeature>().Identity;
            return Task.FromResult<Either<Exception, object>>(Unit.Default);
        }, CancellationToken.None);

        result.Should().BeRight();
        seen.IsNone.Should().BeTrue();
        scope.ServiceProvider.GetRequiredService<IAuthorizationExecutionStateProvider>().Current.Identity.IsNone.Should().BeTrue();
    }
}
