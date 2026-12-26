using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Design;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Sqlite.Design.Internal;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Iam.Management;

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
        // EF's default migrations assembly is the context's (NEvo.Iam); the host's migrations live in the host.
        services.AddNevoIam(IamTestHost.Configuration(), iam => iam.UseDbContext(o => o.UseSqlite(
            "Data Source=design-time.db",
            sqlite => sqlite.MigrationsAssembly(typeof(IamDesignTimeFactory).Assembly.GetName().Name)).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning))));
        return services.BuildServiceProvider().GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();
    }
}

public sealed class IamMigrationTests
{
    [Fact]
    public void AHostCanScaffoldAMigrationForTheContextFromADesignTimeFactory()
    {
        using var db = new IamDesignTimeFactory().CreateDbContext([]);
        // `dotnet ef` rejects a target other than this assembly, and the runtime migrator discovers migrations only in it.
        db.GetService<IMigrationsAssembly>().Assembly.Should().BeSameAs(typeof(IamDesignTimeFactory).Assembly);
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

    /// <summary>A host that generated its migrations before the role revision (architecture §7d): its next one adds the column.</summary>
    [Fact]
    public void TheNextMigrationOfAHostAddsTheRoleRevisionWithDefaultZero()
    {
        using var current = new IamDesignTimeFactory().CreateDbContext([]);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddNevoIam(IamTestHost.Configuration(), iam => iam.UseDbContext(o => o.UseSqlite("Data Source=design-time.db").ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning))));
        services.AddSingleton<IIamModelContributor, WithoutRoleRevision>();
        using var provider = services.BuildServiceProvider();
        using var previous = provider.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();

        var operations = current.GetService<IMigrationsModelDiffer>().GetDifferences(
            previous.GetService<IDesignTimeModel>().Model.GetRelationalModel(),
            current.GetService<IDesignTimeModel>().Model.GetRelationalModel());

        var column = operations.Should().ContainSingle().Which.Should().BeOfType<AddColumnOperation>().Subject;
        column.Table.Should().Be("IamRoles");
        column.Name.Should().Be("Revision");
        column.ClrType.Should().Be(typeof(long));
        column.IsNullable.Should().BeFalse();
        column.DefaultValue.Should().Be(0L);
    }

    private sealed class WithoutRoleRevision : IIamModelContributor
    {
        public void Configure(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleEntity>().Ignore(r => r.Revision);
    }
}
