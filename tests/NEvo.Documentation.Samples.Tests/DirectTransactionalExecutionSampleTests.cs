using System.Data;
using System.Data.Common;
using FluentAssertions;
using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Transactions;
using Shop.Invoicing;
using Xunit;

namespace NEvo.Documentation.Samples.Tests;

/// <summary>F11 (this slice): api-draft §5 runs on SQLite with the §7 <c>Common</c> registration.</summary>
public sealed class DirectTransactionalExecutionSampleTests : IAsyncDisposable
{
    private static readonly Guid CompanyA = Guid.Parse("00000000-0000-0000-0000-00000000000a");

    private readonly SqliteConnection _keeper = new($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False;Default Timeout=1");
    private readonly FailFirstSave _failFirstSave = new();
    private readonly List<StockReservation> _reservations = [];
    private readonly WebApplication _app;
    private readonly IDisposable _identity;

    public DirectTransactionalExecutionSampleTests()
    {
        _keeper.Open();
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["ConnectionStrings:Shop"] = _keeper.ConnectionString;
        Registration.LocalRoles(builder);

        builder.Services.ConfigureDbContext<ShopDbContext>(o => o.AddInterceptors(new DeferredBegin(), _failFirstSave));
        builder.Services.AddScoped<InvoiceService>();
        builder.Services.AddScoped<LoginAuditService>();
        builder.Services.AddScoped<ReservationJob>();
        builder.Services.AddScoped<IAuditLog, SqlAuditLog>();
        builder.Services.AddScoped(sp =>
        {
            var db = sp.GetRequiredService<ShopDbContext>();
            var reservation = new StockReservation(db);
            lock (_reservations)
            {
                _reservations.Add(reservation);
                // Test arrangement: the first attempt leaves a change whose flush fails transiently (see FailFirstSave).
                if (_reservations.Count == 1 && _failFirstSave.Armed)
                {
                    db.Invoices.Add(Invoice.Create(CompanyA, "reservation", 1m));
                }
            }

            return reservation;
        });
        _app = builder.Build();

        using (var scope = _app.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ShopDbContext>().Database.EnsureCreated();
        }

        Execute("CREATE TABLE AuditLog (Id INTEGER PRIMARY KEY AUTOINCREMENT, Entry TEXT NOT NULL)");
        _identity = _app.Services.GetRequiredService<IExecutionIdentityScope>()
            .Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, "anna")));
    }

    [Fact]
    public async Task InvoiceService_CreateAsync_CommitsOneInvoice()
    {
        await using var scope = _app.Services.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<InvoiceService>()
            .CreateAsync(CompanyA, "INV-1", 100m, CancellationToken.None);

        var id = result.Should().BeRight().Subject;
        Scalar("SELECT COUNT(*) FROM Invoices").Should().Be(1);
        Scalar($"SELECT COUNT(*) FROM Invoices WHERE Number = 'INV-1' AND Id = '{id.ToString().ToUpperInvariant()}'").Should().Be(1);
    }

    [Fact]
    public async Task InvoiceService_CreateAsync_IsDeniedOutsideTheGrantedCompanies()
    {
        await using var scope = _app.Services.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<InvoiceService>()
            .CreateAsync(Guid.NewGuid(), "INV-X", 100m, CancellationToken.None);

        result.Should().BeLeft();
        Scalar("SELECT COUNT(*) FROM Invoices").Should().Be(0);
    }

    [Fact]
    public async Task LoginAuditService_RequiresNew_SurvivesTheCallersRollback()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ShopDbContext>();

        var outer = await services.GetRequiredService<ITransactionalExecutor>().ExecuteAsync<Unit>(async token =>
        {
            db.Invoices.Add(Invoice.Create(CompanyA, "rolled back", 1m));
            (await services.GetRequiredService<LoginAuditService>().RecordFailedLoginAsync("mallory", token)).Should().BeRight();
            return new InvalidOperationException("login rejected");
        });

        outer.Should().BeLeft().Which.Message.Should().Be("login rejected");
        Scalar("SELECT COUNT(*) FROM Invoices").Should().Be(0);
        Scalar("SELECT COUNT(*) FROM AuditLog WHERE Entry = 'failed login: mallory'").Should().Be(1);
    }

    [Fact]
    public async Task ReservationJob_RetriesATransientFailure_InAFreshScope()
    {
        _failFirstSave.Armed = true;
        await using var scope = _app.Services.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<ReservationJob>().RunAsync(Guid.NewGuid(), CancellationToken.None);

        result.Should().BeRight();
        _failFirstSave.Failures.Should().Be(1);
        _reservations.Should().HaveCount(2).And.OnlyHaveUniqueItems();
        Scalar("SELECT COUNT(*) FROM Invoices").Should().Be(0);
    }

    public async ValueTask DisposeAsync()
    {
        _identity.Dispose();
        await _app.DisposeAsync();
        await _keeper.DisposeAsync();
    }

    private void Execute(string sql)
    {
        using var command = _keeper.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private long Scalar(string sql)
    {
        using var command = _keeper.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    /// <summary>The <see cref="IAuditLog"/> of the tests: appends through the scope's <see cref="ShopDbContext"/> transaction.</summary>
    private sealed class SqlAuditLog(ShopDbContext db) : IAuditLog
    {
        public async Task<Either<Exception, Unit>> AppendAsync(string entry, CancellationToken ct)
        {
            await db.Database.ExecuteSqlAsync($"INSERT INTO AuditLog (Entry) VALUES ({entry})", ct);
            return Unit.Default;
        }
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
