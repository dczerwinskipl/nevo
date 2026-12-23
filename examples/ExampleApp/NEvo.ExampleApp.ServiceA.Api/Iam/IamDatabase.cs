using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using NEvo.Iam;

namespace NEvo.ExampleApp.ServiceA.Api.Iam;

/// <summary>
/// The database of embedded IAM: a SQLite file of its own, while the invoices are in SQL Server. The host chooses the provider and owns
/// the migrations (<c>Migrations/Iam</c>); nothing outside this folder and the composition knows <see cref="IamDbContext"/>.
/// </summary>
internal static class IamDatabase
{
    public const string ConnectionName = "ServiceAIam";

    public static void Configure(DbContextOptionsBuilder options, string? connectionString)
        => options.UseSqlite(connectionString, sqlite => sqlite.MigrationsAssembly(typeof(IamDatabase).Assembly.GetName().Name));

    /// <summary>
    /// Applies the migrations. The IAM services synchronize the catalog when the host starts, so this must complete before; a background
    /// migration worker gives no such guarantee. A deployment with several instances migrates in a deployment step instead.
    /// </summary>
    public static async Task MigrateIamAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IamDbContext>().Database.MigrateAsync();
    }
}

/// <summary>For <c>dotnet ef migrations add --context IamDbContext</c>.</summary>
internal sealed class IamDesignTimeFactory : IDesignTimeDbContextFactory<IamDbContext>
{
    public IamDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddNevoIam(new ConfigurationBuilder().Build(), iam => iam.UseDbContext(
            options => IamDatabase.Configure(options, "Data Source=design-time.db")));
        return services.BuildServiceProvider().GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();
    }
}
