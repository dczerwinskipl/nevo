using System.Net;
using LanguageExt;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Iam.Guards;
using NEvo.Iam.Identity.Clients;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore.Models;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NEvo.Iam.Identity.Tests;

/// <summary>Architecture §7b T2, T4, T8, T9, T30 and the real-server rows of audit A22, on a SQLite file database.</summary>
public sealed class PersistenceTests
{
    private static OpenIddictEntityFrameworkCoreApplication? Application(IdentityHost host, string clientId)
        => host.Read(db => db.Set<OpenIddictEntityFrameworkCoreApplication>().AsNoTracking().SingleOrDefault(a => a.ClientId == clientId));

    private static Task<TokenResponse> CredentialsAsync(IdentityHost host, string clientId, string secret)
        => host.TokenAsync(("grant_type", "client_credentials"), ("client_id", clientId), ("client_secret", secret));

    private static ClientRegistration Reports => new("reports", "Reports")
    {
        Secret = "first-secret-value",
        GrantTypes = ["client_credentials"]
    };

    private static async Task<T> InRegistrations<T>(IdentityHost host, Func<IamClientRegistrations, Task<T>> work)
    {
        await using var scope = host.Scope();
        return await work(scope.ServiceProvider.GetRequiredService<IamClientRegistrations>());
    }

    [Fact]
    public async Task T2_RegisteringAndRotatingAClientPersistsItWithItsAuditRecords()
    {
        await using var host = await IdentityHost.StartAsync();

        IdentityHost.Ok(await InRegistrations(host, c => c.RegisterAsync(Reports, default)));
        var registered = Application(host, "reports")!;
        IdentityHost.Ok(await InRegistrations(host, c => c.RotateSecretAsync("reports", "second-secret-value", default)));
        IdentityHost.Ok(await InRegistrations(host, c => c.UpdateRedirectUrisAsync(IdentityHost.WebClient, [new Uri("https://client.test/other")], default)));

        Application(host, "reports")!.ClientSecret.Should().NotBe(registered.ClientSecret);
        Application(host, IdentityHost.WebClient)!.RedirectUris.Should().Contain("https://client.test/other");
        (await CredentialsAsync(host, "reports", "second-secret-value")).Status.Should().Be(HttpStatusCode.OK);
        (await CredentialsAsync(host, "reports", "first-secret-value")).Error.Should().Be("invalid_client");

        var records = host.Audits().Where(a => a.Action.StartsWith("client.", StringComparison.Ordinal)).ToList();
        records.Where(a => a.Target == "reports").Select(a => a.Action).Should().BeEquivalentTo("client.registered", "client.secret-rotated");
        records.Should().Contain(a => a.Action == "client.redirect-uris-changed" && a.Target == IdentityHost.WebClient);
        string.Join(" ", records.Select(r => System.Text.Json.JsonSerializer.Serialize(r))).Should().NotContain("secret-value");
    }

    [Fact]
    public async Task T4_AFaultingSuccessAuditRollsTheClientChangeBack()
    {
        await using var host = await IdentityHost.StartAsync();

        host.Spy.FailAuditInserts();
        (await InRegistrations(host, c => c.RegisterAsync(Reports, default))).IsLeft.Should().BeTrue();
        Application(host, "reports").Should().BeNull();

        var before = Application(host, IdentityHost.ServiceClient)!;
        host.Spy.FailAuditInserts();
        (await InRegistrations(host, c => c.RotateSecretAsync(IdentityHost.ServiceClient, "another-secret-value", default))).IsLeft.Should().BeTrue();
        host.Spy.FailAuditInserts();
        (await InRegistrations(host, c => c.UpdateRedirectUrisAsync(IdentityHost.WebClient, [new Uri("https://evil.test/")], default)))
            .IsLeft.Should().BeTrue();

        Application(host, IdentityHost.ServiceClient)!.ClientSecret.Should().Be(before.ClientSecret);
        Application(host, IdentityHost.WebClient)!.RedirectUris.Should().NotContain("evil");
        host.Audits().Should().NotContain(a => a.Outcome == AuditOutcome.Succeeded
                                               && (a.Target == "reports" || a.Action == "client.secret-rotated" || a.Action == "client.redirect-uris-changed"));
    }

    [Fact]
    public async Task T8_IdentityAndOpenIddictSavesCommitOnceWithTheOperation()
    {
        await using var host = await IdentityHost.StartAsync();

        IdentityHost.Ok(await host.Operation(s => InnerSaves(s, "bob")));

        host.Spy.Commits.Should().Be(1);
        host.Read(db => db.Set<IamUser>().Count(u => u.UserName == "bob")).Should().Be(1);
        Application(host, "app-bob").Should().NotBeNull();

        host.Spy.Clear();
        var failed = await host.Operation(async s =>
        {
            await InnerSaves(s, "carol");
            throw new InvalidOperationException("Injected fault after the inner saves.");
        });

        failed.IsLeft.Should().BeTrue();
        host.Read(db => db.Set<IamUser>().Count(u => u.UserName == "carol")).Should().Be(0);
        Application(host, "app-carol").Should().BeNull();
        host.Tokens().Should().NotContain(t => t.Subject == "carol");

        static async Task InnerSaves(IServiceProvider services, string name)
        {
            var user = new IamUser(name);
            (await services.GetRequiredService<UserManager<IamUser>>().CreateAsync(user, IdentityHost.Password)).Succeeded.Should().BeTrue();
            (await services.GetRequiredService<UserManager<IamUser>>().AddClaimAsync(user, new("department", "sales"))).Succeeded.Should().BeTrue();
            await services.GetRequiredService<IOpenIddictApplicationManager>().CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = $"app-{name}",
                ClientType = ClientTypes.Public
            });
            await services.GetRequiredService<IOpenIddictTokenManager>().CreateAsync(new OpenIddictTokenDescriptor
            {
                Subject = name,
                Status = Statuses.Valid,
                Type = "refresh_token"
            });
        }
    }

    [Fact]
    public async Task T9_WritesOutsideAnOperationAndStoreOwnedCommitsAreRejected()
    {
        await using var host = await IdentityHost.StartAsync();
        var alice = await host.CreateUserAsync("alice");
        host.Spy.Clear();

        await using (var scope = host.Scope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IamUser>>();
            var user = (await users.FindByIdAsync(alice.Id))!;
            user.PhoneNumber = "123";
            var update = () => users.UpdateAsync(user);
            await update.Should().ThrowAsync<AuditOperationRequiredException>();
        }

        host.Spy.Writes("IamUsers").Should().BeEmpty();
        host.User(alice.Id)!.PhoneNumber.Should().BeNull();

        var committed = await host.Operation(async s =>
        {
            var users = s.GetRequiredService<UserManager<IamUser>>();
            var user = (await users.FindByIdAsync(alice.Id))!;
            user.PhoneNumber = "123";
            (await users.UpdateAsync(user)).Succeeded.Should().BeTrue();
            await s.GetRequiredService<IamDbContext>().Database.CurrentTransaction!.CommitAsync();
        });

        committed.IsLeft.Should().BeTrue();
        host.User(alice.Id)!.PhoneNumber.Should().BeNull();
    }

    /// <summary>
    /// A22: under the protocol scope opened by the real token endpoint pipeline, a tracked save of an account is rejected in
    /// SavingChanges; T30: protocol revocation succeeds while set-based DML on users and tokens is rejected.
    /// </summary>
    [Fact]
    public async Task T30_InsideATokenRequestOnlyProtocolStateIsWritable()
    {
        var probe = new TokenRequestProbe();
        await using var host = await IdentityHost.StartAsync(services: services => services.AddOpenIddict().AddServer(server =>
            server.AddEventHandler<OpenIddictServerEvents.HandleTokenRequestContext>(handler => handler
                .UseInlineHandler(context => new ValueTask(probe.RunAsync(
                    Microsoft.AspNetCore.OpenIddictServerAspNetCoreHelpers.GetHttpRequest(context.Transaction)!.HttpContext.RequestServices)))
                .SetOrder(int.MinValue + 100_000))));
        var alice = await host.CreateUserAsync("alice");
        (await host.ClientCredentialsAsync()).Status.Should().Be(HttpStatusCode.OK);
        var stamp = host.User(alice.Id)!.SecurityStamp;
        var tokenId = host.Tokens().Single().Id!;
        var rejected = new List<Exception>();

        probe.Work = async services =>
        {
            IamProtocolScope.IsActive.Should().BeTrue();
            var db = services.GetRequiredService<IamDbContext>();

            // The protocol operation itself, through OpenIddict's manager and NEvo's store.
            var tokens = services.GetRequiredService<IOpenIddictTokenManager>();
            (await tokens.TryRevokeAsync((await tokens.FindByIdAsync(tokenId))!)).Should().BeTrue();

            for (var execution = 0; execution < 2; execution++)
            {
                await Reject(() => db.Set<IamUser>().ExecuteUpdateAsync(u => u.SetProperty(x => x.SecurityStamp, "bulk")));
                await Reject(() => db.Set<OpenIddictEntityFrameworkCoreToken>().ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, Statuses.Valid)));
                await Reject(() => db.Set<OpenIddictEntityFrameworkCoreToken>()
                    .TagWith(IamProtocolOperation.TagFor("token-revoke", "OpenIddictTokens"))
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, Statuses.Valid)));
            }

            var user = await db.Set<IamUser>().SingleAsync(u => u.Id == alice.Id);
            user.SecurityStamp = "tracked";
            user.AccessFailedCount = 5;
            await Reject(() => db.SaveChangesAsync());
            db.Entry(user).State = EntityState.Detached;

            async Task Reject(Func<Task<int>> write)
            {
                try
                {
                    await write();
                }
                catch (Exception exception)
                {
                    rejected.Add(exception);
                }
            }
        };
        host.Spy.Clear();

        var response = await host.ClientCredentialsAsync();

        response.Status.Should().Be(HttpStatusCode.OK, response.Body.ToString());
        probe.Failure.Should().BeNull();
        rejected.Should().HaveCount(7).And.AllBeOfType<AuditOperationRequiredException>();
        host.Spy.Writes("IamUsers").Should().BeEmpty();
        host.Spy.Bulk().Should().BeEmpty();
        host.User(alice.Id)!.SecurityStamp.Should().Be(stamp);
        host.User(alice.Id)!.AccessFailedCount.Should().Be(0);
        host.Tokens().Single(t => t.Id == tokenId).Status.Should().Be(Statuses.Revoked);
    }

    private sealed class TokenRequestProbe
    {
        public Func<IServiceProvider, Task>? Work { get; set; }

        public Exception? Failure { get; private set; }

        public async Task RunAsync(IServiceProvider services)
        {
            if (Work is null)
                return;
            try
            {
                await Work(services);
            }
            catch (Exception exception)
            {
                Failure = exception;
            }
        }
    }
}

/// <summary>Architecture §7b T7, rows 1–2: the Identity and OpenIddict stores live on IamDbContext only.</summary>
public sealed class RejectedConfigurationTests
{
    private sealed class OtherDbContext(DbContextOptions<OtherDbContext> options) : IdentityUserContext<IamUser>(options);

    private sealed class CustomUserStore(OtherDbContext context) : UserOnlyStore<IamUser, OtherDbContext, string>(context);

    private static void Other(IServiceCollection services)
        => services.AddDbContext<OtherDbContext>(o => o.UseSqlite("Data Source=:memory:"));

    private static async Task ShouldReject(string cause, Action<IServiceCollection>? after = null, Action<IServiceCollection>? before = null)
    {
        await using var host = await IdentityHost.StartAsync(services: after, servicesBeforeIdentity: before, start: false);

        var start = () => host.App.StartAsync();

        (await start.Should().ThrowAsync<IamPersistenceConfigurationException>()).Which.Message.Should().Contain(cause);
    }

    [Fact]
    public Task IdentityStoresOfAnotherContextRegisteredBefore()
        => ShouldReject("[1]", before: services =>
        {
            Other(services);
            services.AddIdentityCore<IamUser>().AddEntityFrameworkStores<OtherDbContext>();
        });

    [Fact]
    public Task ACustomUserStoreRegisteredAfter()
        => ShouldReject("[1]", after: services =>
        {
            Other(services);
            services.AddScoped<IUserStore<IamUser>, CustomUserStore>();
        });

    [Fact]
    public Task OpenIddictStoresOnAnotherContext()
        => ShouldReject("[2]", after: services =>
        {
            Other(services);
            services.AddOpenIddict().AddCore(core => core.UseEntityFrameworkCore().UseDbContext<OtherDbContext>());
        });

    [Fact]
    public Task TheHostCallingUseEntityFrameworkCoreAgain()
        => ShouldReject("[2]", after: services => services.AddOpenIddict().AddCore(core => core.UseEntityFrameworkCore()));

    [Fact]
    public Task OpenIddictQuartzIntegration()
        => ShouldReject("Quartz", after: services => services.AddSingleton<global::OpenIddict.Quartz.FakeQuartzJob>());
}
