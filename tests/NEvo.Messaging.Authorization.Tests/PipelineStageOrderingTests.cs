using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

namespace NEvo.Messaging.Authorization.Tests;

public class PipelineStageOrderingTests
{
    [Fact]
    public void MessageAuthorization_RegistersMiddlewaresAtTheirStages()
    {
        using var harness = new PipelineHarness(guard: true);
        using var scope = harness.Root.CreateScope();

        var messageOrders = scope.ServiceProvider.GetServices<MessageProcessingMiddlewareConfig>()
            .Where(c => c.Middleware is AuthorizationContextMiddleware).Select(c => c.Order);
        var handlerOrders = scope.ServiceProvider.GetServices<MessageProcessingHandlerMiddlewareConfig>()
            .ToDictionary(c => c.Middleware.GetType(), c => c.Order);

        messageOrders.Should().Equal(MessageProcessingStage.Authorization);
        handlerOrders[typeof(PermissionEnforcementMiddleware)].Should().Be(MessageProcessingHandlerStage.Authorization);
        handlerOrders[typeof(ScopedAccessGuardMiddleware)].Should().Be(MessageProcessingHandlerStage.Inbox + 50);
        handlerOrders[typeof(ScopedAccessGuardMiddleware)].Should().BeGreaterThan(MessageProcessingHandlerStage.Inbox).And.BeLessThan(MessageProcessingHandlerStage.Resilience);
        handlerOrders[typeof(PermissionEnforcementMiddleware)].Should().BeLessThan(MessageProcessingHandlerStage.Transaction);
        MessageProcessingStage.Authorization.Should().BeLessThan(MessageProcessingStage.TransactionRetry);
    }

    [Fact]
    public void MessageAuthorization_WithoutGuardOption_DoesNotRegisterTheGuard()
    {
        using var harness = new PipelineHarness(guard: false);
        using var scope = harness.Root.CreateScope();

        scope.ServiceProvider.GetServices<MessageProcessingHandlerMiddlewareConfig>()
            .Should().NotContain(c => c.Middleware is ScopedAccessGuardMiddleware);
    }

    private static Task<Either<Exception, object>> Success()
        => Task.FromResult(Either<Exception, object>.Right((object)Unit.Default));
}
