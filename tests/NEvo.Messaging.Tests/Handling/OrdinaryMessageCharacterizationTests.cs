using System.Collections.Concurrent;
using System.Diagnostics;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Messaging.Attributes;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.Tests.Handling;

/// <summary>
/// What the pipeline does with an ordinary event. The in-process message (D11) changes these places for itself only, so
/// all of this stays for every other message.
/// </summary>
public class OrdinaryMessageCharacterizationTests
{
    public record Plain : Event;

    [PrivateMessage]
    public record Private : Event;

    public sealed class Calls
    {
        public ConcurrentQueue<object> Received { get; } = new();
    }

    public class FailingHandler(Calls calls) : IEventHandler<Plain>
    {
        public Task<Either<Exception, Unit>> HandleAsync(Plain message, IMessageContext messageContext, CancellationToken cancellationToken)
        {
            calls.Received.Enqueue(message);
            return Task.FromResult<Either<Exception, Unit>>(new InvalidOperationException("first"));
        }
    }

    public class SucceedingHandler(Calls calls) : IEventHandler<Plain>
    {
        public Task<Either<Exception, Unit>> HandleAsync(Plain message, IMessageContext messageContext, CancellationToken cancellationToken)
        {
            calls.Received.Enqueue(message);
            return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
        }
    }

    [Fact]
    public async Task ProcessMessage_OrdinaryEventWithoutTransaction_RunsEveryHandlerWithTheMessage()
    {
        // Arrange
        var calls = new Calls();
        await using var provider = Host(calls);
        await using var scope = provider.CreateAsyncScope();
        var message = new Plain();

        // Act
        var result = await Process(scope.ServiceProvider, message);

        // Assert
        result.IsLeft.Should().BeTrue();
        calls.Received.Should().HaveCount(2).And.OnlyContain(received => ReferenceEquals(received, message));
    }

    [Fact]
    public async Task ProcessMessage_OrdinaryEvent_NamesTheMessageTypeInTelemetry()
    {
        // Arrange
        var tags = new ConcurrentQueue<string?>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == Telemetry.MessageProcessing,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => tags.Enqueue(activity.GetTagItem("message") as string),
        };
        ActivitySource.AddActivityListener(listener);
        await using var provider = Host(new Calls());
        await using var scope = provider.CreateAsyncScope();

        // Act
        await Process(scope.ServiceProvider, new Plain());

        // Assert
        tags.Should().Contain(typeof(Plain).FullName);
    }

    [Theory]
    [InlineData(typeof(Plain))]
    [InlineData(typeof(Private))]
    public void EnvelopeMapper_OrdinaryOrPrivateEvent_TravelsBothWays(Type messageType)
    {
        // Arrange
        var mapper = new MessageEnvelopeMapper(new DefaultMessageSerializer(new DefaultMessageTypeMapper()));
        var message = (IMessage)Activator.CreateInstance(messageType)!;

        // Act
        var received = mapper
            .ToMessageEnvelopeDTO(new MessageEnvelope(message, []))
            .Bind(mapper.ToMessageEnvelope);

        // Assert
        received.Match(envelope => envelope.Message, error => throw error).Should().Be(message);
    }

    private static ServiceProvider Host(Calls calls)
    {
        var services = new ServiceCollection();
        services.AddSingleton(calls);
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddMessages();
        services.AddEvents();
        services.Configure<MessageHandlerExtractorConfiguration>(options =>
        {
            options.Handlers.Add(typeof(FailingHandler));
            options.Handlers.Add(typeof(SucceedingHandler));
        });
        return services.BuildServiceProvider();
    }

    private static Task<Either<Exception, Unit>> Process(IServiceProvider services, IMessage message)
        => services.GetRequiredService<IMessageProcessor>().ProcessMessageAsync(
            message,
            services.GetRequiredService<IMessageContextProvider>().CreateContext(),
            CancellationToken.None);
}
