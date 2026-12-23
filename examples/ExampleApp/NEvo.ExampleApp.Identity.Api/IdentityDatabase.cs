using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using NEvo.Iam;

namespace NEvo.ExampleApp.Identity.Api;

/// <summary>The provider of the identity host's database, shared by the running host and <c>dotnet ef</c>.</summary>
internal static class IdentityDatabase
{
    // The migrations live in this assembly, not in the one of IamDbContext.
    public static void Configure(DbContextOptionsBuilder options, string? connectionString)
        => options.UseSqlServer(connectionString, sql => sql.MigrationsAssembly(typeof(IdentityDatabase).Assembly.GetName().Name));
}

/// <summary>Builds the model with the same modules as the host, for <c>dotnet ef migrations add</c>.</summary>
internal sealed class IdentityDesignTimeFactory : IDesignTimeDbContextFactory<IamDbContext>
{
    public IamDbContext CreateDbContext(string[] args)
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddNevoIam(configuration, iam => iam.UseDbContext(
            options => Configure(options)));
        services.AddNevoIamIdentity(configuration);
        return services.BuildServiceProvider().GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();

        static void Configure(DbContextOptionsBuilder options)
            => IdentityDatabase.Configure(options, "Server=(localdb)\\MSSQLLocalDB;Database=NEvoExampleIdentity;Integrated Security=true");
    }
}
