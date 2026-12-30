using Microsoft.Extensions.Hosting;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Transactions;

namespace NEvo.Messaging.Ddd.Tests;

/// <summary>AC7, AC14: the set-ups that stop the start, with a Generic Host and without one.</summary>
public class StartupValidationTests
{
    [Transactional(TransactionPropagation.RequiresNew)]
    public sealed class OwnTransactionByAttribute(Script script, IServiceProvider services) : ScriptedHandler<Moved>(script, services, "new");

    public sealed class OwnTransactionByRule(Script script, IServiceProvider services) : ScriptedHandler<Moved>(script, services, "suppressed");

    public sealed class OldFormHandler : IEventHandler<LegacyMoved>
    {
        public Task<Either<Exception, Unit>> HandleAsync(LegacyMoved message, IMessageContext messageContext, CancellationToken cancellationToken)
            => Script.Ok();
    }

    public sealed class AbstractHandler(Script script, IServiceProvider services) : ScriptedHandler<AbstractMoved>(script, services, "abstract");

    public sealed class InterfaceHandler(Script script, IServiceProvider services) : ScriptedHandler<IDomainEvent>(script, services, "any");

    public static TheoryData<string, string> Mistakes => new()
    {
        { "attribute", nameof(OwnTransactionByAttribute) },
        { "rule", nameof(OwnTransactionByRule) },
        { "old form", nameof(OldFormHandler) },
        { "abstract", nameof(AbstractHandler) },
        { "interface", nameof(InterfaceHandler) },
        { "outbox route", "outbox has a route" },
        { "no check", "AddDomainEventCheck" },
    };

    private static void Make(Setup setup, string mistake)
    {
        void Handler(Type type) => setup.Handlers = [.. setup.Handlers, type];
        switch (mistake)
        {
            case "attribute":
                Handler(typeof(OwnTransactionByAttribute));
                break;
            case "rule":
                Handler(typeof(OwnTransactionByRule));
                setup.Messaging += o => o.ForHandler<OwnTransactionByRule>(TransactionPropagation.Suppress);
                break;
            case "old form":
                Handler(typeof(OldFormHandler));
                break;
            case "abstract":
                Handler(typeof(AbstractHandler));
                break;
            case "interface":
                Handler(typeof(InterfaceHandler));
                break;
            case "outbox route":
                setup.Services += services => services.Configure<OutboxDeliveryOptions>(o => o.Route(typeof(Moved), "elsewhere"));
                break;
            case "no check":
                setup.Options = _ => { };
                break;
        }
    }

    [Theory]
    [MemberData(nameof(Mistakes))]
    public async Task Start_GenericHostWithMistake_Throws(string mistake, string message)
    {
        // Arrange
        using var host = GenericHost(setup => Make(setup, mistake));

        // Act
        var start = () => host.StartAsync();

        // Assert
        (await start.Should().ThrowAsync<DomainEventConfigurationException>()).Which.Message.Should().Contain(message);
    }

    [Theory]
    [MemberData(nameof(Mistakes))]
    public async Task Dispatch_WithoutGenericHostWithMistake_ReturnsTheError(string mistake, string message)
    {
        // Arrange
        await using var host = new TestHost(setup => Make(setup, mistake));
        var room = new Room().With(new Moved(1));

        // Act
        var result = await host.Dispatch(room);

        // Assert
        result.Error().Should().BeOfType<DomainEventConfigurationException>().Which.Message.Should().Contain(message);
        host.Script.Calls.Should().BeEmpty();
        room.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public async Task Start_SeveralMistakes_ReportsAllAtOnce()
    {
        // Arrange
        using var host = GenericHost(setup =>
        {
            foreach (var mistake in new[] { "attribute", "rule", "old form", "abstract", "outbox route", "no check" })
            {
                Make(setup, mistake);
            }
        });

        // Act
        var start = () => host.StartAsync();

        // Assert
        var error = (await start.Should().ThrowAsync<DomainEventConfigurationException>()).Which;
        error.Message.Should().ContainAll(
            nameof(OwnTransactionByAttribute), nameof(OwnTransactionByRule), nameof(OldFormHandler), nameof(AbstractHandler),
            "outbox has a route", "AddDomainEventCheck");
    }

    [Fact]
    public async Task Start_CheckIsRegistered_Succeeds()
    {
        // Arrange
        // The marker is internal to NEvo.Ddd and only the package of the check registers it.
        var marker = typeof(IDomainEvent).Assembly.GetType("NEvo.Ddd.IDomainEventCheckMarker", throwOnError: true)!;
        using var host = GenericHost(setup =>
        {
            setup.Options = null;
            setup.Services = services => services.AddSingleton(marker, _ => null!);
        });

        // Act
        var start = () => host.StartAsync();

        // Assert
        await start.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Start_EventSourcingOnly_NeedsNoCheckAndNoTransaction()
    {
        // Arrange
        var script = new Script();
        using var host = GenericHost(setup =>
        {
            setup.DomainEvents = false;
            setup.Transactional = false;
        }, script);
        await host.StartAsync();
        await using var scope = host.Services.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.Dispatcher();

        // Act
        var returned = await dispatcher.DispatchAsync<OtherAggregate>([new Moved(1)], CancellationToken.None);
        var collected = await dispatcher.DispatchAsync(new Room().With(new Moved(2)), CancellationToken.None);

        // Assert
        returned.IsRight.Should().BeTrue();
        collected.IsRight.Should().BeTrue();
        script.Calls.Should().Contain("second:Moved2");
    }

    [Fact]
    public void AddDomainEvents_CalledByTwoModules_ConfiguresTheSameOptions()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddDomainEvents(o => o.RequireTransaction = false);
        services.AddDomainEvents(o => o.RequireUndispatchedEventCheck = false);

        // Assert
        var options = services.Should().ContainSingle(d => d.ServiceType == typeof(DomainEventOptions)).Which
            .ImplementationInstance.Should().BeOfType<DomainEventOptions>().Subject;
        options.RequireTransaction.Should().BeFalse();
        options.RequireUndispatchedEventCheck.Should().BeFalse();
        services.Should().ContainSingle(d => d.ServiceType == typeof(IDomainEventDispatcher));
    }

    private static IHost GenericHost(Action<Setup> configure, Script? script = null)
    {
        var setup = new Setup();
        configure(setup);
        var builder = Host.CreateApplicationBuilder();
        setup.Apply(builder.Services, script ?? new Script(), new Transactions());
        return builder.Build();
    }
}
