using FluentAssertions;
using FluentAssertions.LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Transactions;
using Shop;
using Shop.Hosts;
using Shop.Invoicing.Domain;
using Shop.Invoicing.Persistence;
using Shop.Invoicing.UseCases;
using System.Data;
using System.Data.Common;
using Xunit;

namespace NEvo.Examples.Concepts.Tests;

/// <summary>Direct transactional execution on SQLite, on the local-roles host of Invoicing with the audit of NEvo.</summary>
public sealed class DirectTransactionalExecutionExampleTests : IAsyncDisposable
{
    private static readonly Guid CompanyA = Guid.Parse("00000000-0000-0000-0000-00000000000a");

    private readonly SqliteConnection _keeper = new($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False;Default Timeout=1");
    private readonly FailFirstSave _failFirstSave = new();
    private readonly List<DraftIssuer> _issuers = [];
    private readonly WebApplication _app;
    private readonly IDisposable _identity;

    public DirectTransactionalExecutionExampleTests()
    {
        _keeper.Open();
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["ConnectionStrings:Shop"] = _keeper.ConnectionString;
        InvoicingHost.LocalRoles(builder);

        builder.Services.ConfigureDbContext<ShopDbContext>(o => o.AddInterceptors(new DeferredBegin(), _failFirstSave));
        builder.Services.AddScoped<InvoiceService>();
        builder.Services.AddScoped<LoginAuditService>();
        builder.Services.AddScoped<IssueDraftJob>();
        builder.Services.AddNevoAudit(audit => audit.AddEntityFrameworkLog<ShopDbContext>());
        builder.Services.AddScoped(sp =>
        {
            var issuer = new DraftIssuer(sp.GetRequiredService<ShopDbContext>());
            lock (_issuers)
                _issuers.Add(issuer);
            return issuer;
        });
        _app = builder.Build();

        using (var scope = _app.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ShopDbContext>().Database.EnsureCreated();
        }

        _identity = _app.Services.GetRequiredService<IExecutionIdentityScope>()
            .Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, "anna")));
    }

    [Fact]
    public async Task CreateAsync_GrantedCompany_CommitsOneInvoice()
    {
        // Arrange
        await using var scope = _app.Services.CreateAsyncScope();

        // Act
        var result = await scope.ServiceProvider.GetRequiredService<InvoiceService>()
            .CreateAsync(CompanyA, "INV-1", 100m, CancellationToken.None);

        // Assert
        var id = result.Should().BeRight().Subject;
        Scalar("SELECT COUNT(*) FROM Invoices").Should().Be(1);
        Scalar($"SELECT COUNT(*) FROM Invoices WHERE Number = 'INV-1' AND Id = '{id.ToString().ToUpperInvariant()}'").Should().Be(1);
    }

    [Fact]
    public async Task CreateAsync_ForeignCompany_IsDeniedAndStoresNothing()
    {
        // Arrange
        await using var scope = _app.Services.CreateAsyncScope();

        // Act
        var result = await scope.ServiceProvider.GetRequiredService<InvoiceService>()
            .CreateAsync(Guid.NewGuid(), "INV-X", 100m, CancellationToken.None);

        // Assert
        result.Should().BeLeft();
        Scalar("SELECT COUNT(*) FROM Invoices").Should().Be(0);
    }

    [Fact]
    public async Task RecordFailedLogin_CallerRollsBack_KeepsTheAuditRecord()
    {
        // Arrange
        await using var scope = _app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ShopDbContext>();

        // Act
        var outer = await services.GetRequiredService<ITransactionalExecutor>().ExecuteAsync<LanguageExt.Unit>(async token =>
        {
            db.Invoices.Add(Invoice.Create(CompanyA, "rolled back", 1m));
            (await services.GetRequiredService<LoginAuditService>().RecordFailedLoginAsync("mallory", token)).Should().BeRight();
            return new InvalidOperationException("login rejected");
        });

        // Assert
        outer.Should().BeLeft().Which.Message.Should().Be("login rejected");
        Scalar("SELECT COUNT(*) FROM Invoices").Should().Be(0);
        db.AuditRecords().AsNoTracking().ToList().Should().Contain(record => record.Action == "login.failed" && record.Target == "mallory");
    }

    [Fact]
    public async Task IssueDraftJob_TransientFailureOfTheFirstFlush_IssuesInAFreshScope()
    {
        // Arrange
        var invoice = Invoice.Create(CompanyA, "D-1", 1m);
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        _failFirstSave.Armed = true;

        // Act
        var result = await scope.ServiceProvider.GetRequiredService<IssueDraftJob>().RunAsync(invoice.Id, CancellationToken.None);

        // Assert
        result.Should().BeRight();
        _failFirstSave.Failures.Should().Be(1);
        _issuers.Should().HaveCount(2).And.OnlyHaveUniqueItems();
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Status = 1").Should().Be(1);
    }


    public async ValueTask DisposeAsync()
    {
        _identity.Dispose();
        await _app.DisposeAsync();
        await _keeper.DisposeAsync();
    }

    private long Scalar(string sql)
    {
        using var command = _keeper.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    /// <summary>Fails the first flush with a transient error while armed.</summary>
    private sealed class FailFirstSave : SaveChangesInterceptor
    {
        public bool Armed { get; set; }
        public int Failures { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Armed && Failures == 0)
            {
                Failures++;
                throw new TimeoutException("transient");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    /// <summary>Deferred BEGIN, so the isolated audit transaction can write while the caller's transaction has not written yet.</summary>
    private sealed class DeferredBegin : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
            TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
            => new(InterceptionResult<DbTransaction>.SuppressWithResult(((SqliteConnection)connection).BeginTransaction(IsolationLevel.Serializable, deferred: true)));
    }
}
