using System.Reflection;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;

namespace NEvo.Messaging.Tests.Handling;

/// <summary>AC1: a host that does not use DDD gets none of it with NEvo.Messaging.</summary>
public class NonDddHostTests
{
    public record Happened : Event;

    public sealed class OnHappened : IEventHandler<Happened>
    {
        public Task<Either<Exception, Unit>> HandleAsync(Happened message, IMessageContext messageContext, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }

    [Fact]
    public async Task PublishEvent_StandardMessagingHost_LoadsNoDddAssembly()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddMessages();
        services.AddEvents();
        services.Configure<MessageHandlerExtractorConfiguration>(options => options.Handlers.Add(typeof(OnHappened)));
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        // Act
        var result = await scope.ServiceProvider.GetRequiredService<IEventPublisher>().PublishAsync(new Happened(), CancellationToken.None);

        // Assert
        result.IsRight.Should().BeTrue();
        AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetName().Name)
            .Should().NotContain(name => name!.StartsWith("NEvo.Ddd", StringComparison.Ordinal));
        Referenced(typeof(IMessage).Assembly)
            .Should().NotContain(name => name.StartsWith("NEvo.Ddd", StringComparison.Ordinal));
    }

    // Every NEvo assembly that NEvo.Messaging brings, directly or not.
    private static IEnumerable<string> Referenced(Assembly assembly)
        => assembly.GetReferencedAssemblies()
            .Where(name => name.Name!.StartsWith("NEvo.", StringComparison.Ordinal))
            .SelectMany(name => Referenced(Assembly.Load(name)).Prepend(name.Name!));
}
