using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Transactions;
using NEvo.Audit.EntityFramework;

namespace NEvo.Audit.Independence.Tests;

public sealed class Ledger
{
    public int Id { get; set; }
    public string Text { get; set; } = "";
}

public sealed class LedgerDb(DbContextOptions<LedgerDb> options) : DbContext(options)
{
    public DbSet<Ledger> Entries => Set<Ledger>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyNevoAudit();
}

/// <summary>
/// A13: an application that references only NEvo.Audit and NEvo.Audit.EntityFramework audits direct operations (success record
/// atomic with the change, failure record after the rollback) and never loads a NEvo.Messaging assembly.
/// </summary>
public sealed class AuditWithoutMessagingTests : IAsyncDisposable
{
    private readonly SqliteConnection _keeper = new($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False");
    private readonly ServiceProvider _provider;

    public AuditWithoutMessagingTests()
    {
        _keeper.Open();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<LedgerDb>(o => o.UseSqlite(_keeper.ConnectionString));
        services.AddEntityFrameworkTransactions<LedgerDb>("ledger");
        services.AddTransactionalExecution(o => o.DefaultStoreKey = "ledger");
        services.AddNevoAudit(audit => audit.AddEntityFrameworkLog<LedgerDb>(log => log.RequireAuditedOperation()));
        _provider = services.BuildServiceProvider();
        using var scope = _provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<LedgerDb>().Database.EnsureCreated();
    }

    [Fact]
    public async Task ASuccessfulOperation_WritesItsRecordWithTheChange()
    {
        await using var scope = _provider.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>("ledger.add", (sp, _) =>
        {
            sp.GetRequiredService<LedgerDb>().Entries.Add(new Ledger { Text = "one" });
            sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("ledger.added", "one"));
            return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
        });

        result.Should().BeRight();
        Read(db => db.Entries.Count()).Should().Be(1);
        Read(db => db.AuditRecords().ToList()).Should().ContainSingle().Which.Outcome.Should().Be(AuditOutcome.Succeeded);
        AssertNoMessagingAssembly();
    }

    [Fact]
    public async Task AFailedOperation_WritesOneFailureRecordAfterTheRollback()
    {
        await using var scope = _provider.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>("ledger.fail", (sp, _) =>
        {
            sp.GetRequiredService<LedgerDb>().Entries.Add(new Ledger { Text = "two" });
            return Task.FromResult<Either<Exception, Unit>>(new InvalidOperationException("boom"));
        });

        result.Should().BeLeft();
        Read(db => db.Entries.Count()).Should().Be(0);
        var failure = Read(db => db.AuditRecords().ToList()).Should().ContainSingle().Subject;
        failure.Outcome.Should().Be(AuditOutcome.Failed);
        failure.Source.Should().Be(AuditRecordSource.FinalOutcome);
        AssertNoMessagingAssembly();
    }

    private T Read<T>(Func<LedgerDb, T> read)
    {
        using var scope = _provider.CreateScope();
        return read(scope.ServiceProvider.GetRequiredService<LedgerDb>());
    }

    private static void AssertNoMessagingAssembly()
        => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetName().Name)
            .Where(n => n is not null && n.StartsWith("NEvo.Messaging", StringComparison.Ordinal))
            .Should().BeEmpty("a direct audited operation must not load any NEvo.Messaging assembly");

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync();
        await _keeper.DisposeAsync();
    }
}
