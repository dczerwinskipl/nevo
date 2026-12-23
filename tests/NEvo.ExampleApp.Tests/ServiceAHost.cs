extern alias ServiceA;

using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
/// Starts the ServiceA example host exactly as its launch profile does (one configuration key, <c>Authorization:Mode</c>) on a SQLite file
/// database. Tokens are signed with a test key configured the way <c>dotnet user-jwts</c> configures the host, so real JWT validation runs.
/// </summary>
public sealed class ServiceAHost : WebApplicationFactory<ServiceA::Program>
{
    public const string UserJwtsIssuer = "dotnet-user-jwts";
    public const string Audience = "http://localhost:7205";   // ValidAudiences of appsettings.Development.json

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nevo-servicea-{Guid.NewGuid():N}.db");
    private readonly byte[] _signingKey = RandomNumberGenerator.GetBytes(32);

    public ServiceAHost(string mode)
    {
        Mode = mode;
    }

    public string Mode { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Authorization:Mode", Mode);
        builder.UseSetting("ConnectionStrings:ServiceASql", "Server=unused;Database=unused");   // required by the SQL Server registration, replaced below
        builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Issuer", UserJwtsIssuer);
        builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Value", Convert.ToBase64String(_signingKey));
        builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Length", "32");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<ExampleDbContext>>();
            services.RemoveAll(typeof(IDbContextOptionsConfiguration<ExampleDbContext>));
            services.RemoveAll<ExampleDbContext>();
            services.RemoveAll(typeof(IDbContextPool<ExampleDbContext>));         // Aspire registers a pooled context
            services.RemoveAll(typeof(IScopedDbContextLease<ExampleDbContext>));
            services.RemoveAll<IHostedService>();   // the SQL Server migration worker; the schema is created below
            services.AddDbContext<ExampleDbContext>(o => o.UseSqlite($"Data Source={_path};Default Timeout=10;Pooling=False"));
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExampleDbContext>();
        db.Database.EnsureCreated();
        db.Invoices.AddRange(Seed.Invoices());
        db.SaveChanges();
        return host;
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

    /// <summary>The accountant's token for this mode: claims-roles carries the role; local-roles needs only <c>sub</c> (config assigns the role).</summary>
    public string AccountantToken() => Mode == "claims-roles" ? Token("anna", AccountantRoleClaim) : Token("anna");

    /// <summary>A caller who may update in both A and B (a scoped claim; or an extra configured assignment of <c>mover</c>).</summary>
    public string MoverToken() => Mode == "claims-roles"
        ? Token("mover", $"accountant;company={Companies.A},{Companies.B}")
        : Token("mover");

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
            SqliteConnection.ClearAllPools();
            foreach (var file in new[] { _path, _path + "-wal", _path + "-shm", _path + "-journal" })
            {
                try { File.Delete(file); } catch (IOException) { }
            }
        }
    }
}
