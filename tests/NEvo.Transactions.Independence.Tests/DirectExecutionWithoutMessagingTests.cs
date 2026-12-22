using FluentAssertions;
using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Transactions;
using Xunit;

namespace NEvo.Transactions.Independence.Tests;

public sealed class Entry
{
    public int Id { get; set; }
    public string Text { get; set; } = "";
}

public sealed class JournalDb(DbContextOptions<JournalDb> options) : DbContext(options)
{
    public DbSet<Entry> Entries => Set<Entry>();
}

public sealed class Journal(JournalDb db)
{
    public JournalDb Db { get; } = db;

    public Task<Either<Exception, Unit>> AppendAsync(string text, bool fail)
    {
        Db.Entries.Add(new Entry { Text = text });
        return Task.FromResult(fail ? (Either<Exception, Unit>)new TimeoutException("transient") : Unit.Default);
    }
}

/// <summary>
/// F9: an application that references only NEvo.Transactions and NEvo.EntityFramework runs direct transactional execution,
/// including retry, and never loads a NEvo.Messaging assembly.
/// </summary>
public sealed class DirectExecutionWithoutMessagingTests : IAsyncDisposable
{
    private readonly SqliteConnection _keeper = new($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False");
    private readonly ServiceProvider _provider;

    public DirectExecutionWithoutMessagingTests()
    {
        _keeper.Open();
        var services = new ServiceCollection();
        services.AddDbContext<JournalDb>(o => o.UseSqlite(_keeper.ConnectionString));
        services.AddScoped<Journal>();
        services.AddEntityFrameworkTransactions<JournalDb>();
        services.AddTransactionalExecution(o =>
        {
            o.DefaultRetryMode = TransactionRetryMode.Enabled;
            o.Retry.BaseDelay = TimeSpan.Zero;
        });
        _provider = services.BuildServiceProvider();
        using var scope = _provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<JournalDb>().Database.EnsureCreated();
    }

    [Fact]
    public async Task Closure_Commits()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JournalDb>();

        var result = await scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>().ExecuteAsync(_ =>
        {
            db.Entries.Add(new Entry { Text = "closure" });
            return Task.FromResult<Either<Exception, int>>(1);
        });

        result.Should().BeRight().Which.Should().Be(1);
        Entries().Should().Equal("closure");
        AssertNoMessagingAssembly();
    }

    [Fact]
    public async Task ServiceResolvedUnit_IsRetriedInAFreshScope()
    {
        await using var scope = _provider.CreateAsyncScope();
        var journals = new List<Journal>();

        var result = await scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>().ExecuteAsync<Journal, Unit>((journal, _) =>
        {
            journals.Add(journal);
            return journal.AppendAsync("attempt " + journals.Count, fail: journals.Count == 1);
        });

        result.Should().BeRight();
        journals.Should().HaveCount(2);
        journals[0].Db.Should().NotBeSameAs(journals[1].Db);
        Entries().Should().Equal("attempt 2");
        AssertNoMessagingAssembly();
    }

    [Fact]
    public void TheTestAssembly_DoesNotReferenceMessaging()
        => typeof(DirectExecutionWithoutMessagingTests).Assembly.GetReferencedAssemblies()
            .Should().NotContain(a => a.Name!.StartsWith("NEvo.Messaging", StringComparison.Ordinal));

    private static void AssertNoMessagingAssembly()
        => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetName().Name)
            .Should().NotContain(name => name!.StartsWith("NEvo.Messaging", StringComparison.Ordinal));

    private string[] Entries()
    {
        using var command = _keeper.CreateCommand();
        command.CommandText = "SELECT Text FROM Entries ORDER BY Id";
        using var reader = command.ExecuteReader();
        var entries = new List<string>();
        while (reader.Read())
        {
            entries.Add(reader.GetString(0));
        }

        return [.. entries];
    }

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync();
        await _keeper.DisposeAsync();
    }
}
