using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Authorization;
using NEvo.Authorization.Permissions;
using NEvo.Authorization.Roles;
using NEvo.Authorization.Users;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

namespace NEvo.Messaging.Authorization.Tests;

public class PipelineStageOrderingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LoggingAndUserContext_RunOutsideCustomMiddleware_RegardlessOfRegistrationOrder(bool customFirst)
    {
        var log = new List<string>();
        var user = new User<Guid>(Guid.NewGuid(), "user");
        var userContext = new UserContext<Guid, User<Guid>>();
        var contextMock = new Mock<IMessageContext>();
        contextMock.Setup(c => c.Headers).Returns(new MessageContextHeaders());
        contextMock.Setup(c => c.GetFeature<UserContext<Guid, User<Guid>>>()).Returns(userContext);

        var services = new ServiceCollection();
        services.AddSingleton<ILogger<LoggingMessageProcessingMiddleware>>(new RecordingLogger(log));
        services.AddSingleton(Mock.Of<IUserProvider<User<Guid>, Guid>>(p => p.GetUser() == Option<User<Guid>>.Some(user)));
        services.AddSingleton(Mock.Of<IRoleProvider<Scope>>(p => p.GetRoles() == Enumerable.Empty<Role<Scope>>()));
        services.AddSingleton(Mock.Of<IPermissionProvider<Scope>>());
        services.AddSingleton(new CustomMessageMiddleware(() => log.Add(userContext.User == user ? "custom with user" : "custom without user")));

        if (customFirst)
        {
            services.AddMessageProcessingMiddleware<CustomMessageMiddleware>();
        }

        services.AddMessageProcessingMiddleware<UserContextMiddleware<Guid, User<Guid>, Scope>>(MessageProcessingStage.Authorization);
        services.AddMessageProcessingMiddleware<LoggingMessageProcessingMiddleware>(MessageProcessingStage.Observability);

        if (!customFirst)
        {
            services.AddMessageProcessingMiddleware<CustomMessageMiddleware>();
        }

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var pipeline = new MiddlewareHandler<(IMessage, IMessageContext), Either<Exception, object>>(
            scope.ServiceProvider.GetServices<MessageProcessingMiddlewareConfig>());

        await pipeline.ExecuteAsync((_, _) => Success(), (new PlainCommand(), contextMock.Object), CancellationToken.None);

        log.Should().Equal("logging", "custom with user", "logging");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ValidatePermission_RunsOutsideCustomMiddleware_RegardlessOfRegistrationOrder(bool customFirst)
    {
        var customExecuted = false;
        var contextMock = new Mock<IMessageContext>();
        contextMock.Setup(c => c.GetFeature<UserContext<Guid, User<Guid>>>()).Returns(new UserContext<Guid, User<Guid>>());
        var description = new MessageHandlerDescription("key", typeof(object), typeof(RequiresMessagePermissionCommand), null, Method: null);
        var handler = Mock.Of<IMessageHandler>(h => h.HandlerDescription == description);

        var services = new ServiceCollection();
        services.AddSingleton(new CustomHandlerMiddleware(() => customExecuted = true));

        if (customFirst)
        {
            services.AddMessageProcessingHandlerMiddleware<CustomHandlerMiddleware>();
        }

        services.AddMessageProcessingHandlerMiddleware<ValidatePermissionMiddleware<Guid, User<Guid>>>(MessageProcessingHandlerStage.Authorization);

        if (!customFirst)
        {
            services.AddMessageProcessingHandlerMiddleware<CustomHandlerMiddleware>();
        }

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var pipeline = new MiddlewareHandler<(IMessageHandler, IMessage, IMessageContext), Either<Exception, object>>(
            scope.ServiceProvider.GetServices<MessageProcessingHandlerMiddlewareConfig>());

        var result = await pipeline.ExecuteAsync((_, _) => Success(), (handler, new RequiresMessagePermissionCommand(), contextMock.Object), CancellationToken.None);

        result.Should().BeLeft().Which.Should().BeOfType<PermissionDeniedException>();
        customExecuted.Should().BeFalse();
    }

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

    public record Scope : AuthDataScope;

    private sealed class CustomMessageMiddleware(Action onExecute) : IMessageProcessingMiddleware
    {
        public Task<Either<Exception, object>> ExecuteAsync(IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
        {
            onExecute();
            return next();
        }
    }

    private sealed class CustomHandlerMiddleware(Action onExecute) : IMessageProcessingHandlerMiddleware
    {
        public Task<Either<Exception, object>> ExecuteAsync(IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
        {
            onExecute();
            return next();
        }
    }

    private sealed class RecordingLogger(List<string> log) : ILogger<LoggingMessageProcessingMiddleware>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => log.Add("logging");
    }
}
