using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Audit;

namespace NEvo.Iam.Tests;

/// <summary>T7: rejected configurations 3–7 fail startup with <see cref="IamPersistenceConfigurationException"/> naming the cause.</summary>
public sealed class StartupValidationTests
{
    private static async Task<IamPersistenceConfigurationException> Rejected(Action<IamTestHost> arrange, Action<IamBuilder>? iam = null, bool useDbContext = true)
    {
        await using var host = new IamTestHost();
        host.WithMessaging().WithIam(iam, useDbContext);
        arrange(host);
        var provider = host.Services.BuildServiceProvider();
        try
        {
            var act = () => provider.GetRequiredService<Microsoft.Extensions.Options.IStartupValidator>().Validate();
            return act.Should().Throw<IamPersistenceConfigurationException>().Which;
        }
        finally
        {
            await provider.DisposeAsync();
        }
    }

    [Fact]
    public async Task ValidCompositionStarts()
    {
        await using var host = new IamTestHost();
        host.WithMessaging().WithIam().Build();
        host.Invoking(h => h.ValidateOnStart()).Should().NotThrow();
    }

    [Fact]
    public async Task Row3_MissingIamDbContext()
        => (await Rejected(_ => { }, useDbContext: false)).Message.Should().Contain("[3]").And.Contain("UseDbContext");

    [Fact]
    public async Task Row3_IamDbContextRegisteredTwice()
        => (await Rejected(h => h.Services.AddScoped(sp => new IamDbContext(sp.GetRequiredService<DbContextOptions<IamDbContext>>()))))
            .Message.Should().Contain("[3]").And.Contain("registered 2 times");

    [Fact]
    public async Task Row3_IamDbContextNotScoped()
        => (await Rejected(h => h.Services.Replace(ServiceDescriptor.Transient(sp => new IamDbContext(sp.GetRequiredService<DbContextOptions<IamDbContext>>())))))
            .Message.Should().Contain("[3]").And.Contain("Transient");

    [Fact]
    public async Task Row3_IamDbContextNotEnlisted()
        => (await Rejected(h => h.Services.Replace(ServiceDescriptor.Scoped(sp => new IamDbContext(sp.GetRequiredService<DbContextOptions<IamDbContext>>())))))
            .Message.Should().Contain("[3]").And.Contain("not enlisted");

    [Fact]
    public async Task Row4_AnotherDbContextUnderTheIamStore()
        => (await Rejected(h => h.Services.AddEntityFrameworkTransactions(b => b.AddDbContext<OtherDbContext>(IamPersistence.StoreKey))))
            .Message.Should().Contain("[4]").And.Contain(nameof(OtherDbContext));

    [Fact]
    public async Task Row4_SharedConnectionFactoryUnderTheIamStore()
        => (await Rejected(h => h.Services.AddEntityFrameworkSharedConnection(_ => new SqliteConnection(h.ConnectionString), IamPersistence.StoreKey)))
            .Message.Should().Contain("[4]").And.Contain("shared-connection");

    [Fact]
    public async Task Row4_IamHandlerOnAnotherStoreKey()
        => (await Rejected(_ => { }, iam => iam.AddOperationHandler<ForeignWorkHandler>()))
            .Message.Should().Contain("[4]").And.Contain(nameof(ForeignWorkHandler)).And.Contain("business");

    [Fact]
    public async Task Row5_ReplacedAuditLog()
        => (await Rejected(h => h.Services.Replace(ServiceDescriptor.Scoped<IAuditLog, CustomAuditLog>())))
            .Message.Should().Contain("[5]").And.Contain(nameof(IAuditLog));

    [Fact]
    public async Task Row5_DecoratedAuditedExecutor()
        => (await Rejected(h =>
            {
                var inner = h.Services.Last(d => d.ServiceType == typeof(IAuditedExecutor));
                h.Services.Replace(ServiceDescriptor.Scoped<IAuditedExecutor>(sp =>
                    new DecoratingExecutor((IAuditedExecutor)inner.ImplementationFactory!(sp))));
            }))
            .Message.Should().Contain("[5]").And.Contain(nameof(IAuditedExecutor));

    [Fact]
    public async Task Row5_AuditLogRegisteredByTheHostBeforeAddNevoIam()
    {
        await using var host = new IamTestHost();
        host.WithMessaging();
        host.Services.AddScoped<IAuditLog, CustomAuditLog>();
        host.WithIam();
        var provider = host.Services.BuildServiceProvider();
        await using var _ = provider;
        var act = () => provider.GetRequiredService<Microsoft.Extensions.Options.IStartupValidator>().Validate();
        act.Should().Throw<IamPersistenceConfigurationException>().Which.Message.Should().Contain("[5]").And.Contain(nameof(IAuditLog));
    }

    [Fact]
    public async Task Row5_ExecutorRegisteredByTheHostBeforeAddNevoIam()
    {
        await using var host = new IamTestHost();
        host.WithMessaging();
        host.Services.AddScoped<IAuditedExecutor>(_ => new DecoratingExecutor(null!));
        host.WithIam();
        var provider = host.Services.BuildServiceProvider();
        await using var _ = provider;
        var act = () => provider.GetRequiredService<Microsoft.Extensions.Options.IStartupValidator>().Validate();
        act.Should().Throw<IamPersistenceConfigurationException>().Which.Message.Should().Contain("[5]").And.Contain(nameof(IAuditedExecutor));
    }

    [Fact]
    public async Task Row7_OptionsConfigurationRegisteredBeforeUseDbContext()
    {
        await using var host = new IamTestHost();
        host.WithMessaging();
        host.Services.ConfigureDbContext<IamDbContext>(o => o.UseSqlite("Data Source=other.db"));
        host.WithIam();
        var provider = host.Services.BuildServiceProvider();
        await using var _ = provider;
        var act = () => provider.GetRequiredService<Microsoft.Extensions.Options.IStartupValidator>().Validate();
        act.Should().Throw<IamPersistenceConfigurationException>().Which.Message.Should().Contain("[7]");
    }

    [Fact]
    public async Task Row7_OptionsConfigurationRegisteredAfterUseDbContext()
        => (await Rejected(h => h.Services.ConfigureDbContext<IamDbContext>(o => o.UseSqlite("Data Source=other.db")))).Message.Should().Contain("[7]");

    [Fact]
    public async Task Row7_InstalledOptionsConfigurationRemoved()
        => (await Rejected(h => h.Services.Remove(h.Services.Last(d => d.ServiceType == typeof(Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsConfiguration<IamDbContext>)))))
            .Message.Should().Contain("[7]").And.Contain("removed");

    [Fact]
    public async Task Row6_NonRelationalOrUnconfiguredPersistence()
    {
        await using var host = new IamTestHost();
        host.WithMessaging();
        host.Services.AddSingleton<IIamModelContributor, TestModelContributor>();
        host.Services.AddNevoIam(IamTestHost.Configuration(), iam => iam.UseDbContext(_ => { }));
        await using var provider = host.Services.BuildServiceProvider();

        var act = () => provider.GetRequiredService<Microsoft.Extensions.Options.IStartupValidator>().Validate();
        act.Should().Throw<IamPersistenceConfigurationException>().Which.Message.Should().Contain("[6]").And.Contain("relational");
    }

    [Fact]
    public async Task Row7_UseDbContextCalledTwice()
        => (await Rejected(_ => { }, iam => iam.UseDbContext(o => o.UseSqlite("Data Source=other.db"))))
            .Message.Should().Contain("[7]").And.Contain("2 times");

    [Fact]
    public async Task Row7_OptionsReplacedAfterUseDbContext()
        => (await Rejected(h => h.Services.AddDbContext<IamDbContext>(o => o.UseSqlite("Data Source=other.db"))))
            .Message.Should().Contain("[7]");

    [Fact]
    public async Task Row7_OptionsDescriptorReplaced()
        => (await Rejected(h => h.Services.Replace(ServiceDescriptor.Singleton(new DbContextOptionsBuilder<IamDbContext>().UseSqlite("Data Source=other.db").Options))))
            .Message.Should().Contain("[7]").And.Contain("options");

    private sealed class OtherDbContext(DbContextOptions<OtherDbContext> options) : DbContext(options);

    private sealed class CustomAuditLog : IAuditLog
    {
        public LanguageExt.Option<AuditOperationInfo> Current => LanguageExt.Option<AuditOperationInfo>.None;

        public void Record(AuditEvent auditEvent)
        {
        }
    }

    private sealed class DecoratingExecutor(IAuditedExecutor inner) : IAuditedExecutor
    {
        public Task<LanguageExt.Either<Exception, T>> ExecuteAsync<T>(string operation, Func<CancellationToken, Task<LanguageExt.Either<Exception, T>>> work, CancellationToken cancellationToken = default)
            => inner.ExecuteAsync(operation, work, cancellationToken);

        public Task<LanguageExt.Either<Exception, T>> ExecuteAsync<T>(string operation, NEvo.Transactions.TransactionPolicy policy, Func<CancellationToken, Task<LanguageExt.Either<Exception, T>>> work, CancellationToken cancellationToken = default)
            => inner.ExecuteAsync(operation, policy, work, cancellationToken);

        public Task<LanguageExt.Either<Exception, T>> ExecuteAsync<TService, T>(string operation, Func<TService, CancellationToken, Task<LanguageExt.Either<Exception, T>>> work, CancellationToken cancellationToken = default)
            where TService : notnull
            => inner.ExecuteAsync(operation, work, cancellationToken);

        public Task<LanguageExt.Either<Exception, T>> ExecuteAsync<TService, T>(string operation, NEvo.Transactions.TransactionPolicy policy, Func<TService, CancellationToken, Task<LanguageExt.Either<Exception, T>>> work, CancellationToken cancellationToken = default)
            where TService : notnull
            => inner.ExecuteAsync(operation, policy, work, cancellationToken);
    }
}
