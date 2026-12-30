using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using NEvo.Transactions.Extensibility;

namespace NEvo.Ddd.EntityFramework.Tests;

/// <summary>D29, F20: the set-ups in which a domain event would go unseen stop the start.</summary>
public class StartupValidationTests
{
    private static async Task Start(Action<IServiceCollection> configure)
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Services.AddEntityFrameworkSharedConnection(_ => new SqliteConnection("Data Source=:memory:"));
        configure(builder.Services);
        using var host = builder.Build();
        await host.StartAsync();
        await host.StopAsync();
    }

    private static void Rooms(IServiceCollection services)
        => services.AddTransactionalDbContext<RoomsDb>((_, connection, options) => options.UseSqlite(connection));

    private static void Ledgers(IServiceCollection services)
        => services.AddTransactionalDbContext<LedgerDb>((_, connection, options) => options.UseSqlite(connection));

    [Fact]
    public async Task Start_ContextWithAggregatesHasNoCheck_Fails()
    {
        // Arrange
        var start = () => Start(services =>
        {
            Rooms(services);
            Ledgers(services);
            services.AddDomainEventCheck<RoomsDb>();
        });

        // Act
        var failure = await start.Should().ThrowExactlyAsync<DomainEventConfigurationException>();

        // Assert
        failure.Which.Message.Should().Contain(nameof(LedgerDb)).And.Contain(typeof(Ledger).FullName)
            .And.NotContain(nameof(RoomsDb));
    }

    [Fact]
    public async Task Start_CheckedContextIsInNoTransaction_Fails()
    {
        // Arrange
        var start = () => Start(services =>
        {
            Rooms(services);
            services.AddDbContext<LedgerDb>(o => o.UseSqlite("Data Source=:memory:"));
            services.AddDomainEventCheck<RoomsDb>();
            services.AddDomainEventCheck<LedgerDb>();
        });

        // Act
        var failure = await start.Should().ThrowExactlyAsync<DomainEventConfigurationException>();

        // Assert
        failure.Which.Message.Should().Contain(nameof(LedgerDb)).And.Contain("AddTransactionalDbContext");
    }

    [Fact]
    public async Task Start_BothMistakes_ReportsThemAtOnce()
    {
        // Arrange
        var start = () => Start(services =>
        {
            Rooms(services);
            services.AddDomainEventCheck<LedgerDb>();
        });

        // Act
        var failure = await start.Should().ThrowExactlyAsync<DomainEventConfigurationException>();

        // Assert
        failure.Which.Message.Should().Contain(nameof(LedgerDb)).And.Contain(nameof(RoomsDb));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Start_EveryContextWithAggregatesHasTheCheck_Succeeds(bool checkFirst)
    {
        // Arrange
        var start = () => Start(services =>
        {
            void Check() => services.AddDomainEventCheck<RoomsDb>();
            if (checkFirst)
            {
                Check();
            }

            Rooms(services);
            Check();
        });

        // Act & Assert
        await start.Should().NotThrowAsync();
    }

    [Fact]
    public void AddDomainEventCheck_CalledTwice_RegistersOnce()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddDomainEventCheck<RoomsDb>();
        var registered = services.Count;

        // Act
        services.AddDomainEventCheck<RoomsDb>();

        // Assert
        services.Should().HaveCount(registered);
        services.Where(d => d.ServiceType == typeof(ITransactionValidator)).Should().ContainSingle();
    }
}
