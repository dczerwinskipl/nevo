using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.ExampleApp.Identity.Api;
using NEvo.Iam.Tests;
using NEvo.Transactions;

namespace NEvo.Iam.Identity.Tests;

/// <summary>T26 end to end over the example identity host as it is composed, on its own database provider.</summary>
public sealed class ExampleHostTests
{
    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task T26_TheExampleHostSignsInWithTheSecondFactor()
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); // development certificates, and the host migrates its database
            builder.UseSetting("ConnectionStrings:IdentitySql", database.ConnectionString);
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(new ShiftedClock()));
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
                    (await users.CreateAsync(user, IdentityHost.Password)).Succeeded.Should().BeTrue();
                    (await users.ResetAuthenticatorKeyAsync(user)).Succeeded.Should().BeTrue();
                    (await users.SetTwoFactorEnabledAsync(user, true)).Succeeded.Should().BeTrue();
                    services.GetRequiredService<IAuditLog>().Record(new AuditEvent("test.create-user"));
                    return (await users.GetAuthenticatorKeyAsync(user))!;
                });
            key = AccountHost.Value(created);
        }

        var client = new FormClient(http);
        var (_, login) = await client.GetAsync(LoginUi.Login + "?ReturnUrl=%2Fdone");
        var (_, second) = await client.SubmitAsync(login, ("UserName", "alice"), ("Password", IdentityHost.Password));
        second.Should().Contain("Second factor").And.NotContain(LoginUi.SignInFailed);
        client.Cookies.Should().NotContainKey(Browser.Application);

        var (redirect, _) = await client.SubmitAsync(second, ("Code", Totp.Code(key)));
        redirect.StatusCode.Should().Be(HttpStatusCode.Found);
        redirect.Headers.Location!.OriginalString.Should().Be("/done");
        client.Cookies.Should().ContainKey(Browser.Application);
    }
}
