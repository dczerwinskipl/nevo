using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using NEvo.Messaging.Ddd;
using NEvo.Transactions.Extensibility;

namespace NEvo.Ddd.EntityFramework.Tests;

/// <summary>D37: a custom check covers its own store only.</summary>
public class CustomCheckStartupTests
{
    private sealed class OwnStoreCheck : ITransactionValidator
    {
        public Task<Either<Exception, Unit>> ValidateAsync(ITransactionBoundary transaction, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }

    private static async Task Start(Action<IServiceCollection> configure)
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        var services = builder.Services;
        services.AddEntityFrameworkSharedConnection(_ => new SqliteConnection("Data Source=:memory:"));
        services.AddTransactionalDbContext<RoomsDb>((_, connection, options) => options.UseSqlite(connection));
        services.AddDomainEvents();
        services.AddCustomDomainEventCheck<OwnStoreCheck>();
        configure(services);
        using var host = builder.Build();
        host.Services.GetRequiredService<Microsoft.Extensions.Options.IStartupValidator>().Validate();
        await host.StopAsync();
    }

    [Fact]
    public async Task Start_CustomCheckNextToAnUncheckedContext_Succeeds()
    {
        // Arrange
        var start = () => Start(_ => { });

        // Act & Assert
        await start.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Start_AnotherContextHasTheCheck_ReportsTheUncheckedOne()
    {
        // Arrange
        var start = () => Start(services =>
        {
            services.AddTransactionalDbContext<LedgerDb>((_, connection, options) => options.UseSqlite(connection));
            services.AddDomainEventCheck<LedgerDb>();
        });

        // Act
        var failure = await start.Should().ThrowExactlyAsync<DomainEventConfigurationException>();

        // Assert
        failure.Which.Message.Should().Contain(nameof(RoomsDb));
    }
}
