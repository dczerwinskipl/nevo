using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Options;

namespace NEvo.Iam.Identity.Tests;

/// <summary>The three ways to choose the look of the login pages: the default, its brand and a custom template.</summary>
public sealed class LoginAppearanceTests : IDisposable
{
    private const string Page = """<main data-look="contoso"></main><script type="application/json" id="nevo-iam-screen">{{screen}}</script>""";

    private readonly string _directory = Directory.CreateTempSubdirectory("nevo-login-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task WithoutSettingsThePagesAreTheEmbeddedOnes()
    {
        await using var host = await IdentityHost.StartAsync(seed: false);

        var html = await BodyAsync(host, IamLoginPaths.Login);

        var brand = LoginPage.Read(html).Model.GetProperty("brand");
        brand.GetProperty("name").GetString().Should().Be("nevo Identity");
        brand.TryGetProperty("logo", out _).Should().BeFalse();
        brand.TryGetProperty("color", out _).Should().BeFalse();
        html.Should().Contain("""<base href="/_nevo/login/" />""").And.NotContain("{{");
        foreach (System.Text.RegularExpressions.Match file in System.Text.RegularExpressions.Regex.Matches(html, "\"\\./(assets/[^\"]+)\""))
            (await host.GetAsync("/_nevo/login/" + file.Groups[1].Value)).StatusCode.Should().Be(HttpStatusCode.OK, file.Value);
        (await host.GetAsync("/_nevo/login/assets/none.js")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await host.GetAsync("/_nevo/login-template/index.html")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await host.GetAsync("/_nevo/login-logo/light")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(IamLoginPaths.Login)]
    [InlineData(IamLoginPaths.ResetPassword + "?userId=nobody&token=secret")]
    public async Task ThePagesCannotBeFramedAndKeepTheirAddress(string path)
    {
        await using var host = await IdentityHost.StartAsync(pipeline: app => app.Use((context, next) =>
        {
            context.Response.Headers.ContentSecurityPolicy = "img-src 'self'";
            return next(context);
        }));

        var response = await host.Client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.GetValues("Content-Security-Policy").Should().Equal("img-src 'self'", "frame-ancestors 'self'");
        response.Headers.GetValues("Referrer-Policy").Should().Equal("strict-origin");
    }

    [Fact]
    public async Task TheBrandReachesThePage()
    {
        var logo = Write("logo.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");
        await using var host = await IdentityHost.StartAsync(seed: false, settings:
        [
            (Setting("Name"), "Contoso </script><b>"), (Setting("Color"), "#0f766e"), (Setting("Logo"), logo)
        ]);

        var brand = LoginPage.Read(await BodyAsync(host, IamLoginPaths.Login)).Model.GetProperty("brand");

        brand.GetProperty("name").GetString().Should().Be("Contoso </script><b>", "the model cannot close its script element");
        brand.GetProperty("color").GetString().Should().Be("#0f766e");
        foreach (var theme in new[] { "light", "dark" })
        {
            var response = await host.GetAsync(brand.GetProperty("logo").GetProperty(theme).GetString()!);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            response.Content.Headers.ContentType!.MediaType.Should().Be("image/svg+xml");
        }
    }

    [Fact]
    public async Task ACustomTemplateDrawsItsScreensAndTheDefaultDrawsTheOthers()
    {
        Template("""{ "contract": 1, "screens": ["login"] }""");
        Write("login.css", "main {}");
        await using var host = await IdentityHost.StartAsync(seed: false, settings: [(Setting("Template"), _directory), (Setting("Name"), "Contoso")]);

        var login = await BodyAsync(host, IamLoginPaths.Login + "?ReturnUrl=%2F%7B%7Bscreen%7D%7D");
        var forgot = await BodyAsync(host, IamLoginPaths.ForgotPassword);

        login.Should().Contain("data-look=\"contoso\"");
        LoginPage.Read(login).Model.GetProperty("hidden").GetProperty("ReturnUrl").GetString().Should().Be("/{{screen}}");
        forgot.Should().NotContain("data-look").And.Contain("/_nevo/login/");
        LoginPage.Read(forgot).Model.GetProperty("brand").GetProperty("name").GetString().Should().Be("Contoso");
        (await host.GetAsync("/_nevo/login-template/login.css")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await host.GetAsync("/_nevo/login-template/..%2F..%2Fsecret")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("Color", "teal", "Color")]
    [InlineData("Name", " ", "Name")]
    [InlineData("Logo", "missing.svg", "does not exist")]
    [InlineData("Logo", "logo.txt", "SVG, PNG or WebP")]
    [InlineData("Template", "missing", "does not exist")]
    public async Task AWrongSettingFailsTheStart(string setting, string value, string message)
        => (await StartErrorAsync(setting, value)).Should().Contain("Iam:Identity:Login:" + setting).And.Contain(message);

    [Theory]
    [InlineData("""{ "contract": 2, "screens": ["login"] }""", "contract 2")]
    [InlineData("""{ "contract": 1, "screens": ["sign-in"] }""", "unknown screen 'sign-in'")]
    [InlineData("""{ "contract": 1 }""", "lists no screens")]
    [InlineData("{", "is not valid")]
    public async Task AWrongManifestFailsTheStart(string manifest, string message)
    {
        Template(manifest);

        (await StartErrorAsync("Template", _directory)).Should().Contain(message);
    }

    [Fact]
    public async Task ATemplateWithoutThePlaceOfTheModelFailsTheStart()
    {
        Template("""{ "contract": 1, "screens": ["login"] }""");
        Write("index.html", "<main></main>");

        (await StartErrorAsync("Template", _directory)).Should().Contain("{{screen}}");
    }

    private static string Setting(string name) => "Iam:Identity:Login:" + name;

    private void Template(string manifest)
    {
        Write("index.html", Page);
        Write("template.json", manifest);
    }

    private string Write(string name, string content)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static async Task<string> BodyAsync(IdentityHost host, string path)
        => await (await host.GetAsync(path)).Content.ReadAsStringAsync();

    private static async Task<string> StartErrorAsync(string setting, string value)
    {
        await using var host = await IdentityHost.StartAsync(start: false, settings: [(Setting(setting), value)]);
        var start = () => host.App.StartAsync();
        return (await start.Should().ThrowAsync<OptionsValidationException>()).Which.Message;
    }
}
