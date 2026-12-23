extern alias ServiceA;

using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ServiceA::NEvo.ExampleApp.ServiceA.Api.Database;
using ServiceA::NEvo.ExampleApp.ServiceA.Api.Invoicing;

namespace NEvo.ExampleApp.Tests;

public static class Companies
{
    // The same ids as Authorization:LocalRoles in the example's appsettings.Development.json and the walkthrough.
    public static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    public static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    public static readonly Guid C = Guid.Parse("00000000-0000-0000-0000-00000000000c");
}

public static class Seed
{
    public static readonly Guid A1 = Guid.Parse("a0000000-0000-0000-0000-000000000001");   // issued, 100
    public static readonly Guid A2 = Guid.Parse("a0000000-0000-0000-0000-000000000002");   // issued, above the approval limit
    public static readonly Guid A3 = Guid.Parse("a0000000-0000-0000-0000-000000000003");   // draft
    public static readonly Guid B1 = Guid.Parse("b0000000-0000-0000-0000-000000000001");   // draft, 200
    public static readonly Guid B2 = Guid.Parse("b0000000-0000-0000-0000-000000000002");   // issued, 300
    public static readonly Guid B3 = Guid.Parse("b0000000-0000-0000-0000-000000000003");   // draft, above the approval limit
    public static readonly Guid C1 = Guid.Parse("c0000000-0000-0000-0000-000000000001");   // other company, invisible to the accountant
    public static readonly Guid Absent = Guid.Parse("ffffffff-0000-0000-0000-000000000000");

    public static IEnumerable<Invoice> Invoices()
    {
        yield return Invoice.Seed(A1, Companies.A, "A-001", 100m, InvoiceStatus.Issued);
        yield return Invoice.Seed(A2, Companies.A, "A-002", 20_000m, InvoiceStatus.Issued);
        yield return Invoice.Seed(A3, Companies.A, "A-003", 50m, InvoiceStatus.Draft);
        yield return Invoice.Seed(B1, Companies.B, "B-001", 200m, InvoiceStatus.Draft);
        yield return Invoice.Seed(B2, Companies.B, "B-002", 300m, InvoiceStatus.Issued);
        yield return Invoice.Seed(B3, Companies.B, "B-003", 20_000m, InvoiceStatus.Draft);
        yield return Invoice.Seed(C1, Companies.C, "C-001", 75m, InvoiceStatus.Issued);
    }
}

/// <summary>
/// Starts the ServiceA example host with the environment variables of its launch profile (read from <c>launchSettings.json</c>), on SQLite.
/// <c>claims-roles</c> and <c>local-roles</c>: tokens are signed with a test key configured the way <c>dotnet user-jwts</c> configures the
/// host. <c>embedded-iam</c>: tokens come from <paramref name="identity"/>. Real JWT validation runs in every mode.
/// </summary>
public sealed class ServiceAHost(
    string mode, ExampleIdentityHost? identity = null, string? environment = null, ServiceBHost? serviceB = null, params (string Key, string Value)[] settings)
    : WebApplicationFactory<ServiceA::Program>
{
    public const string UserJwtsIssuer = "dotnet-user-jwts";
    public const string Audience = "http://localhost:7205";   // ValidAudiences of appsettings.Development.json

    private readonly SqliteTestDatabase _database = new("servicea");
    private readonly SqliteTestDatabase _iamDatabase = new("servicea-iam");
    private readonly byte[] _signingKey = RandomNumberGenerator.GetBytes(32);

    public string Mode { get; } = mode;

    /// <summary>The tables of the business database and of the IAM database.</summary>
    public (List<string> Business, List<string> Iam) Tables() => (_database.Tables(), _iamDatabase.Tables());

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var profile = ExampleRepository.LaunchProfile("NEvo.ExampleApp.ServiceA.Api", Mode);
        foreach (var (key, value) in profile)
            builder.UseSetting(key, value);
        builder.UseEnvironment(environment ?? profile["ASPNETCORE_ENVIRONMENT"]);
        builder.UseSetting("ConnectionStrings:ServiceASql", "Server=unused;Database=unused");   // required by the SQL Server registration, replaced below
        if (profile.ContainsKey("ConnectionStrings:ServiceAIam"))
            builder.UseSetting("ConnectionStrings:ServiceAIam", _iamDatabase.ConnectionString);   // a file of this test; the host migrates it itself
        if (environment is null)
        {
            builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Issuer", UserJwtsIssuer);
            builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Value", Convert.ToBase64String(_signingKey));
            builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Length", "32");
        }

        foreach (var (key, value) in settings)
            builder.UseSetting(key, value);

        builder.ConfigureTestServices(services =>
        {
            _database.Replace<ExampleDbContext>(services);
            if (identity is not null)
            {
                services.Configure<JwtBearerOptions>("NevoIdentity", o => o.BackchannelHttpHandler = identity.Handler());
                services.AddHttpClient("ServiceB/TokenClient").ConfigurePrimaryHttpMessageHandler(identity.Handler);
            }

            if (serviceB is not null)
                services.AddHttpClient("ServiceB/RestMessageDispatcher").ConfigurePrimaryHttpMessageHandler(() => serviceB.Server.CreateHandler());
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ExampleDbContext>().Database.EnsureCreated();
        return host;
    }

    /// <summary>The seeded invoices and nothing else: a host is shared by the tests of a class.</summary>
    public async Task ResetInvoicesAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExampleDbContext>();
        db.Invoices.RemoveRange(await db.Invoices.ToListAsync());
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        db.Invoices.AddRange(Seed.Invoices());
        await db.SaveChangesAsync();
    }

    public HttpClient Client(string? token)
    {
        var client = CreateClient();
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>A token as <c>dotnet user-jwts create --claim sub=... --role ...</c> issues it for this host.</summary>
    public string Token(string sub, params string[] roles) => Sign(_signingKey, UserJwtsIssuer, sub, roles);

    /// <summary>The accountant of the scenario written as a claims-roles role claim (read A,B; create/update A; approve B).</summary>
    public static string AccountantRoleClaim { get; } =
        $"accountant;company={Companies.A},{Companies.B};invoices.create:company={Companies.A};invoices.update:company={Companies.A};invoices.approve:company={Companies.B}";

    public static string Sign(byte[] key, string issuer, string sub, string[] roles, string audience = Audience, bool unsigned = false)
    {
        var claims = new Dictionary<string, object> { ["sub"] = sub };
        if (roles.Length > 0)
            claims["role"] = roles.Length == 1 ? roles[0] : roles;

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = claims,
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = unsigned ? null : new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256)
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    public byte[] ForeignKey { get; } = RandomNumberGenerator.GetBytes(32);

    public async Task<T> WithDb<T>(Func<ExampleDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ExampleDbContext>());
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _database.Dispose();
            _iamDatabase.Dispose();
        }
    }
}
