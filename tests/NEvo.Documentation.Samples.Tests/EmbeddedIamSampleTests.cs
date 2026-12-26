using FluentAssertions;
using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NEvo.Authorization;
using NEvo.Iam;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Handling;
using Shop.Invoicing;
using Xunit;

namespace NEvo.Documentation.Samples.Tests;

/// <summary>
/// F11 (reference-example-complete): the §7 embedded IAM registration starts, and access given through an IAM command protects the same
/// handlers as under local roles.
/// </summary>
public sealed class EmbeddedIamSampleTests : IAsyncLifetime
{
    private static readonly Guid CompanyA = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid CompanyB = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    private readonly string _shop = Path.Combine(Path.GetTempPath(), $"nevo-sample-shop-{Guid.NewGuid():N}.db");
    private readonly string _iam = Path.Combine(Path.GetTempPath(), $"nevo-sample-iam-{Guid.NewGuid():N}.db");
    private readonly WebApplication _app;

    public EmbeddedIamSampleTests()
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
        Registration.EmbeddedIam(builder);
        builder.Services.AddScoped<ReportService>();
        builder.Services.AddSingleton<IReportGenerator, NoReports>();
        builder.Services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(CreateInvoiceHandler)));
        _app = builder.Build();
        Registration.Endpoints(_app);
    }

    [Fact]
    public async Task EmbeddedIam_TheAdministratorAssignsTheTemplate_AndTheHandlersFollowTheAssignment()
    {
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ShopDbContext>().Database.EnsureCreatedAsync();
            await scope.ServiceProvider.GetRequiredService<IamDbContext>().Database.EnsureCreatedAsync();
        }

        await _app.StartAsync();
        ((IEndpointRouteBuilder)_app).DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .Should().Contain(e => e.RoutePattern.RawText!.TrimStart('/') == "iam/assignments");

        (await DispatchAsync("anna", new CreateInvoice(CompanyA, "N-0", 5m))).Should().BeLeft().Which.Should().BeOfType<PermissionDeniedException>();
        (await DispatchAsync("admin", new AssignRole(new SubjectRef("user", "anna"), "accountant", Company(CompanyA), null))).Should().BeRight();

        (await DispatchAsync("anna", new CreateInvoice(CompanyA, "N-1", 5m))).Should().BeRight();
        (await DispatchAsync("anna", new CreateInvoice(CompanyB, "N-2", 5m))).Should().BeLeft().Which.Should().BeOfType<PermissionDeniedException>();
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
