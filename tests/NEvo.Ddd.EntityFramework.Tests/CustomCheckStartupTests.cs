using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using NEvo.Messaging.Ddd;
using NEvo.Transactions.Extensibility;

namespace NEvo.Ddd.EntityFramework.Tests;

/// <summary>D37, D40: a custom check covers its own store only, so a context with aggregates still needs its check.</summary>
public class CustomCheckStartupTests
{
    private sealed class OwnStoreCheck : ITransactionValidator
    {
        public Task<Either<Exception, Unit>> ValidateAsync(ITransactionBoundary transaction, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }

    private static void Rooms(IServiceCollection services)
    {
        services.AddEntityFrameworkSharedConnection(_ => new SqliteConnection("Data Source=:memory:"));
        services.AddTransactionalDbContext<RoomsDb>((_, connection, options) => options.UseSqlite(connection));
    }

    private static void DomainEventsWithOwnCheck(IServiceCollection services)
    {
        services.AddMessages();
        services.AddDomainEvents();
        services.AddCustomDomainEventCheck<OwnStoreCheck>();
    }

    private static async Task Start(Action<IServiceCollection> configure)
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        var services = builder.Services;
        services.AddLogging();
        DomainEventsWithOwnCheck(services);
        configure(services);
        using var host = builder.Build();
        host.Services.GetRequiredService<Microsoft.Extensions.Options.IStartupValidator>().Validate();
        await host.StopAsync();
    }

    private static async Task<Either<Exception, Unit>> DispatchWithoutGenericHost(Action<IServiceCollection> configure)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        DomainEventsWithOwnCheck(services);
        services.AddDomainEvents(o => o.RequireTransaction = false);
        configure(services);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.Dispatcher().DispatchAsync(new Room(RoomId.New(), "new"), CancellationToken.None);
    }

    [Fact]
    public async Task Start_CustomCheckNextToAnUncheckedContext_NamesTheContextAndItsAggregate()
    {
        // Arrange
        var start = () => Start(Rooms);

        // Act
        var failure = await start.Should().ThrowExactlyAsync<DomainEventConfigurationException>();

        // Assert
        failure.Which.Message.Should().ContainAll(
            nameof(RoomsDb), typeof(Room).FullName, "AddDomainEventCheck<RoomsDb>()");
    }

    [Fact]
    public async Task Dispatch_CustomCheckNextToAnUncheckedContextWithoutGenericHost_ReturnsTheError()
    {
        // Arrange
        var dispatch = () => DispatchWithoutGenericHost(Rooms);

        // Act
        var result = await dispatch();

        // Assert
        result.Error().Should().BeOfType<DomainEventConfigurationException>()
            .Which.Message.Should().ContainAll(nameof(RoomsDb), typeof(Room).FullName);
    }

    [Fact]
    public async Task Start_CustomCheckAndTheCheckOfTheContext_Succeeds()
    {
        // Arrange
        var start = () => Start(services =>
        {
            Rooms(services);
            services.AddDomainEventCheck<RoomsDb>();
        });

        // Act & Assert
        await start.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Dispatch_CustomCheckAndTheCheckOfTheContextWithoutGenericHost_Succeeds()
    {
        // Arrange
        var dispatch = () => DispatchWithoutGenericHost(services =>
        {
            Rooms(services);
            services.AddDomainEventCheck<RoomsDb>();
        });

        // Act
        var result = await dispatch();

        // Assert
        result.Error().Should().BeNull();
    }

    [Fact]
    public async Task Start_CustomCheckWithoutATransactionalContext_Succeeds()
    {
        // Arrange
        var start = () => Start(_ => { });

        // Act & Assert
        await start.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Start_ContextInTransactionsThatIsNoService_Succeeds()
    {
        // Arrange
        var start = () => Start(services => services.AddEntityFrameworkTransactions<RoomsDb>());

        // Act & Assert
        await start.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Start_CheckIsNotRequired_SucceedsWithAnUncheckedContext()
    {
        // Arrange
        var start = () => Start(services =>
        {
            Rooms(services);
            services.AddDomainEvents(o => o.RequireUndispatchedEventCheck = false);
        });

        // Act & Assert
        await start.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Start_AnotherContextHasTheCheck_ReportsTheUncheckedOne()
    {
        // Arrange
        var start = () => Start(services =>
        {
            Rooms(services);
            services.AddTransactionalDbContext<LedgerDb>((_, connection, options) => options.UseSqlite(connection));
            services.AddDomainEventCheck<LedgerDb>();
        });

        // Act
        var failure = await start.Should().ThrowExactlyAsync<DomainEventConfigurationException>();

        // Assert
        failure.Which.Message.Should().Contain(nameof(RoomsDb)).And.NotContain(nameof(LedgerDb));
    }
}
