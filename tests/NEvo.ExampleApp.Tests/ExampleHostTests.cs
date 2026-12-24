extern alias Identity;

using System.Net;
using FluentAssertions;
using Identity::NEvo.ExampleApp.Identity.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Iam;
using NEvo.Iam.Identity;
using NEvo.Iam.Identity.Tests;
using NEvo.Iam.Tests;
using NEvo.Transactions;
using Xunit;

namespace NEvo.ExampleApp.Tests;

/// <summary>
/// T26 end to end over the example identity host as it is composed, on its own database provider. Unlike
/// <see cref="ExampleIdentityHost"/> it keeps EF Core's warning about many service providers, so it must not run in a process with
/// many other IAM hosts (architecture §7g).
/// </summary>
public sealed class ExampleHostTests
{
    private const string ApplicationCookie = ".AspNetCore.Identity.Application";

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task T26_TheExampleHostSignsInWithTheSecondFactor()
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        await using var factory = new WebApplicationFactory<Identity::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); // development certificates, and the host migrates its database
            builder.UseSetting("ConnectionStrings:IdentitySql", database.ConnectionString);
        });
        using var http = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false
        });

        // The management API is mapped and takes bearer tokens only.
        var probe = await http.GetAsync("/iam/accounts");
        probe.StatusCode.Should().Be(HttpStatusCode.Unauthorized, await probe.Content.ReadAsStringAsync());

        string key;
        await using (var scope = factory.Services.CreateAsyncScope())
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

        var browser = new IdentityBrowser(http);
        var (_, login) = await browser.GetAsync(IamLoginPaths.Login + "?ReturnUrl=%2Fdone");
        var (_, second) = await browser.SubmitAsync(login, ("UserName", "alice"), ("Password", ExampleIdentityHost.Password));
        LoginPage.Read(second).Kind.Should().Be("two-factor");
        LoginPage.Read(second).Error.Should().BeNull();
        browser.Cookies.Should().NotContainKey(ApplicationCookie);

        var (redirect, _) = await browser.SubmitAsync(second, ("Code", IdentityBrowser.Totp(key)));
        redirect.StatusCode.Should().Be(HttpStatusCode.Found);
        redirect.Headers.Location!.OriginalString.Should().Be("/done");
        browser.Cookies.Should().ContainKey(ApplicationCookie);
    }
}
