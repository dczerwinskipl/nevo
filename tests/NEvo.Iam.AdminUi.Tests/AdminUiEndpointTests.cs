using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace NEvo.Iam.AdminUi.Tests;

/// <summary>The compiled console on a loopback Kestrel server.</summary>
public sealed partial class AdminUiEndpointTests : IAsyncLifetime
{
    private readonly HttpClient _http = new();
    private WebApplication? _app;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _http.Dispose();
        if (_app is not null)
            await _app.DisposeAsync();
    }

    [Theory]
    [InlineData("/admin", "/admin/")]
    [InlineData("admin/", "/admin/")]
    [InlineData("/tools/iam", "/tools/iam/")]
    [InlineData("/", "/")]
    [InlineData("", "/")]
    public async Task Page_FindsItsFiles_WhereverItIsMapped(string path, string root)
    {
        await StartAsync(app => app.MapNevoIamAdminUi(path));

        var page = await _http.GetStringAsync(root);

        BaseOf(page).Should().Be(root);
        var script = Script().Match(page).Groups[1].Value;
        var file = await _http.GetAsync(root + script);
        file.StatusCode.Should().Be(HttpStatusCode.OK);
        file.Content.Headers.ContentType!.MediaType.Should().Be("text/javascript");
        file.Headers.CacheControl!.ToString().Should().Contain("immutable");
    }

    [Fact]
    public async Task Page_HasThePathBaseInItsAddress_BehindAProxy()
    {
        await StartAsync(app =>
        {
            app.UsePathBase("/company");
            app.UseRouting();
            app.MapNevoIamAdminUi();
        });

        BaseOf(await _http.GetStringAsync("/company/admin/users")).Should().Be("/company/admin/");
    }

    [Fact]
    public async Task Page_AnswersForItsOwnRoutes_ButNotForAFileThatIsGone()
    {
        await StartAsync(app => app.MapNevoIamAdminUi());

        (await _http.GetAsync("/admin/roles/sales")).Content.Headers.ContentType!.MediaType.Should().Be("text/html");
        (await _http.GetAsync("/admin")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _http.GetAsync("/admin/assets/index-old.js")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/admin")]
    [InlineData("/admin/index.html")]
    [InlineData("/admin/users")]
    public async Task Page_CannotBeFramedByAnotherSite_AndIsAskedForAgain(string address)
    {
        await StartAsync(app => app.MapNevoIamAdminUi());

        var response = await _http.GetAsync(address);

        response.Headers.GetValues("Content-Security-Policy").Should().Equal("frame-ancestors 'self'");
        response.Headers.CacheControl!.NoCache.Should().BeTrue();
    }

    [Fact]
    public async Task Page_KeepsThePolicyOfTheHost()
    {
        await StartAsync(app =>
        {
            app.Use((context, next) =>
            {
                context.Response.Headers.ContentSecurityPolicy = "object-src 'none'";
                return next(context);
            });
            app.MapNevoIamAdminUi();
        });

        var response = await _http.GetAsync("/admin");

        response.Headers.GetValues("Content-Security-Policy").Should().Equal("object-src 'none'", "frame-ancestors 'self'");
    }

    [Fact]
    public async Task Configuration_IsWhatTheHostSays()
    {
        await StartAsync(app =>
        {
            app.MapNevoIamAdminUi();
            app.MapNevoIamAdminUi("/other", options =>
            {
                options.Authority = "https://iam.example";
                options.ClientId = "company-console";
                options.ApiBasePath = "/api/iam";
            });
        });

        (await _http.GetFromJsonAsync<Configuration>("/admin/config.json")).Should().Be(new Configuration(null, "iam-admin", "/iam"));
        (await _http.GetFromJsonAsync<Configuration>("/other/config.json"))
            .Should().Be(new Configuration("https://iam.example", "company-console", "/api/iam"));
    }

    [Theory]
    [InlineData("/iam/", "/iam")]
    [InlineData("/api/iam/", "/api/iam")]
    [InlineData("/", "")]
    public async Task Configuration_HasThePathOfTheApi_WithoutASlashAtTheEnd(string configured, string answered)
    {
        await StartAsync(app => app.MapNevoIamAdminUi(configure: options => options.ApiBasePath = configured));

        (await _http.GetFromJsonAsync<Configuration>("/admin/config.json"))!.ApiBasePath.Should().Be(answered);
    }

    [Theory]
    [InlineData("")]
    [InlineData("iam")]
    [InlineData("https://iam.example/iam")]
    [InlineData("/iam?tenant=1")]
    [InlineData("/iam#roles")]
    [InlineData("//other.example/iam")]
    [InlineData("/api//iam")]
    [InlineData("/iam//")]
    public async Task Start_RefusesWhatIsNoPathOfTheApi(string configured)
    {
        await using var app = WebApplication.CreateBuilder().Build();

        var map = () => app.MapNevoIamAdminUi(configure: options => options.ApiBasePath = configured);

        map.Should().Throw<ArgumentException>().WithMessage($"*ApiBasePath*'{configured}'*");
    }

    // The files are the ones built once; only config.json tells the two consoles apart.
    [Fact]
    public async Task Page_IsTheSame_WhereverTheApiIs()
    {
        await StartAsync(app =>
        {
            app.MapNevoIamAdminUi();
            app.MapNevoIamAdminUi("/other", options => options.ApiBasePath = "/api/iam");
        });

        var page = await _http.GetStringAsync("/admin/");
        var other = await _http.GetStringAsync("/other/");
        other.Should().Be(page.Replace("/admin/", "/other/"));
        var script = Script().Match(page).Groups[1].Value;
        (await _http.GetByteArrayAsync("/other/" + script)).Should().Equal(await _http.GetByteArrayAsync("/admin/" + script));
    }

    [Fact]
    public async Task Root_LeavesTheAddressesOfTheHostAlone()
    {
        await StartAsync(app =>
        {
            app.MapNevoIamAdminUi("/");
            app.MapGet("/iam/me", () => Results.Text("the API"));
        });

        (await _http.GetStringAsync("/iam/me")).Should().Be("the API");
        BaseOf(await _http.GetStringAsync("/users")).Should().Be("/");
    }

    private async Task StartAsync(Action<WebApplication> map)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _app = builder.Build();
        map(_app);
        await _app.StartAsync();
        _http.BaseAddress = new Uri(_app.Urls.Single());
    }

    private static string BaseOf(string page) => Base().Match(page).Groups[1].Value;

    [GeneratedRegex("<base href=\"([^\"]*)\"")]
    private static partial Regex Base();

    [GeneratedRegex("<script[^>]* src=\"\\./([^\"]+)\"")]
    private static partial Regex Script();

    private sealed record Configuration(string? Authority, string ClientId, string ApiBasePath);
}
