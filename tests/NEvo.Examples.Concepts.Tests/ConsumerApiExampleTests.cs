using FluentAssertions;
using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Handling;
using Shop;
using Shop.Hosts;
using Shop.Invoicing.Authorization;
using Shop.Invoicing.Domain;
using Shop.Invoicing.Persistence;
using Shop.Invoicing.UseCases;
using System.Data.Common;
using Xunit;

namespace NEvo.Examples.Concepts.Tests;

/// <summary>
/// The invoicing module and the nested execution on SQLite, on the local-roles host. Anna holds accountant (read, create,
/// update) for companies A and B and may update company A only.
/// </summary>
public sealed class ConsumerApiExampleTests : IAsyncDisposable
{
    private static readonly Guid CompanyA = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid CompanyB = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid CompanyC = Guid.Parse("00000000-0000-0000-0000-00000000000c");

    private readonly SqliteConnection _keeper = new($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False;Default Timeout=1");
    private readonly TransactionCounter _transactions = new();
    private readonly WebApplication _app;
    private readonly IDisposable _identity;

    public ConsumerApiExampleTests()
    {
        _keeper.Open();
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["ConnectionStrings:Shop"] = _keeper.ConnectionString;
        InvoicingHost.LocalRoles(builder);

        GrantDeleteForCompanyA(builder.Services);
        builder.Services.ConfigureDbContext<ShopDbContext>(o => o.AddInterceptors(_transactions));
        builder.Services.AddScoped<InvoiceService>();
        builder.Services.AddScoped<InvoiceImport>();
        builder.Services.AddScoped<DraftIssuer>();
        builder.Services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(IssueInvoiceHandler)));
        builder.Services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(RecordPaymentHandler)));
        _app = builder.Build();

        using (var scope = _app.Services.CreateScope())
            scope.ServiceProvider.GetRequiredService<ShopDbContext>().Database.EnsureCreated();

        _identity = _app.Services.GetRequiredService<IExecutionIdentityScope>()
            .Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, "anna")));
    }

    [Fact]
    public async Task GetInvoice_InvoiceOfAGrantedCompany_ReturnsIt()
    {
        // Arrange
        var visible = await SeedAsync(CompanyA, "A-1", 10m);
        await using var scope = _app.Services.CreateAsyncScope();

        // Act
        var result = await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>().DispatchAsync(new GetInvoice(visible), default);

        // Assert
        result.Should().BeRight().Which.Number.Should().Be("A-1");
    }

    [Fact]
    public async Task GetInvoice_InvoiceOfAnotherCompany_IsNotFound()
    {
        // Arrange
        var hidden = await SeedAsync(CompanyC, "C-1", 10m);
        await using var scope = _app.Services.CreateAsyncScope();

        // Act
        var result = await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>().DispatchAsync(new GetInvoice(hidden), default);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<InvoiceNotFoundException>();
    }

    [Fact]
    public async Task GetInvoice_NoInvoiceWithTheId_IsNotFound()
    {
        // Arrange
        await using var scope = _app.Services.CreateAsyncScope();

        // Act
        var result = await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>()
            .DispatchAsync(new GetInvoice(Guid.NewGuid()), default);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<InvoiceNotFoundException>();
    }

    [Fact]
    public async Task GetInvoices_SecondPage_PagesAndCountsGrantedNonDraftRows()
    {
        // Arrange
        foreach (var number in new[] { "A-1", "A-2", "A-3" })
            await SeedAsync(CompanyA, number, 10m);
        await SeedAsync(CompanyC, "C-1", 10m);
        Execute("UPDATE Invoices SET Status = 1");                        // issued
        Execute("UPDATE Invoices SET Status = 0 WHERE Number = 'A-3'");   // a draft: excluded by the handler's own filter
        await using var scope = _app.Services.CreateAsyncScope();

        // Act
        var result = await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>().DispatchAsync(new GetInvoices(1, 1), default);

        // Assert
        var page = result.Should().BeRight().Subject;
        page.Total.Should().Be(2, "company C and the draft are not counted");
        page.Items.Should().ContainSingle().Which.Number.Should().Be("A-2");
    }

    [Fact]
    public async Task TotalsByCompany_InvoicesOfAForeignCompany_SumsGrantedCompaniesOnly()
    {
        // Arrange
        foreach (var number in new[] { "A-1", "A-2", "A-3" })
            await SeedAsync(CompanyA, number, 10m);
        await SeedAsync(CompanyC, "C-1", 10m);
        Execute("UPDATE Invoices SET Status = 1");                        // issued
        Execute("UPDATE Invoices SET Status = 0 WHERE Number = 'A-3'");   // a draft: a total counts every status
        await using var scope = _app.Services.CreateAsyncScope();

        // Act
        var result = await scope.ServiceProvider.GetRequiredService<InvoiceStatistics>().TotalsByCompanyAsync(default);

        // Assert
        result.Should().BeRight().Which.Should().ContainSingle().Which.Should().Be(new CompanyTotal(CompanyA, 30m));
    }

    [Fact]
    public async Task OpenAmount_InvoicesOfAForeignCompany_SumsGrantedIssuedInvoices()
    {
        // Arrange
        foreach (var number in new[] { "A-1", "A-2", "A-3" })
            await SeedAsync(CompanyA, number, 10m);
        await SeedAsync(CompanyC, "C-1", 10m);
        Execute("UPDATE Invoices SET Status = 1");                        // issued
        Execute("UPDATE Invoices SET Status = 2 WHERE Number = 'A-3'");   // paid: not open
        await using var scope = _app.Services.CreateAsyncScope();

        // Act
        var result = await scope.ServiceProvider.GetRequiredService<InvoiceStatistics>().OpenAmountAsync(default);

        // Assert
        result.Should().BeRight().Which.Should().Be(20m);
    }

    [Fact]
    public async Task CreateInvoice_GrantedCompany_StoresTheInvoice()
    {
        // Arrange
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new CreateInvoice(CompanyA, "N-1", 5m), default);

        // Assert
        result.Should().BeRight();
        Scalar("SELECT COUNT(*) FROM Invoices").Should().Be(1);
    }

    [Fact]
    public async Task CreateInvoice_ForeignCompany_IsDeniedAndStoresNothing()
    {
        // Arrange
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new CreateInvoice(CompanyC, "N-2", 5m), default);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<PermissionDeniedException>();
        Scalar("SELECT COUNT(*) FROM Invoices").Should().Be(0);
    }

    [Fact]
    public async Task ChangeInvoiceAmount_CompanyTheCallerMayUpdate_ChangesTheAmount()
    {
        // Arrange
        var own = await SeedAsync(CompanyA, "A-1", 10m);
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new ChangeInvoiceAmount(own, 99m), default);

        // Assert
        result.Should().BeRight();
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Number = 'A-1' AND CAST(Amount AS REAL) = 99").Should().Be(1);
    }

    [Fact]
    public async Task ChangeInvoiceAmount_CompanyTheCallerMayOnlyRead_IsNotFound()
    {
        // Arrange
        var other = await SeedAsync(CompanyB, "B-1", 10m);     // readable, but anna may update company A only
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new ChangeInvoiceAmount(other, 99m), default);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<InvoiceNotFoundException>();
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Number = 'B-1' AND CAST(Amount AS REAL) = 10").Should().Be(1);
    }

    [Fact]
    public async Task MoveInvoice_DestinationTheCallerMayNotUpdate_IsDenied()
    {
        // Arrange
        var own = await SeedAsync(CompanyA, "A-1", 10m);
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new MoveInvoice(own, CompanyB), default);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<PermissionDeniedException>();
        Scalar($"SELECT COUNT(*) FROM Invoices WHERE Number = 'A-1' AND CompanyId = '{CompanyA.ToString().ToUpperInvariant()}'").Should().Be(1);
    }

    [Fact]
    public async Task DeleteInvoice_GrantedCompany_RemovesTheInvoice()
    {
        // Arrange
        var own = await SeedAsync(CompanyA, "A-1", 10m);
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new DeleteInvoice(own), default);

        // Assert
        result.Should().BeRight();
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Number = 'A-1'").Should().Be(0);
    }

    [Fact]
    public async Task DeleteInvoice_ForeignCompany_IsNotFoundAndKeepsTheInvoice()
    {
        // Arrange
        var other = await SeedAsync(CompanyB, "B-1", 10m);
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new DeleteInvoice(other), default);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<InvoiceNotFoundException>();
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Number = 'B-1'").Should().Be(1);
    }

    [Fact]
    public async Task PurgeDrafts_DraftsOfSeveralCompanies_DeletesGrantedDraftsOnly()
    {
        // Arrange
        await SeedAsync(CompanyA, "A-draft", 1m);
        await SeedAsync(CompanyA, "A-issued", 1m);
        await SeedAsync(CompanyB, "B-draft", 1m);
        await SeedAsync(CompanyC, "C-draft", 1m);
        Execute("UPDATE Invoices SET Status = 0 WHERE Number LIKE '%-draft'");
        Execute("UPDATE Invoices SET Status = 1 WHERE Number = 'A-issued'");
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new PurgeDrafts(), default);

        // Assert
        result.Should().BeRight();
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Number = 'A-draft'").Should().Be(0);
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Number IN ('A-issued', 'B-draft', 'C-draft')").Should().Be(3, "issued and other companies' rows stay");
    }

    [Fact]
    public async Task ArchivePaid_PaidInvoicesOfSeveralCompanies_ArchivesThoseTheCallerMayUpdate()
    {
        // Arrange
        await SeedAsync(CompanyA, "A-paid", 1m);
        await SeedAsync(CompanyA, "A-issued", 1m);
        await SeedAsync(CompanyB, "B-paid", 1m);
        await SeedAsync(CompanyC, "C-paid", 1m);
        Execute("UPDATE Invoices SET Status = 2 WHERE Number LIKE '%-paid'");
        Execute("UPDATE Invoices SET Status = 1 WHERE Number = 'A-issued'");
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new ArchivePaid(), default);

        // Assert
        result.Should().BeRight();
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Status = 3").Should().Be(1);
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Number = 'A-paid' AND Status = 3").Should().Be(1);
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Status = 2").Should().Be(2, "company B (restricted) and C (no grant) stay paid");
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Number = 'A-issued' AND Status = 1").Should().Be(1);
    }

    [Fact]
    public async Task IssueInvoice_DirectCallInsideTheHandler_JoinsTheMessageTransaction()
    {
        // Arrange
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
        _transactions.Reset();

        // Act
        var result = await commands.DispatchAsync(new IssueInvoice(CompanyA, "I-1", 10m), default);

        // Assert
        result.Should().BeRight();
        _transactions.Started.Should().Be(1);
        _transactions.Committed.Should().Be(1);
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Number = 'I-1'").Should().Be(1);
    }

    [Fact]
    public async Task IssueInvoice_GrantedCompany_StoresAnIssuedInvoice()
    {
        // Arrange
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new IssueInvoice(CompanyA, "I-1", 10m), default);

        // Assert
        result.Should().BeRight();
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Number = 'I-1' AND Status = 1").Should().Be(1);
    }

    [Fact]
    public async Task IssueInvoice_ForeignCompany_CommitsNothing()
    {
        // Arrange
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
        _transactions.Reset();

        // Act
        var result = await commands.DispatchAsync(new IssueInvoice(CompanyC, "I-2", 10m), default);

        // Assert
        result.Should().BeLeft();
        _transactions.Committed.Should().Be(0);
        Scalar("SELECT COUNT(*) FROM Invoices").Should().Be(0);
    }

    [Fact]
    public async Task InvoiceImport_EveryLineAccepted_CommitsOneTransaction()
    {
        // Arrange
        await using var scope = _app.Services.CreateAsyncScope();
        var import = scope.ServiceProvider.GetRequiredService<InvoiceImport>();
        _transactions.Reset();

        // Act
        var result = await import.ImportAsync([new(CompanyA, "M-1", 1m), new(CompanyA, "M-2", 2m), new(CompanyB, "M-3", 3m)], default);

        // Assert
        result.Should().BeRight();
        _transactions.Started.Should().Be(1, "three dispatched commands share the import's transaction");
        _transactions.Committed.Should().Be(1);
        Scalar("SELECT COUNT(*) FROM Invoices").Should().Be(3);
    }

    [Fact]
    public async Task InvoiceImport_OneLineRefused_RollsBackTheWholeImport()
    {
        // Arrange
        await using var scope = _app.Services.CreateAsyncScope();
        var import = scope.ServiceProvider.GetRequiredService<InvoiceImport>();
        _transactions.Reset();

        // Act
        var result = await import.ImportAsync([new(CompanyA, "X-1", 1m), new(CompanyC, "X-2", 2m)], default);

        // Assert
        result.Should().BeLeft();
        _transactions.Committed.Should().Be(0);
        Scalar("SELECT COUNT(*) FROM Invoices").Should().Be(0);
    }

    [Fact]
    public async Task RecordPayment_IssuedInvoiceAndItsAmount_MarksItPaid()
    {
        // Arrange
        var invoice = await SeedAsync(CompanyA, "P-1", 10m);
        Execute("UPDATE Invoices SET Status = 1");
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new RecordPayment(invoice, 10m), default);

        // Assert
        result.Should().BeRight();
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Status = 2").Should().Be(1);
    }

    [Fact]
    public async Task RecordPayment_AnotherAmount_IsRefused()
    {
        // Arrange
        var invoice = await SeedAsync(CompanyA, "P-1", 10m);
        Execute("UPDATE Invoices SET Status = 1");
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new RecordPayment(invoice, 9m), default);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>().Which.Code.Should().Be("invoice.other-amount");
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Status = 1").Should().Be(1);
    }

    [Fact]
    public async Task RecordPayment_InvoiceOfAForeignCompany_IsNotFound()
    {
        // Arrange
        var invoice = await SeedAsync(CompanyC, "P-1", 10m);
        Execute("UPDATE Invoices SET Status = 1");
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new RecordPayment(invoice, 10m), default);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<InvoiceNotFoundException>();
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Status = 1").Should().Be(1);
    }

    [Fact]
    public async Task RecordPayment_DraftInvoice_IsRefused()
    {
        // Arrange
        var invoice = await SeedAsync(CompanyA, "P-1", 10m);
        Execute("UPDATE Invoices SET Status = 0");
        await using var scope = _app.Services.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new RecordPayment(invoice, 10m), default);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>().Which.Code.Should().Be("invoice.not-issued");
        Scalar("SELECT COUNT(*) FROM Invoices WHERE Status = 0").Should().Be(1);
    }


    /// <summary>
    /// The example's accountant role has no delete permission, so the tests decorate the local-roles provider with a direct
    /// delete grant for company A (everything else still comes from <see cref="InvoicingHost.LocalRoles"/>).
    /// </summary>
    private static void GrantDeleteForCompanyA(IServiceCollection services)
    {
        var original = services.Single(d => d.ServiceType == typeof(IAccessProvider) && !d.IsKeyedService);
        services.Remove(original);
        services.AddSingleton<IAccessProvider>(sp =>
        {
            IAccessProvider inner = original.ImplementationInstance as IAccessProvider
                ?? (original.ImplementationFactory?.Invoke(sp) as IAccessProvider)
                ?? (IAccessProvider)ActivatorUtilities.CreateInstance(sp, original.ImplementationType!);
            return new DeleteGrantProvider(inner);
        });
    }

    private sealed class DeleteGrantProvider(IAccessProvider inner) : IAccessProvider
    {
        public AccessProviderCapabilities Capabilities => inner.Capabilities;

        public async Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
        {
            var source = await inner.ResolveAsync(request, cancellationToken);
            return source.Map(s => s with
            {
                DirectGrants = [.. s.DirectGrants, new Grant(DeleteInvoices.Descriptor.Id, new Dictionary<string, ScopeConstraint>
                {
                    [InvoiceScopes.Company.Id] = new ScopeConstraint.Values(new System.Collections.Generic.HashSet<string> { CompanyA.ToString("D", System.Globalization.CultureInfo.InvariantCulture) })
                })]
            });
        }
    }

    public async ValueTask DisposeAsync()
    {
        _identity.Dispose();
        await _app.DisposeAsync();
        await _keeper.DisposeAsync();
    }

    private async Task<Guid> SeedAsync(Guid company, string number, decimal amount)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
        var invoice = Invoice.Create(company, number, amount);
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        return invoice.Id;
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

    private sealed class TransactionCounter : DbTransactionInterceptor
    {
        private int _started;
        private int _committed;

        public int Started => Volatile.Read(ref _started);
        public int Committed => Volatile.Read(ref _committed);

        public void Reset()
        {
            Volatile.Write(ref _started, 0);
            Volatile.Write(ref _committed, 0);
        }

        public override ValueTask<InterceptionResult<System.Data.Common.DbTransaction>> TransactionStartingAsync(
            DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<System.Data.Common.DbTransaction> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _started);
            return base.TransactionStartingAsync(connection, eventData, result, cancellationToken);
        }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _committed);
            return base.TransactionCommittedAsync(transaction, eventData, cancellationToken);
        }
    }
}
