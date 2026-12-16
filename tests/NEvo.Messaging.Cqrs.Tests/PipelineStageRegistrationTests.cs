using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

namespace NEvo.Messaging.Cqrs.Tests;

public class PipelineStageRegistrationTests
{
    [Fact]
    public void AddMessages_AssignsStageOrdersToBuiltInMiddleware()
    {
        var services = new ServiceCollection();
        services.AddMessages();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var messageConfigs = scope.ServiceProvider.GetServices<MessageProcessingMiddlewareConfig>();
        var handlerConfigs = scope.ServiceProvider.GetServices<MessageProcessingHandlerMiddlewareConfig>();

        messageConfigs.Select(config => (config.Middleware.GetType(), config.Order)).Should().Equal(
            (typeof(CorrelationIdMessageProcessingMiddleware), 100),
            (typeof(CausationIdMessageProcessingMiddleware), 110),
            (typeof(TelemetryMessageProcessingMiddleware), 210));
        handlerConfigs.Select(config => (config.Middleware.GetType(), config.Order)).Should().Equal(
            (typeof(TelemetryMessageProcessingMiddleware), 100));
    }

    [Fact]
    public void AddMiddleware_WithoutOrder_UsesCustomStage()
    {
        var services = new ServiceCollection();
        services.AddMessageProcessingMiddleware<NoopMiddleware>();
        services.AddMessageProcessingHandlerMiddleware<NoopMiddleware>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<MessageProcessingMiddlewareConfig>()
            .Order.Should().Be(MessageProcessingStage.Custom);
        scope.ServiceProvider.GetRequiredService<MessageProcessingHandlerMiddlewareConfig>()
            .Order.Should().Be(MessageProcessingHandlerStage.Custom);
    }

    private sealed class NoopMiddleware : IMessageProcessingMiddleware, IMessageProcessingHandlerMiddleware
    {
        public Task<Either<Exception, object>> ExecuteAsync(IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
            => next();

        public Task<Either<Exception, object>> ExecuteAsync(IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
            => next();
    }
}
