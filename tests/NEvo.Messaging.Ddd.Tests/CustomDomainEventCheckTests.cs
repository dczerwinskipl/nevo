using Microsoft.Extensions.Hosting;

namespace NEvo.Messaging.Ddd.Tests;

/// <summary>AC7: a store without EF Core brings its own check. Everything here uses public types only.</summary>
public class CustomDomainEventCheckTests
{
    /// <summary>What a repository of its own store remembers: the aggregates it saved in the transaction of its scope.</summary>
    public sealed class Store
    {
        public List<IDomainEventSource> Saved { get; } = [];
    }

    public sealed class StoreCheck(Store store) : ITransactionValidator
    {
        public Task<Either<Exception, Unit>> ValidateAsync(ITransactionBoundary transaction, CancellationToken cancellationToken)
            => store.Saved.Any(aggregate => aggregate.DomainEvents.Count > 0)
                ? Script.Fail(new UndispatchedDomainEventsException("A saved aggregate has domain events."))
                : Script.Ok();

        public void Abandon(ITransactionBoundary transaction)
        {
            foreach (var aggregate in store.Saved)
            {
                aggregate.TakeDomainEvents();
            }

            store.Saved.Clear();
        }
    }

    private static void WithOwnCheck(Setup setup)
    {
        setup.Options = null;
        setup.Services = services => services.AddScoped<Store>().AddCustomDomainEventCheck<StoreCheck>();
    }

    private static Task<Either<Exception, Unit>> Save(IServiceProvider services, Room room)
    {
        services.GetRequiredService<Store>().Saved.Add(room);
        return Script.Ok();
    }

    [Fact]
    public async Task Start_OnlyACustomCheck_Succeeds()
    {
        // Arrange
        var setup = new Setup();
        WithOwnCheck(setup);
        var builder = Host.CreateApplicationBuilder();
        setup.Apply(builder.Services, new Script(), new Transactions());
        using var host = builder.Build();

        // Act
        var start = () => host.StartAsync();

        // Assert
        await start.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Command_ForgottenEvent_FailsAndRollsBack()
    {
        // Arrange
        await using var host = new TestHost(WithOwnCheck);
        var room = new Room().With(new Moved(1));

        // Act
        var result = await host.Command((services, _) => Save(services, room));

        // Assert
        result.Error().Should().BeOfType<UndispatchedDomainEventsException>();
        host.Transactions.Opened.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.RolledBack);
        room.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task Command_DispatchedEvent_Commits()
    {
        // Arrange
        await using var host = new TestHost(WithOwnCheck);
        var room = new Room().With(new Moved(1));

        // Act
        var result = await host.Command(async (services, token) =>
        {
            await Save(services, room);
            return await services.Dispatcher().DispatchAsync(room, token);
        });

        // Assert
        result.IsRight.Should().BeTrue();
        host.Transactions.Opened.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.Committed);
    }

    [Fact]
    public async Task Command_HandlerFails_AbandonsTheWaitingEvents()
    {
        // Arrange
        await using var host = new TestHost(WithOwnCheck);
        var room = new Room().With(new Moved(1));
        var failure = new InvalidOperationException("command failed");

        // Act
        var result = await host.Command(async (services, _) =>
        {
            await Save(services, room);
            return failure;
        });

        // Assert
        result.Error().Should().BeSameAs(failure);
        room.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void AddCustomDomainEventCheck_CalledTwice_RegistersOneScopedValidator()
    {
        // Arrange
        var services = new ServiceCollection().AddCustomDomainEventCheck<StoreCheck>();
        var registered = services.Count;

        // Act
        services.AddCustomDomainEventCheck<StoreCheck>();

        // Assert
        services.Should().HaveCount(registered);
        services.Should().ContainSingle(d => d.ServiceType == typeof(ITransactionValidator))
            .Which.Lifetime.Should().Be(ServiceLifetime.Scoped);
    }

    [Fact]
    public async Task Dispatch_NoCheck_NamesBothWaysToRegisterOne()
    {
        // Arrange
        await using var host = new TestHost(setup => setup.Options = null);

        // Act
        var result = await host.Dispatch(new Room().With(new Moved(1)));

        // Assert
        result.Error().Message.Should().ContainAll("AddDomainEventCheck<TDbContext>()", "AddCustomDomainEventCheck<TValidator>()");
    }
}
