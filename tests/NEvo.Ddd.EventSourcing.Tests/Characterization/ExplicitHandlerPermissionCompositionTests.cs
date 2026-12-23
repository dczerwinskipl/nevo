using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Ddd.EventSourcing.Handling;
using NEvo.Messaging;
using NEvo.Messaging.Authorization;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

namespace NEvo.Ddd.EventSourcing.Tests.Characterization;

// Proves message-level and explicit-handler-method permissions compose (AND) through
// the real explicit Event Sourced handler discovery/registration path — not a
// hand-built MessageHandlerDescription — enforced by the real PermissionEnforcementMiddleware.
public class ExplicitHandlerPermissionCompositionTests
{
    public sealed class CommandPermission : IPermissionDefinition
    {
        public static PermissionDescriptor Descriptor { get; } = Permission.Define("command.permission", "Command permission");
    }

    public sealed class HandlerPermission : IPermissionDefinition
    {
        public static PermissionDescriptor Descriptor { get; } = Permission.Define("handler.permission", "Handler permission");
    }

    [RequirePermission<CommandPermission>]
    public record SecuredCommand(Guid DocumentId) : DocumentCommand(DocumentId);

    public class SecuredExplicitEsHandler : IEventSourcedCommandHandler<SecuredCommand, Document, Guid>
    {
        [RequirePermission<HandlerPermission>]
        public EitherAsync<Exception, IEnumerable<IAggregateEvent<Document, Guid>>> HandleAsync(SecuredCommand command, Option<Document> aggregate, CancellationToken cancellationToken)
            => new IAggregateEvent<Document, Guid>[] { new DocumentChanged(command.DocumentId, "Secured") };
    }

    private sealed class FixedIdentitySource : IExecutionIdentitySource
    {
        public int Priority => 0;

        public Option<ExecutionIdentity> TryGetIdentity()
            => ExecutionIdentity.For(new Principal(PrincipalKind.User, "anna"));
    }

    private sealed class GrantingProvider(params PermissionId[] granted) : IAccessProvider
    {
        public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

        public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, AccessSource>>(
                new AccessSource([], [], granted.Select(id => new Grant(id, new Dictionary<string, ScopeConstraint>())).ToList(), "r"));
    }

    private static ServiceProvider BuildProvider(params PermissionId[] granted)
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddMessages();
        services.AddEventSourcing(typeof(Document));
        services.AddScoped<IEventSourcedCommandHandler<SecuredCommand, Document, Guid>, SecuredExplicitEsHandler>();
        services.Configure<MessageHandlerExtractorConfiguration>(options =>
        {
            options.Handlers.Add(typeof(SecuredExplicitEsHandler));
        });
        services.AddSingleton<IExecutionIdentitySource, FixedIdentitySource>();
        services.AddSingleton<IAccessProvider>(new GrantingProvider(granted));
        services.AddNevoAuthorization(b => b
            .AddPermission<CommandPermission>()
            .AddPermission<HandlerPermission>()
            .AddMessageAuthorization());
        return services.BuildServiceProvider();
    }

    private static async Task<Either<Exception, object>> RunAsync(ServiceProvider provider)
    {
        var registry = provider.GetRequiredService<IMessageHandlerRegistry>();
        var handler = registry.GetMessageHandler(typeof(SecuredCommand)).Should().BeRight().Which;
        using var scope = provider.CreateScope();
        var middleware = scope.ServiceProvider.GetServices<MessageProcessingHandlerMiddlewareConfig>()
            .Select(c => c.Middleware).OfType<PermissionEnforcementMiddleware>().Single();
        var context = new MessageContext(new Dictionary<string, string>(), scope.ServiceProvider);

        return await middleware.ExecuteAsync(
            handler, new SecuredCommand(Guid.NewGuid()), context,
            () => Task.FromResult(Either<Exception, object>.Right((object)Unit.Default)), CancellationToken.None);
    }

    [Fact]
    public void SecuredExplicitEsHandler_IsDiscoveredNormally_WithANonNullMethod()
    {
        var provider = BuildProvider();
        var registry = provider.GetRequiredService<IMessageHandlerRegistry>();

        var handler = registry.GetMessageHandler(typeof(SecuredCommand)).Should().BeRight().Which;

        handler.HandlerDescription.Method.Should().NotBeNull();
        handler.HandlerDescription.Method!.Name.Should().Be(nameof(SecuredExplicitEsHandler.HandleAsync));
    }

    [Fact]
    public async Task PermissionEnforcementMiddleware_UserHasBothPermissions_Allows()
    {
        using var provider = BuildProvider(CommandPermission.Descriptor.Id, HandlerPermission.Descriptor.Id);

        (await RunAsync(provider)).Should().BeRight();
    }

    [Fact]
    public async Task PermissionEnforcementMiddleware_UserHasOnlyCommandPermission_DeniesOnTheHandlerRequirement()
    {
        using var provider = BuildProvider(CommandPermission.Descriptor.Id);

        (await RunAsync(provider)).Should().BeLeft().Which.Should().BeOfType<PermissionDeniedException>();
    }

    [Fact]
    public async Task PermissionEnforcementMiddleware_UserHasOnlyHandlerPermission_DeniesOnTheCommandRequirement()
    {
        using var provider = BuildProvider(HandlerPermission.Descriptor.Id);

        (await RunAsync(provider)).Should().BeLeft().Which.Should().BeOfType<PermissionDeniedException>();
    }

    [Fact]
    public async Task PermissionEnforcementMiddleware_UserHasNeitherPermission_Denies()
    {
        using var provider = BuildProvider();

        (await RunAsync(provider)).Should().BeLeft().Which.Should().BeOfType<PermissionDeniedException>();
    }
}
