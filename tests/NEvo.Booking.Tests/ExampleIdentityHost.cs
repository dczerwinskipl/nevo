extern alias Identity;

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Identity::NEvo.Booking.Identity.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NEvo.Iam;
using NEvo.Iam.Identity;
using NEvo.Iam.Identity.Tests;

namespace NEvo.Booking.Tests;

/// <summary>
/// The example identity host in the test process: its own composition, settings files, setup and login pages, on SQLite and a test
/// server. It issues real tokens, which the APIs validate with its published keys.
/// </summary>
public sealed class ExampleIdentityHost : IAsyncDisposable
{
    public const string Issuer = "https://localhost:7204/";
    public const string Audience = "nevo-example";
    public const string RoomManagementSecret = "roommanagement-test-secret-of-more-than-32-characters";
    public const string ReservationsSecret = "reservations-test-secret-of-more-than-32-characters";
    public const string UnknownSecret = "unknown-service-test-secret-of-more-than-32-characters";
    public const string BootstrapCode = "bootstrap-enrollment-code-of-the-tests-0123456789";
    public const string Password = "Pa55word!-Long";

    private const string ProductionRedirect = "https://client.test/callback";

    private readonly SqliteTestDatabase _database = new("identity");
    private readonly string _certificates = Directory.CreateTempSubdirectory("nevo-identity-").FullName;
    private readonly SentResets _resets = new();
    private readonly WebApplication _app;

    private ExampleIdentityHost(bool development, bool defaultTokenLimit)
    {
        Development = development;
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = development ? Environments.Development : Environments.Production,
            ContentRootPath = ExampleRepository.BookingSystem("NEvo.Booking.Identity.Api")   // its real appsettings
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();

        var settings = new Dictionary<string, string?>
        {
            ["Iam:Identity:SigningCertificate:Path"] = Certificate("signing", X509KeyUsageFlags.DigitalSignature),
            ["Iam:Identity:EncryptionCertificate:Path"] = Certificate("encryption", X509KeyUsageFlags.KeyEncipherment),
            ["Iam:Identity:AccountRequestLimit"] = "1000",   // every test request has the same (absent) remote address
            ["Example:Setup:Clients:roommanagement:Secret"] = RoomManagementSecret,
            ["Example:Setup:Clients:reservations:Secret"] = ReservationsSecret,
            // A service that no receiver has granted anything.
            ["Example:Setup:Clients:unknown:Secret"] = UnknownSecret
        };
        if (!defaultTokenLimit)
            settings["Iam:Identity:TokenRequestLimit"] = "1000";
        if (!development)
        {
            // What appsettings.Development.json holds for Development, with an https client.
            settings["Iam:Bootstrap:AdministratorSubject"] = "user:admin";
            settings["Iam:Identity:Issuer"] = Issuer;
            settings["Iam:Identity:TrustedRedirectUris:0"] = ProductionRedirect;
            settings["Iam:Identity:BootstrapMfaEnrollmentCode"] = BootstrapCode;
            settings["Example:Setup:Administrator:UserName"] = "admin";
            settings["Example:Setup:Administrator:Email"] = "admin@example.test";
            settings["Example:Setup:Clients:web:RedirectUris:0"] = ProductionRedirect;
        }

        builder.Configuration.AddInMemoryCollection(settings);
        builder.AddExampleIdentity(options => options
            .UseSqlite(_database.ConnectionString)
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)));
        builder.Services.AddSingleton<IEmailSender<IamUser>>(_resets);
        _app = builder.Build();
        _app.MapDefaultEndpoints(); // as its Program.cs
        _app.UseExampleIdentity();
        RedirectUri = _app.Configuration["Iam:Identity:TrustedRedirectUris:0"]!;
    }

    public bool Development { get; }

    public string RedirectUri { get; }

    public IServiceProvider Services => _app.Services;

    /// <param name="development">False for the host as it runs outside Development.</param>
    /// <param name="defaultTokenLimit">True for the limit of token requests of a deployment; the tests ask far more often.</param>
    public static async Task<ExampleIdentityHost> StartAsync(bool development = true, bool defaultTokenLimit = false)
    {
        var host = new ExampleIdentityHost(development, defaultTokenLimit);
        await using (var db = await host.Services.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContextAsync())
            await db.Database.EnsureCreatedAsync();
        await host._app.StartAsync();
        return host;
    }

    public HttpMessageHandler Handler() => _app.GetTestServer().CreateHandler();

    public HttpClient Client() => new(Handler()) { BaseAddress = new Uri(Issuer) };

    public IdentityBrowser Browser() => new(Client(), RedirectUri);

    /// <summary>Sets the account's first password with "Forgot your password?", as the walkthrough does.</summary>
    public async Task SetPasswordAsync(string userName)
    {
        var browser = Browser();
        var (_, forgot) = await browser.GetAsync(IamLoginPaths.ForgotPassword);
        await browser.SubmitAsync(forgot, ("UserName", userName));
        _resets.Sent.TryDequeue(out var reset).Should().BeTrue("a reset message was sent");
        var (_, page) = await browser.GetAsync($"{IamLoginPaths.ResetPassword}?userId={Uri.EscapeDataString(reset.UserId)}&token={Uri.EscapeDataString(reset.Token)}");
        var (_, done) = await browser.SubmitAsync(page, ("Password", Password));
        LoginPage.Read(done).Kind.Should().Be("password-changed");
    }

    /// <summary>The administrator creates an account over the management API; its owner sets the password.</summary>
    public async Task CreateAccountAsync(string adminToken, string id)
    {
        using var client = Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var created = await client.PostAsJsonAsync("/api/iam/accounts", new { accountId = id, userName = id, email = $"{id}@example.test" });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        while (_resets.Sent.TryDequeue(out _)) { }   // CreateAccount sent one already; the page flow below asks for its own
        await SetPasswordAsync(id);
    }

    /// <summary>Signs in with the password only and obtains a token.</summary>
    public async Task<string> PasswordTokenAsync(string userName)
    {
        var browser = Browser();
        await browser.PasswordAsync(userName);
        return await browser.TokenAsync();
    }

    public async Task<string> ServiceTokenAsync(string clientId = "roommanagement", string secret = RoomManagementSecret)
    {
        using var client = Client();
        var response = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials", ["client_id"] = clientId, ["client_secret"] = secret
        }));
        return await AccessToken(response);
    }

    internal static async Task<string> AccessToken(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return JsonDocument.Parse(body).RootElement.GetProperty("access_token").GetString()!;
    }

    private string Certificate(string name, X509KeyUsageFlags usage)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN=nevo-example-{name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, critical: true));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        var path = Path.Combine(_certificates, name + ".pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pkcs12));
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        _database.Dispose();
        Directory.Delete(_certificates, recursive: true);
    }

    private sealed class SentResets : IEmailSender<IamUser>
    {
        public ConcurrentQueue<(string UserId, string Token)> Sent { get; } = new();

        public Task SendPasswordResetCodeAsync(IamUser user, string email, string resetCode)
        {
            Sent.Enqueue((user.Id, resetCode));
            return Task.CompletedTask;
        }

        public Task SendPasswordResetLinkAsync(IamUser user, string email, string resetLink) => throw new NotSupportedException();

        public Task SendConfirmationLinkAsync(IamUser user, string email, string confirmationLink) => throw new NotSupportedException();
    }
}

/// <summary>
/// One browser at an identity host: cookies, the login pages and the authorization code flow with PKCE of client <c>web</c>, which
/// needs <paramref name="redirectUri"/>. The client must neither follow redirects nor keep cookies.
/// </summary>
public sealed class IdentityBrowser(HttpClient client, string redirectUri = "", string clientId = "web")
{
    public Dictionary<string, string> Cookies { get; } = new(StringComparer.Ordinal);

    public Task<(HttpResponseMessage Response, string Body)> GetAsync(string path) => SendAsync(new HttpRequestMessage(HttpMethod.Get, path));

    /// <summary>Posts the form of <paramref name="page"/>: its hidden fields plus <paramref name="fields"/>.</summary>
    public Task<(HttpResponseMessage Response, string Body)> SubmitAsync(string page, params (string Key, string Value)[] fields)
        => SendAsync(LoginPage.Read(page).Submit(fields));

    public async Task<(HttpResponseMessage Response, string Body)> PasswordAsync(string userName)
    {
        var (_, login) = await GetAsync(IamLoginPaths.Login);
        return await SubmitAsync(login, ("UserName", userName), ("Password", ExampleIdentityHost.Password));
    }

    /// <summary>Password and the next authenticator code: the current one may have completed the enrollment, and a code is accepted once.</summary>
    public async Task TwoFactorAsync(string userName, string key)
    {
        var (_, second) = await PasswordAsync(userName);
        LoginPage.Read(second).Kind.Should().Be("two-factor");
        var (done, _) = await SubmitAsync(second, ("Code", Totp(key, stepsAhead: 1)));
        done.StatusCode.Should().Be(HttpStatusCode.Found);
    }

    /// <summary>Enrolls an authenticator on the MFA page; returns its key.</summary>
    public async Task<string> EnrollAsync(string authorizationCode = "")
    {
        var (_, start) = await GetAsync(IamLoginPaths.Mfa);
        var (_, confirm) = await SubmitAsync(start, ("AuthorizationCode", authorizationCode));
        var key = LoginPage.Read(confirm).Text("sharedKey")!.Replace(" ", "").ToUpperInvariant();
        var (_, codes) = await SubmitAsync(confirm, ("Code", Totp(key)));
        LoginPage.Read(codes).Kind.Should().Be("recovery-codes");
        return key;
    }

    /// <summary>The authorize request of the signed-in user.</summary>
    public async Task<(Uri Location, string Verifier)> AuthorizeAsync()
    {
        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var (response, body) = await GetAsync($"/connect/authorize?response_type=code&client_id={clientId}"
            + $"&redirect_uri={Uri.EscapeDataString(redirectUri)}&state=s&code_challenge={challenge}&code_challenge_method=S256");
        response.StatusCode.Should().Be(HttpStatusCode.Found, body);
        return (response.Headers.Location!, verifier);
    }

    public async Task<string> TokenAsync()
    {
        var (location, verifier) = await AuthorizeAsync();
        location.ToString().Should().StartWith(redirectUri, "the user is signed in");
        return await ExampleIdentityHost.AccessToken(await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["client_id"] = clientId, ["redirect_uri"] = redirectUri,
            ["code"] = QueryHelpers.ParseQuery(location.Query)["code"].ToString(), ["code_verifier"] = verifier
        })));
    }

    private async Task<(HttpResponseMessage, string)> SendAsync(HttpRequestMessage request)
    {
        if (Cookies.Count > 0)
            request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(c => $"{c.Key}={c.Value}")));
        var response = await client.SendAsync(request);
        foreach (var cookie in response.Headers.TryGetValues("Set-Cookie", out var written) ? written : [])
        {
            var pair = cookie.Split(';')[0].Split('=', 2);
            if (pair[1].Length == 0)
                Cookies.Remove(pair[0]);
            else
                Cookies[pair[0]] = pair[1];
        }

        return (response, await response.Content.ReadAsStringAsync());
    }

    // An authenticator application (RFC 6238); a step is 30 seconds.
    internal static string Totp(string base32Key, int stepsAhead = 0)
    {
        var bits = string.Concat(base32Key.TrimEnd('=').Select(c => Convert.ToString("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(c), 2).PadLeft(5, '0')));
        var key = Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30 + stepsAhead);
        var hash = HMACSHA1.HashData(key, counter);
        var value = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0x0f)) & 0x7fffffff;
        return (value % 1_000_000).ToString("D6");
    }
}
