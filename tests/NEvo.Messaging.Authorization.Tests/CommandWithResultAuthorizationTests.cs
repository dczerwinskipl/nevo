using System.Security.Claims;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Handling;
using AuthPermissionDenied = NEvo.Authorization.PermissionDeniedException;

namespace NEvo.Messaging.Authorization.Tests;

public sealed class CommandWithResultAuthorizationTests
{
    [RequirePermission<ReadOrders>]
    public sealed record AuthorizedResultCommand(string Input) : Command<string>;

    public sealed class HandlerInvocationProbe
    {
        public int Count { get; set; }
    }

    public sealed class AuthorizedResultCommandHandler(HandlerInvocationProbe probe) : ICommandHandler<AuthorizedResultCommand, string>
    {
        public Task<Either<Exception, string>> HandleAsync(AuthorizedResultCommand command, IMessageContext context, CancellationToken cancellationToken)
        {
            probe.Count++;
            return Task.FromResult<Either<Exception, string>>($"handled:{command.Input}");
        }
    }

    private sealed class StubAccessProvider(bool grantReadOrders) : IAccessProvider
    {
        public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

        public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
        {
            var roles = grantReadOrders
                ? new[] { new RoleDefinition("reader", [ReadOrders.Descriptor.Id]) }
                : Array.Empty<RoleDefinition>();
            var assignments = grantReadOrders
                ? new[]
                {
                    new RoleAssignment(
                        "a1",
                        "reader",
                        new Dictionary<string, ScopeConstraint>(),
                        new Dictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>())
                }
                : Array.Empty<RoleAssignment>();
            return Task.FromResult<Either<Exception, AccessSource>>(new AccessSource(roles, assignments, [], null));
        }
    }

    private static ServiceProvider BuildProvider(
        HandlerInvocationProbe probe,
        SwitchableIdentitySource identitySource,
        bool grantPermission)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddSingleton(probe);
        services.AddMessages();
        services.AddCommands();
        services.AddSingleton<IExecutionIdentitySource>(identitySource);
        services.AddSingleton<IAccessProvider>(new StubAccessProvider(grantPermission));
        services.AddNevoAuthorization(auth => auth
            .AddPermission<ReadOrders>()
            .AddMessageAuthorization());
        services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(AuthorizedResultCommandHandler)));
        return services.BuildServiceProvider();
    }

    private static ExecutionIdentity Alice =>
        ExecutionIdentity.For(new Principal(PrincipalKind.User, "alice"), new ClaimsPrincipal(new ClaimsIdentity("test")));

    [Fact]
    public async Task DispatchAsync_TypedCommandWithoutRequiredPermission_ReturnsPermissionDeniedAndSkipsHandler()
    {
        // Arrange
        var probe = new HandlerInvocationProbe();
        var identity = new SwitchableIdentitySource { Identity = Alice };
        await using var provider = BuildProvider(probe, identity, grantPermission: false);
        await using var scope = provider.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new AuthorizedResultCommand("secret"), CancellationToken.None);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<AuthPermissionDenied>();
        probe.Count.Should().Be(0);
    }

    [Fact]
    public async Task DispatchAsync_TypedCommandWithRequiredPermission_RunsHandlerAndReturnsResult()
    {
        // Arrange
        var probe = new HandlerInvocationProbe();
        var identity = new SwitchableIdentitySource { Identity = Alice };
        await using var provider = BuildProvider(probe, identity, grantPermission: true);
        await using var scope = provider.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new AuthorizedResultCommand("allowed"), CancellationToken.None);

        // Assert
        result.Should().BeRight().Which.Should().Be("handled:allowed");
        probe.Count.Should().Be(1);
    }
}
