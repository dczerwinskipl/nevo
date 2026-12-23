using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using FluentAssertions;
using LanguageExt;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using Xunit;

namespace NEvo.Web.Authorization.Tests.Http;

/// <summary>Runs the real ASP.NET Core pipeline on a loopback Kestrel server (no TestHost package in the repo).</summary>
public class HttpPipelineTests
{
    private sealed class HeaderAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Sub", out var sub))
                return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([new Claim("sub", sub.ToString())], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    private sealed class Probe
    {
        public int Executions;
    }

    private static async Task<(WebApplication App, HttpClient Client, Probe Probe)> StartAsync(Func<Either<Exception, AccessSource>> access)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>("test", null);
        builder.Services.AddSingleton<IAccessProvider>(new StubAccessProvider(access));
        builder.Services.AddNevoAuthorization(b => b.AddPermission<ExportReportsPermission>().AddHttpIdentity());

        var probe = new Probe();
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/export", () =>
        {
            Interlocked.Increment(ref probe.Executions);
            return "ok";
        }).RequirePermission<ExportReportsPermission>();
        await app.StartAsync();

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return (app, new HttpClient { BaseAddress = new Uri(address) }, probe);
    }

    private static Either<Exception, AccessSource> Grant()
        => new AccessSource([], [], [new Grant(ExportReportsPermission.Descriptor.Id, new Dictionary<string, ScopeConstraint>())], "r");

    private static Task<HttpResponseMessage> Get(HttpClient client, bool authenticated = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/export");
        if (authenticated)
            request.Headers.Add("X-Sub", "u1");
        return client.SendAsync(request);
    }

    [Fact]
    public async Task Granted_request_returns_200_and_runs_the_endpoint()
    {
        var (app, client, probe) = await StartAsync(Grant);
        await using var _ = app;
        using var __ = client;
        (await Get(client)).StatusCode.Should().Be(HttpStatusCode.OK);
        probe.Executions.Should().Be(1);
    }

    [Fact]
    public async Task Denied_request_returns_403_without_running_the_endpoint()
    {
        var (app, client, probe) = await StartAsync(() => new AccessSource([], [], [], "r"));
        await using var _ = app;
        using var __ = client;
        (await Get(client)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        probe.Executions.Should().Be(0);
    }

    [Fact]
    public async Task Unauthenticated_request_never_reaches_the_endpoint()
    {
        var (app, client, probe) = await StartAsync(Grant);
        await using var _ = app;
        using var __ = client;
        var response = await Get(client, authenticated: false);
        response.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
        probe.Executions.Should().Be(0);
    }

    [Fact]
    public async Task Provider_failure_is_a_failed_response_and_never_runs_the_endpoint()
    {
        var (app, client, probe) = await StartAsync(() => new AccessResolutionException(AccessResolutionFailure.ProviderUnavailable, "down"));
        await using var _ = app;
        using var __ = client;
        var response = await Get(client);
        ((int)response.StatusCode).Should().BeGreaterThanOrEqualTo(500);
        probe.Executions.Should().Be(0);
    }

    private sealed class HostPolicyProvider : IAuthorizationPolicyProvider
    {
        public Task<AuthorizationPolicy> GetDefaultPolicyAsync() => Task.FromResult(new AuthorizationPolicyBuilder().RequireAssertion(_ => true).Build());

        public Task<AuthorizationPolicy?> GetFallbackPolicyAsync() => Task.FromResult<AuthorizationPolicy?>(null);

        public Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
            => Task.FromResult<AuthorizationPolicy?>(policyName == "host-policy" ? new AuthorizationPolicyBuilder().RequireAssertion(_ => true).Build() : null);
    }

    [Fact]
    public async Task Host_policy_provider_registered_before_AddHttpIdentity_keeps_resolving_its_policies()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IAuthorizationPolicyProvider, HostPolicyProvider>();
        services.AddSingleton<IAccessProvider>(new StubAccessProvider(Grant));
        services.AddNevoAuthorization(b => b.AddPermission<ExportReportsPermission>().AddHttpIdentity());
        using var provider = services.BuildServiceProvider();

        var policies = provider.GetRequiredService<IAuthorizationPolicyProvider>();
        (await policies.GetPolicyAsync("host-policy")).Should().NotBeNull();
        (await policies.GetPolicyAsync("nevo:perm:reports.export")).Should().NotBeNull();
        (await policies.GetPolicyAsync("other")).Should().BeNull();
    }

    [Fact]
    public async Task Standard_setup_keeps_named_policies_from_AuthorizationOptions()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(o => o.AddPolicy("named", p => p.RequireAssertion(_ => true)));
        services.AddSingleton<IAccessProvider>(new StubAccessProvider(Grant));
        services.AddNevoAuthorization(b => b.AddPermission<ExportReportsPermission>().AddHttpIdentity());
        using var provider = services.BuildServiceProvider();

        var policies = provider.GetRequiredService<IAuthorizationPolicyProvider>();
        (await policies.GetPolicyAsync("named")).Should().NotBeNull();
    }

    private sealed class DisposableHostPolicyProvider : IAuthorizationPolicyProvider, IDisposable
    {
        public static int Disposed;

        public Task<AuthorizationPolicy> GetDefaultPolicyAsync() => Task.FromResult(new AuthorizationPolicyBuilder().RequireAssertion(_ => true).Build());

        public Task<AuthorizationPolicy?> GetFallbackPolicyAsync() => Task.FromResult<AuthorizationPolicy?>(null);

        public Task<AuthorizationPolicy?> GetPolicyAsync(string policyName) => Task.FromResult<AuthorizationPolicy?>(null);

        public void Dispose() => Interlocked.Increment(ref Disposed);
    }

    [Fact]
    public void Container_still_disposes_a_host_policy_provider_registered_by_type_or_factory()
    {
        foreach (var byFactory in new[] { false, true })
        {
            DisposableHostPolicyProvider.Disposed = 0;
            var services = new ServiceCollection();
            services.AddLogging();
            if (byFactory)
                services.AddSingleton<IAuthorizationPolicyProvider>(_ => new DisposableHostPolicyProvider());
            else
                services.AddSingleton<IAuthorizationPolicyProvider, DisposableHostPolicyProvider>();
            services.AddSingleton<IAccessProvider>(new StubAccessProvider(Grant));
            services.AddNevoAuthorization(b => b.AddPermission<ExportReportsPermission>().AddHttpIdentity());

            var provider = services.BuildServiceProvider();
            provider.GetRequiredService<IAuthorizationPolicyProvider>();
            provider.Dispose();

            DisposableHostPolicyProvider.Disposed.Should().Be(1);
        }
    }

    [Fact]
    public void Host_owned_policy_provider_instance_is_not_disposed_by_the_container()
    {
        DisposableHostPolicyProvider.Disposed = 0;
        var instance = new DisposableHostPolicyProvider();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IAuthorizationPolicyProvider>(instance);
        services.AddSingleton<IAccessProvider>(new StubAccessProvider(Grant));
        services.AddNevoAuthorization(b => b.AddPermission<ExportReportsPermission>().AddHttpIdentity());

        var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IAuthorizationPolicyProvider>();
        provider.Dispose();

        DisposableHostPolicyProvider.Disposed.Should().Be(0);
    }
}
