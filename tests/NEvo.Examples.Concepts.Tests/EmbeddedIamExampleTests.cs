using FluentAssertions;
using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NEvo.Authorization;
using NEvo.Iam;
using NEvo.Messaging.Cqrs.Commands;
using Shop.Hosts;
using Shop.Invoicing.Persistence;
using Shop.Invoicing.UseCases;
using Xunit;

namespace NEvo.Examples.Concepts.Tests;

/// <summary>
/// The embedded-IAM host starts, and access given through an IAM command protects the same handlers as under local roles.
/// </summary>
public sealed class EmbeddedIamExampleTests : IAsyncLifetime
{
    private static readonly Guid CompanyA = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid CompanyB = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    private readonly string _shop = Path.Combine(Path.GetTempPath(), $"nevo-example-shop-{Guid.NewGuid():N}.db");
    private readonly string _iam = Path.Combine(Path.GetTempPath(), $"nevo-example-iam-{Guid.NewGuid():N}.db");
    private readonly WebApplication _app;

    public EmbeddedIamExampleTests()
    {
        // Development: outside it the administrator needs a sign-in with MFA.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Configuration["urls"] = "http://127.0.0.1:0";
        builder.Configuration["ConnectionStrings:Shop"] = $"Data Source={_shop};Pooling=False;Default Timeout=10";
        builder.Configuration["ConnectionStrings:Iam"] = $"Data Source={_iam};Pooling=False;Default Timeout=10";
        builder.Configuration["Iam:Bootstrap:AdministratorSubject"] = "user:admin";
        builder.Configuration["Iam:Bootstrap:Grants:0"] = "invoices.read";
        builder.Configuration["Iam:Bootstrap:Grants:1"] = "invoices.create";
        builder.Configuration["Iam:Bootstrap:Grants:2"] = "invoices.update";
        // Other test classes build many hosts, and EF counts their providers across the test run.
        InvoicingHost.EmbeddedIam(builder, o => o.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)));
        builder.Services.ConfigureDbContext<ShopDbContext>(
            o => o.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)));
        builder.Services.AddScoped<ReportService>();
        builder.Services.AddSingleton<IReportGenerator, NoReports>();
        _app = builder.Build();
        InvoicingHost.Endpoints(_app);
    }

    [Fact]
    public async Task Endpoints_EmbeddedIamHost_MapsTheIamManagementApi()
    {
        // Arrange
        await StartAsync();

        // Act
        var routes = ((IEndpointRouteBuilder)_app).DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .Select(e => e.RoutePattern.RawText!.TrimStart('/'));

        // Assert
        routes.Should().Contain("iam/assignments");
    }

    [Fact]
    public async Task CreateInvoice_UserWithoutAnAssignment_IsDenied()
    {
        // Arrange
        await StartAsync();

        // Act
        var result = await DispatchAsync("anna", new CreateInvoice(CompanyA, "N-0", 5m));

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<PermissionDeniedException>();
    }

    [Fact]
    public async Task CreateInvoice_CompanyOfTheAssignedTemplate_IsAllowed()
    {
        // Arrange
        await StartAsync();
        (await DispatchAsync("admin", new AssignRole(new SubjectRef("user", "anna"), "accountant", Company(CompanyA), null))).Should().BeRight();

        // Act
        var result = await DispatchAsync("anna", new CreateInvoice(CompanyA, "N-1", 5m));

        // Assert
        result.Should().BeRight();
    }

    [Fact]
    public async Task CreateInvoice_CompanyOutsideTheAssignment_IsDenied()
    {
        // Arrange
        await StartAsync();
        (await DispatchAsync("admin", new AssignRole(new SubjectRef("user", "anna"), "accountant", Company(CompanyA), null))).Should().BeRight();

        // Act
        var result = await DispatchAsync("anna", new CreateInvoice(CompanyB, "N-2", 5m));

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<PermissionDeniedException>();
    }

    private async Task StartAsync()
    {
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ShopDbContext>().Database.EnsureCreatedAsync();
            await scope.ServiceProvider.GetRequiredService<IamDbContext>().Database.EnsureCreatedAsync();
        }

        await _app.StartAsync();
    }

    private async Task<Either<Exception, Unit>> DispatchAsync(string user, Command command)
    {
        using var identity = _app.Services.GetRequiredService<IExecutionIdentityScope>()
            .Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, user)));
        await using var scope = _app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, default);
    }

    private static ScopeDto Company(Guid id)
        => new(new Dictionary<string, ScopeValueDto> { ["company"] = ScopeValueDto.Of(id.ToString()) });

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _app.DisposeAsync();
        foreach (var file in new[] { _shop, _iam }.SelectMany(f => new[] { f, f + "-wal", f + "-shm" }))
            File.Delete(file);
    }

    private sealed class NoReports : IReportGenerator
    {
        public Task<Either<Exception, ReportFile>> ExportAsync(CancellationToken ct) => throw new NotSupportedException();
    }
}
