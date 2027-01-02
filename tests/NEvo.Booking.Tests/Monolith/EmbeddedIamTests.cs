using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Iam;

namespace NEvo.Booking.Tests.Monolith;

/// <summary>The scenarios of authorization in <c>embedded-iam</c>.</summary>
public sealed class EmbeddedIamAuthorizationTests : AuthorizationScenarios
{
    protected override Task<IBookingSystem> StartAsync(IReadOnlyList<User> users) =>
        Task.FromResult<IBookingSystem>(new MonolithSystem(users));

    [Fact]
    public async Task MyRights_OfTheAdministrator_AreForAllHotels()
    {
        // Arrange
        var admin = new User("admin", null);
        string[][] permissions =
        [
            ["rooms.read", "rooms.manage", "hotels.manage"],
            ["availability.read", "maintenance.manage"],
            ["reservations.read", "reservations.manage"]
        ];

        // Act & Assert
        foreach (var ((module, path), expected) in MyRights.Zip(permissions))
        {
            var rights = await RightsAsync(System.Client(module, System.Token(module, admin)), path);

            rights.Select(right => right.Permission).Should().Equal(expected);
            rights.Should().OnlyContain(right => right.AllHotels && right.Hotels.Length == 0);
        }
    }

    [Fact]
    public async Task Api_RoleClaimInAToken_GrantsNothing()
    {
        // Arrange
        // A correctly signed token of a user without a role, which claims one.
        var monolith = (MonolithSystem)System;
        var client = monolith.ClientWith(monolith.TokenWithClaimedRoles(Users.Nobody.Name, $"hotel-manager;hotel={Hotels.A}"));

        // Act & Assert
        (await client.GetAsync("/api/room-management/rooms")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}

/// <summary>
/// The walkthrough of embedded IAM, with the tokens of the identity host: the bootstrap administrator creates the accounts there and
/// gives access through the IAM endpoints of the monolith. Nothing is written to a database directly.
/// </summary>
public sealed class EmbeddedIamTests : IAsyncLifetime
{
    private const string SwaggerRedirect = "http://localhost:7210/api/swagger/oauth2-redirect.html";

    private static readonly Days Stay = new(10, 15);

    private ExampleIdentityHost _identity = default!;
    private MonolithSystem _monolith = default!;
    private HttpClient _admin = default!;

    public async Task InitializeAsync()
    {
        _identity = await ExampleIdentityHost.StartAsync();
        _monolith = new MonolithSystem([]) { Identity = _identity };
        await _identity.SetPasswordAsync("admin");
        var adminToken = await _identity.PasswordTokenAsync("admin");
        _admin = _monolith.ClientWith(adminToken);
        foreach (var user in new[] { "maria", "rafal", "second" })
            await _identity.CreateAccountAsync(adminToken, user);
    }

    public async Task DisposeAsync()
    {
        await ((IAsyncDisposable)_monolith).DisposeAsync();
        await _identity.DisposeAsync();
    }

    private async Task<HttpClient> SignedInAsync(string user) => _monolith.ClientWith(await _identity.PasswordTokenAsync(user));

    private static Task<HttpResponseMessage> AssignAsync(HttpClient client, string user, string role, params Guid[] hotels) =>
        client.PostAsJsonAsync("/api/iam/assignments", new
        {
            subject = new { kind = "user", id = user },
            roleId = role,
            scope = hotels.Length == 0
                ? new { dimensions = (object)new { } }
                : new { dimensions = (object)new { hotel = new { values = hotels, unrestricted = false } } }
        });

    [Fact]
    public async Task Assignment_ByTheAdministrator_LetsTheStaffWork()
    {
        // Act & Assert
        await (await AssignAsync(_admin, "maria", "hotel-manager", Hotels.A)).ShouldBeOkAsync();
        await (await AssignAsync(_admin, "rafal", "reception", Hotels.A)).ShouldBeOkAsync();
        var maria = await SignedInAsync("maria");
        var rafal = await SignedInAsync("rafal");

        var roomId = await maria.RegisteredAsync(Hotels.A, "101");
        var reservationId = await rafal.ReservedAsync(Hotels.A, roomId, Stay);

        await (await rafal.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        (await rafal.RegisterAsync(Guid.NewGuid(), Hotels.A, "102")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await rafal.GetAsync("/api/iam/roles")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await AssignAsync(rafal, "second", "reception", Hotels.A)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task FirstAdministrator_BusinessAccess_ComesFromTheBootstrapGrants()
    {
        // Act
        var roles = await _admin.GetFromJsonAsync<List<JsonElement>>("/api/iam/roles");

        // Assert
        roles!.Select(r => r.GetProperty("roleId").GetString())
            .Should().BeEquivalentTo("iam-administrator", "hotel-manager", "reception", "maintenance-planner");
        roles!.Single(r => r.GetProperty("roleId").GetString() == "iam-administrator").GetProperty("permissions")
            .EnumerateArray().Select(p => p.GetString()).Should().OnlyContain(p => p!.StartsWith("iam."));

        // Act & Assert
        // The grants are for every hotel.
        await _admin.RegisteredAsync(Hotels.A, "101");
        await _admin.RegisteredAsync(Hotels.B, "201");
        (await _admin.RoomsAsync()).Total.Should().Be(2);
    }

    [Fact]
    public async Task SecondAdministrator_WithOnlyTheRole_SeesNothingAndItsRefusedAssignmentIsAudited()
    {
        // Arrange
        await (await AssignAsync(_admin, "second", "iam-administrator")).ShouldBeOkAsync();
        var second = await SignedInAsync("second");
        var before = (await DenialsAsync()).Count;

        // Act & Assert
        foreach (var path in new[] { "/api/room-management/rooms", "/api/reservations", "/api/availability/free-rooms?start=2030-03-10&end=2030-03-15" })
            (await second.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await second.GetAsync("/api/iam/roles")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await AssignAsync(second, "rafal", "reception", Hotels.A)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var denials = await DenialsAsync();
        denials.Should().HaveCount(before + 1);
        denials[^1].GetProperty("operation").GetString().Should().Be("iam.access.assign-role");
        denials[^1].GetRawText().Should().Contain("second");
        (await (await SignedInAsync("rafal")).GetAsync("/api/reservations")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Iam_TokenOfADevelopmentKey_Is401()
    {
        // Arrange
        var key = global::System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        var token = UserJwts.Sign(key, UserJwts.Issuer, "admin", [], ExampleIdentityHost.Audience);

        // Act & Assert
        (await _monolith.ClientWith(token).GetAsync("/api/iam/roles")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Databases_OfIamAndTheModules_AreSeparateAndIamMigrationsComplete()
    {
        // Arrange
        await _admin.RegisteredAsync(Hotels.A, "101");

        // Act & Assert
        _monolith.SqliteTables().Should().Contain("Rooms").And.NotContain(["IamRoles", "RoleAssignments"]);
        _monolith.IamTables().Should().Contain(["IamRoles", "RoleAssignments", "audit_records", "__EFMigrationsHistory"])
            .And.NotContain("Rooms");
        await using var scope = _monolith.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IamDbContext>().Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact]
    public async Task SwaggerUi_SignIn_UsesTheIdentityHostWithATrustedRedirectUri()
    {
        // Arrange
        var client = _monolith.CreateClient();

        // Act & Assert
        var document = JsonDocument.Parse(await client.GetStringAsync("/api/swagger/v1/swagger.json")).RootElement;
        document.GetProperty("components").GetProperty("securitySchemes").GetProperty("Identity").GetProperty("flows")
            .GetProperty("authorizationCode").GetProperty("authorizationUrl").GetString().Should().Be("https://localhost:7204/connect/authorize");
        (await client.GetAsync("/api/swagger/oauth2-redirect.html")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Arrange
        var browser = new IdentityBrowser(_identity.Client(), SwaggerRedirect);

        // Act & Assert
        await browser.PasswordAsync("admin");
        (await _monolith.ClientWith(await browser.TokenAsync()).GetAsync("/api/room-management/rooms")).StatusCode.Should().Be(HttpStatusCode.OK);

        // The page calls the token endpoint from its own origin.
        using var identity = _identity.Client();
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/connect/token");
        preflight.Headers.Add("Origin", "http://localhost:7210");
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "x-requested-with");
        (await identity.SendAsync(preflight)).Headers.GetValues("Access-Control-Allow-Origin").Should().Equal("http://localhost:7210");
    }

    private async Task<List<JsonElement>> DenialsAsync()
        => (await _admin.GetFromJsonAsync<List<JsonElement>>("/api/iam/audit?take=1000"))!
            .Where(a => a.GetProperty("outcome").GetString() == "Denied").ToList();
}

/// <summary><c>embedded-iam</c> outside Development: management access needs a sign-in with MFA.</summary>
public sealed class EmbeddedIamProductionTests
{
    [Fact]
    public async Task Management_WithoutAnMfaSession_IsForbidden()
    {
        // Arrange
        await using var identity = await ExampleIdentityHost.StartAsync(development: false);
        await using var monolith = new MonolithSystem([]) { Identity = identity, EnvironmentName = Environments.Production };

        // The first administrator: password by mail, then the bootstrap enrollment code. The password alone gives no session.
        await identity.SetPasswordAsync("admin");
        var admin = identity.Browser();

        // Act
        var (enroll, _) = await admin.PasswordAsync("admin");

        // Assert
        enroll.Headers.Location!.ToString().Should().Be("/Account/Mfa");
        (await admin.AuthorizeAsync()).Location.ToString().Should().Contain("/Account/Login");
        var key = await admin.EnrollAsync(ExampleIdentityHost.BootstrapCode);
        await admin.TwoFactorAsync("admin", key);
        var adminToken = await admin.TokenAsync();

        // Arrange
        // A second administrator of the monolith only: the identity host does not know that role, so it issues a token for the
        // password alone.
        await identity.CreateAccountAsync(adminToken, "manager");
        (await monolith.ClientWith(adminToken).PostAsJsonAsync("/api/iam/assignments",
                new { subject = new { kind = "user", id = "manager" }, roleId = "iam-administrator", scope = new { dimensions = new { } } }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var manager = identity.Browser();
        await manager.PasswordAsync("manager");
        var passwordOnly = await manager.TokenAsync();

        // Act & Assert
        (await monolith.ClientWith(passwordOnly).GetAsync("/api/iam/roles")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await monolith.ClientWith(passwordOnly).PostAsJsonAsync("/api/iam/roles", NewRole)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Arrange
        var managerKey = await manager.EnrollAsync();
        var withMfa = identity.Browser();
        await withMfa.TwoFactorAsync("manager", managerKey);
        var mfaToken = await withMfa.TokenAsync();

        // Act & Assert
        (await monolith.ClientWith(mfaToken).GetAsync("/api/iam/roles")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await monolith.ClientWith(mfaToken).PostAsJsonAsync("/api/iam/roles", NewRole)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static readonly object NewRole = new { roleId = "empty", displayName = "Empty", permissions = Array.Empty<string>() };
}

/// <summary>Embedded IAM stays behind the composition of the monolith: no module knows its context.</summary>
public sealed class IamIsolationTests
{
    [Fact]
    public void ModuleSources_OutsideTheIamFolderAndMigrations_DoNotNameTheIamContext()
    {
        // Arrange
        var root = ExampleRepository.BookingSystem();
        var files = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => !Regex.IsMatch(f, "(^|/)(bin|obj)/") && !f.StartsWith("NEvo.Booking.Identity.Api/"))
            .ToList();

        // Act & Assert
        files.Should().HaveCountGreaterThan(50);
        files.Where(f => File.ReadAllText(Path.Combine(root, f)).Contains("IamDbContext", StringComparison.Ordinal))
            .Should().OnlyContain(f => f.StartsWith("NEvo.Booking.Monolith/Iam/") || f.StartsWith("NEvo.Booking.Monolith/Migrations/Iam/"))
            .And.Contain("NEvo.Booking.Monolith/Iam/IamDatabase.cs");
    }
}
