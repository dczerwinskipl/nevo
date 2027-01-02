using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Messaging.Publishing.External;
using NEvo.Messaging.Transporting;
using NEvo.Messaging.Web;

namespace NEvo.Messaging.Ddd.Tests;

/// <summary>AC6: the seven places where the pipeline treats the message that carries a domain event differently.</summary>
public class InProcessMessageTests
{
    private static readonly MessageEnvelopeMapper Mapper = new(new DefaultMessageSerializer(new DefaultMessageTypeMapper()));

    [Fact]
    public async Task Dispatch_HostDefaultIsParallel_RunsTheHandlersOneAfterAnother()
    {
        // Arrange
        await using var host = new TestHost(s => s.Events = o => o.DefaultExecutionMode = EventExecutionMode.Parallel);
        host.Script.Handle = async (name, _, _, _) =>
        {
            await Task.Delay(20);
            host.Script.Calls.Add($"{name}:end");
            return Unit.Default;
        };

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1)));

        // Assert
        result.IsRight.Should().BeTrue();
        host.Script.Calls.Take(4).Should().Equal("first:Moved1", "first:end", "second:Moved1", "second:end");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Dispatch_FirstHandlerFails_StopsWithAndWithoutTransaction(bool transactional)
    {
        // Arrange
        var error = new InvalidOperationException("no");
        await using var host = new TestHost(s =>
        {
            s.Transactional = transactional;
            s.Options = o =>
            {
                o.RequireTransaction = false;
                o.RequireUndispatchedEventCheck = false;
            };
        });
        host.Script.Handle = (_, _, _, _) => Script.Fail(error);

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1)), transaction: transactional);

        // Assert
        result.Error().Should().BeSameAs(error);
        host.Script.Calls.Should().Equal("first:Moved1");
    }

    [Theory]
    [InlineData(TransactionPropagation.Suppress)]
    [InlineData(TransactionPropagation.RequiresNew)]
    [InlineData(TransactionPropagation.Supports)]
    public async Task Dispatch_HostDefaultForEventsDiffers_JoinsTheTransactionOfTheCommand(TransactionPropagation propagation)
    {
        // Arrange
        await using var host = new TestHost(s => s.Messaging = o => o.DefaultSequentialEventPropagation = propagation);
        var seen = new List<Guid?>();
        host.Script.Handle = (_, _, services, _) =>
        {
            seen.Add(services.GetRequiredService<ITransactionContext>().CurrentTransaction?.TransactionId);
            return Script.Ok();
        };

        // Act
        var result = await host.Command((services, token) =>
            services.Dispatcher().DispatchAsync<OtherAggregate>([new Moved(1)], token));

        // Assert
        result.IsRight.Should().BeTrue();
        var opened = host.Transactions.Opened.Should().ContainSingle().Subject;
        seen.Should().Equal(opened.TransactionId, opened.TransactionId);
    }

    [Fact]
    public async Task Dispatch_WithoutActiveTransaction_OpensOneWhenTheHostHasTransactions()
    {
        // Arrange
        await using var host = new TestHost(s =>
        {
            s.Messaging = o => o.DefaultSequentialEventPropagation = TransactionPropagation.Suppress;
            s.Options = o =>
            {
                o.RequireTransaction = false;
                o.RequireUndispatchedEventCheck = false;
            };
        });
        var active = false;
        host.Script.Handle = (_, _, services, _) =>
        {
            active = services.GetRequiredService<ITransactionContext>().IsActive;
            return Script.Ok();
        };

        // Act
        var result = await host.Command(
            (services, token) => services.Dispatcher().DispatchAsync(new Room().With(new Cancelled(1)), token),
            transaction: false);

        // Assert
        result.IsRight.Should().BeTrue();
        active.Should().BeTrue();
    }

    [Fact]
    public async Task Dispatch_HostWithInboxAtBothLevels_NeverAsksItAboutADomainEvent()
    {
        // Arrange
        var asked = new List<IMessage>();
        var inbox = new Mock<IMessageInbox>();
        inbox.Setup(i => i.IsAlreadyProcessedAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .Callback((IMessage message, IMessageContext _, CancellationToken _) => asked.Add(message))
            .ReturnsAsync(Either<Exception, bool>.Right(false));
        inbox.Setup(i => i.IsAlreadyProcessedAsync(It.IsAny<IMessageHandler>(), It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .Callback((IMessageHandler _, IMessage message, IMessageContext _, CancellationToken _) => asked.Add(message))
            .ReturnsAsync(Either<Exception, bool>.Right(false));
        inbox.Setup(i => i.RegisterProcessedAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Right(Unit.Default));
        inbox.Setup(i => i.RegisterProcessedAsync(It.IsAny<IMessageHandler>(), It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, Unit>.Right(Unit.Default));
        await using var host = new TestHost(s => s.Services = services =>
        {
            services.AddSingleton(inbox.Object);
            services.AddInbox(o => o.EnableHandlerLevel = true);
        });

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1)));

        // Assert
        result.IsRight.Should().BeTrue();
        host.Script.Calls.Should().Contain("second:Moved1");
        asked.Should().Contain(message => message is Announced);
        asked.Should().OnlyContain(message => message is Act || message is Announced);
    }

    [Fact]
    public async Task Dispatch_DomainEventWithHandler_GivesTheHandlerTheRaisedEvent()
    {
        // Arrange
        await using var host = new TestHost();
        var raised = new Moved(1);

        // Act
        await host.Dispatch(new Room().With(raised));

        // Assert
        host.Script.Received.Should().HaveCount(2).And.OnlyContain(received => ReferenceEquals(received, raised));
    }

    [Fact]
    public void EnvelopeMapper_DomainEventMessage_RefusesToSerialize()
    {
        // Arrange
        var envelope = new MessageEnvelope(new DomainEventMessage<Moved>(new Moved(1)), []);

        // Act
        var result = Mapper.ToMessageEnvelopeDTO(envelope);

        // Assert
        result.Match(Right: _ => null!, Left: error => error).Message.Should().Contain(typeof(Moved).FullName!);
    }

    [Fact]
    public void EnvelopeMapper_DomainEventMessageFromOutside_RefusesToDeserialize()
    {
        // Arrange
        var dto = Forged();

        // Act
        var result = Mapper.ToMessageEnvelope(dto);

        // Assert
        result.IsLeft.Should().BeTrue();
    }

    [Fact]
    public async Task DispatchEndpoint_DomainEventMessage_AnswersServerErrorWithoutRunningHandlers()
    {
        // Arrange
        var script = new Script();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        new Setup().Apply(builder.Services, script, new Transactions());
        await using var app = builder.Build();
        app.MapMessagesEndpoints();
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        // Act
        var response = await http.PostAsJsonAsync("/internal/messages/dispatch", Forged());

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        script.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task OutboxPublishStrategy_DomainEventMessage_StoresNothing()
    {
        // Arrange
        var outbox = new Mock<IMessageOutbox>(MockBehavior.Strict);
        var strategy = new OutboxMessagePublishStrategy(outbox.Object, Mapper);
        var context = new MessageContext(new Dictionary<string, string>(), new ServiceCollection().BuildServiceProvider());

        // Act
        var result = await strategy.PublishAsync(new DomainEventMessage<Moved>(new Moved(1)), context, CancellationToken.None);

        // Assert
        result.IsLeft.Should().BeTrue();
        outbox.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RestDispatchStrategy_DomainEventMessage_SendsNothing()
    {
        // Arrange
        var clients = new Mock<IRestMessageClientFactory>(MockBehavior.Strict);
        var strategy = new RestExternalMessageDispatchStrategy(clients.Object, Mapper);
        var context = new MessageContext(new Dictionary<string, string>(), new ServiceCollection().BuildServiceProvider());

        // Act
        var result = await strategy.DispatchAsync(new DomainEventMessage<Moved>(new Moved(1)), context, CancellationToken.None);

        // Assert
        result.IsLeft.Should().BeTrue();
        clients.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Dispatch_HostSendsEventsToAnotherHost_KeepsTheDomainEventHere()
    {
        // Arrange
        var sent = new List<IMessage>();
        var external = new Mock<IExternalMessagePublishStrategy>();
        external.Setup(s => s.PublishAsync(It.IsAny<IMessage>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .Callback((IMessage message, IMessageContext _, CancellationToken _) => sent.Add(message))
            .ReturnsAsync(Either<Exception, Unit>.Right(Unit.Default));
        await using var host = new TestHost(s => s.Services = services => services.AddSingleton(external.Object));

        // Act
        await host.Dispatch(new Room().With(new Moved(1)));

        // Assert
        host.Script.Calls.Should().Equal("first:Moved1", "second:Moved1");
        sent.Should().ContainSingle().Which.Should().BeOfType<Announced>();
    }

    [Fact]
    public async Task Dispatch_Telemetry_NamesTheDomainEventType()
    {
        // Arrange
        var names = new ConcurrentQueue<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == Telemetry.MessageProcessing,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => names.Enqueue($"{activity.DisplayName}|{activity.GetTagItem("message") ?? activity.GetTagItem("handler")}"),
        };
        ActivitySource.AddActivityListener(listener);
        await using var host = new TestHost();

        // Act
        await host.Dispatch(new Room().With(new Moved(1)));

        // Assert
        names.Should().Contain($"Processing message: {typeof(Moved).FullName}|{typeof(Moved).FullName}");
        names.Should().NotContain(name => name.Contains("DomainEventMessage"));
    }

    private static MessageEnvelopeDto Forged()
    {
        var serializer = new DefaultMessageSerializer(new DefaultMessageTypeMapper());
        var (payload, messageType) = serializer.Serialize(new DomainEventMessage<Moved>(new Moved(1)))
            .Match(Right: value => value, Left: error => throw error);
        return new MessageEnvelopeDto(Guid.NewGuid(), messageType, payload, []);
    }
}
