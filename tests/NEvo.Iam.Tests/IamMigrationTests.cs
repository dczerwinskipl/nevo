using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations.Design;
using Microsoft.EntityFrameworkCore.Sqlite.Design.Internal;
using Microsoft.Extensions.DependencyInjection;

namespace NEvo.Iam.Tests;

/// <summary>
/// The design-time factory a host supplies for <c>dotnet ef migrations add</c>: it composes <c>AddNevoIam</c> with the host's
/// provider, so the model has the registered contributors.
/// </summary>
internal sealed class IamDesignTimeFactory : IDesignTimeDbContextFactory<IamDbContext>
{
    public IamDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddNevoIam(IamTestHost.Configuration(), iam => iam.UseDbContext(o => o.UseSqlite("Data Source=design-time.db")));
        return services.BuildServiceProvider().GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();
    }
}

public sealed class IamMigrationTests
{
    [Fact]
    public void AHostCanScaffoldAMigrationForTheContextFromADesignTimeFactory()
    {
        using var db = new IamDesignTimeFactory().CreateDbContext([]);
        var services = new ServiceCollection();
        services.AddEntityFrameworkDesignTimeServices();
        services.AddDbContextDesignTimeServices(db);
#pragma warning disable EF1001 // the provider's design-time services, as `dotnet ef` loads them
        new SqliteDesignTimeServices().ConfigureDesignTimeServices(services);
#pragma warning restore EF1001
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var migration = scope.ServiceProvider.GetRequiredService<IMigrationsScaffolder>()
            .ScaffoldMigration("InitialIam", "Host.Migrations");

        foreach (var table in new[]
                 {
                     "CatalogPermissions", "IamRoles", "IamRolePermissions", "RoleTemplateProposals", "RoleAssignments",
                     "DirectGrants", "BootstrapRuns", "audit_records"
                 })
        {
            migration.MigrationCode.Should().Contain($"name: \"{table}\"");
        }

        migration.SnapshotCode.Should().Contain("HasDefaultSchema(\"iam\")");
    }
}
