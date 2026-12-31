extern alias Identity;

using System.Net;
using FluentAssertions;
using Identity::NEvo.Booking.Identity.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NEvo.Audit;
using NEvo.Iam;
using NEvo.Iam.Identity;
using NEvo.Iam.Identity.Tests;
using NEvo.Iam.Tests;
using NEvo.Transactions;
using Xunit;

namespace NEvo.Booking.Tests;

/// <summary>
/// T26 end to end over the example identity host as it is composed, on its own database provider. Like
/// <see cref="ExampleIdentityHost"/> it ignores EF Core's warning about many service providers: its test process starts many hosts.
/// </summary>
public sealed class ExampleHostTests
{
    private const string ApplicationCookie = ".AspNetCore.Identity.Application";

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ExampleHost_UserWithSecondFactor_SignsInWithBothSteps()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync();
        await using var app = await StartAsync(database.ConnectionString);
        using var http = new HttpClient(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("https://localhost") };

        // Act & Assert
        // The management API is mapped and takes bearer tokens only.
        var probe = await http.GetAsync("/api/iam/accounts");
        probe.StatusCode.Should().Be(HttpStatusCode.Unauthorized, await probe.Content.ReadAsStringAsync());

        // Arrange
        string key;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var created = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, string>(
                "test.create-user", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), async (services, _) =>
                {
                    var users = services.GetRequiredService<UserManager<IamUser>>();
                    var user = new IamUser("alice");
                    (await users.CreateAsync(user, ExampleIdentityHost.Password)).Succeeded.Should().BeTrue();
                    (await users.ResetAuthenticatorKeyAsync(user)).Succeeded.Should().BeTrue();
                    (await users.SetTwoFactorEnabledAsync(user, true)).Succeeded.Should().BeTrue();
                    services.GetRequiredService<IAuditLog>().Record(new AuditEvent("test.create-user"));
                    return (await users.GetAuthenticatorKeyAsync(user))!;
                });
            key = created.Match(value => value, error => throw error);
        }

        // Act
        var browser = new IdentityBrowser(http);
        var (_, login) = await browser.GetAsync(IamLoginPaths.Login + "?ReturnUrl=%2Fdone");
        var (_, second) = await browser.SubmitAsync(login, ("UserName", "alice"), ("Password", ExampleIdentityHost.Password));

        // Assert
        LoginPage.Read(second).Kind.Should().Be("two-factor");
        LoginPage.Read(second).Error.Should().BeNull();
        browser.Cookies.Should().NotContainKey(ApplicationCookie);

        // Act
        var (redirect, _) = await browser.SubmitAsync(second, ("Code", IdentityBrowser.Totp(key)));

        // Assert
        redirect.StatusCode.Should().Be(HttpStatusCode.Found);
        redirect.Headers.Location!.OriginalString.Should().Be("/done");
        browser.Cookies.Should().ContainKey(ApplicationCookie);
    }

    // Program.cs of the host, except that the warning is ignored: IAM accepts options only from the call that registers the context.
    private static async Task<WebApplication> StartAsync(string connectionString)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development, // development certificates, and the database is migrated
            ContentRootPath = ExampleRepository.BookingSystem("NEvo.Booking.Identity.Api")
        });
        builder.WebHost.UseTestServer();
        builder.Configuration["ConnectionStrings:IdentitySql"] = connectionString;
        builder.AddServiceDefaults();
        builder.AddExampleIdentity(options =>
        {
            IdentityDatabase.Configure(options, builder.Configuration.GetConnectionString("IdentitySql"));
            options.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
        });
        var app = builder.Build();
        app.MapDefaultEndpoints();
        app.UseExampleIdentity();
        await using (var scope = app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<IamDbContext>().Database.MigrateAsync();
        await app.StartAsync();
        return app;
    }
}
