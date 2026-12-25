using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using NEvo.Iam;

namespace NEvo.Booking.Monolith.Iam;

/// <summary>
/// The database of embedded IAM: a SQLite file of its own, while the modules share a SQL Server database. The host chooses the
/// provider and owns the migrations (<c>Migrations/Iam</c>); no module knows <see cref="IamDbContext"/>.
/// </summary>
public sealed class IamDatabase(IConfiguration configuration)
{
    public const string ConnectionName = "BookingIam";

    /// <summary>
    /// More options of the context, which the tests add. NEvo.Iam takes them only from the registration, so they cannot be added
    /// later as those of the modules are.
    /// </summary>
    public Action<DbContextOptionsBuilder>? Additionally { get; set; }

    public void Configure(DbContextOptionsBuilder options)
    {
        Configure(options, configuration.GetConnectionString(ConnectionName));
        Additionally?.Invoke(options);
    }

    internal static void Configure(DbContextOptionsBuilder options, string? connectionString)
        => options.UseSqlite(connectionString, sqlite => sqlite.MigrationsAssembly(typeof(IamDatabase).Assembly.GetName().Name));
}

internal static class IamMigration
{
    /// <summary>
    /// Applies the migrations. The IAM services synchronize the catalog when the host starts, so this must complete before. A
    /// deployment with several instances migrates in a deployment step instead.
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
