extern alias RoomManagementService;
extern alias AvailabilityService;
extern alias ReservationsService;

using System.Net;
using System.Net.Http.Headers;
using FluentAssertions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Tests.Monolith;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Booking.Tests.Services;

namespace NEvo.Booking.Tests;

/// <summary>
/// The approved address map of the example: every endpoint of every host, in Development and in Production, and Swagger, which
/// exists in Development only. The protocol and the login pages of the identity host do not move and are not listed. What an
/// endpoint does is tested elsewhere.
/// </summary>
public sealed class HostAddressTests
{
    private static readonly string[] Health = ["* /health", "* /alive"];

    private static readonly string[] RoomManagement =
    [
        "GET /api/room-management/rooms",
        "POST /api/room-management/rooms",
        "POST /api/room-management/rooms/change",
        "POST /api/room-management/rooms/deactivate",
        "GET /api/room-management/hotels",
        "POST /api/room-management/hotels",
        "POST /api/room-management/hotels/rename",
        "POST /api/room-management/hotels/delete",
        "GET /api/room-management/my-rights"
    ];

    private static readonly string[] Availability =
    [
        "GET /api/availability/free-rooms",
        "GET /api/availability/my-rights",
        "POST /api/availability/maintenance",
        "POST /api/availability/maintenance/change",
        "POST /api/availability/maintenance/complete",
        "POST /api/availability/maintenance/cancel"
    ];

    private static readonly string[] Reservations =
    [
        "GET /api/reservations",
        "GET /api/reservations/{reservationId:guid}",
        "GET /api/reservations/overdue",
        "GET /api/reservations/find",
        "GET /api/reservations/my-rights",
        "POST /api/reservations",
        "POST /api/reservations/confirm",
        "POST /api/reservations/cancel",
        "POST /api/reservations/change-period",
        "POST /api/reservations/reserve-again",
        "POST /api/reservations/withdraw-change"
    ];

    /// <summary>The management API of NEvo.Iam, in the monolith and at the identity host.</summary>
    private static readonly string[] Iam =
    [
        "GET /api/iam/catalog",
        "GET /api/iam/roles",
        "GET /api/iam/access",
        "GET /api/iam/audit",
        "POST /api/iam/roles",
        "POST /api/iam/roles/permissions",
        "POST /api/iam/role-template-proposals/apply",
        "POST /api/iam/role-template-proposals/dismiss",
        "POST /api/iam/assignments",
        "POST /api/iam/assignments/revoke",
        "POST /api/iam/grants",
        "POST /api/iam/grants/revoke"
    ];

    private const string Dispatch = "POST /internal/messages/dispatch";

    // The root of a service leads to Swagger.
    private const string SwaggerRoot = "GET /";

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Monolith_Endpoints_AreThoseOfTheMapAndNoDispatch(string environment)
    {
        // Arrange
        await using var system = new MonolithSystem([]) { EnvironmentName = environment };

        // Act
        var endpoints = EndpointsOf(system.Services);

        // Assert
        endpoints.Should().BeEquivalentTo(
            [.. Health, .. RoomManagement, .. Availability, .. Reservations, .. Iam, "GET /config.json"]);
        var client = system.ClientOf(null);
        foreach (var prefix in new[] { "/api", "/internal", "/iam", "/health", "/alive" })
            (await client.GetAsync($"{prefix}/missing")).StatusCode.Should().Be(HttpStatusCode.NotFound, prefix);
        foreach (var path in new[] { "/internal/messages/dispatch", "/api/messages/dispatch" })
            (await client.PostAsync(path, null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await ShouldBeHealthyAsync(client);
        await ShouldHaveSwaggerOnlyInDevelopmentAsync(client, environment);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Services_Endpoints_AreThoseOfTheMap(string environment)
    {
        // Arrange
        await using var identity = await ExampleIdentityHost.StartAsync();
        using var roomsDatabase = new SqliteTestDatabase("rooms");
        using var availabilityDatabase = new SqliteTestDatabase("availability");
        using var reservationsDatabase = new SqliteTestDatabase("reservations");
        await using var rooms = new ServiceHost<RoomManagementService::Program>(Settings(identity, environment, roomsDatabase));
        await using var availability = new ServiceHost<AvailabilityService::Program>(Settings(identity, environment, availabilityDatabase));
        await using var reservations = new ServiceHost<ReservationsService::Program>(Settings(identity, environment, reservationsDatabase));

        // Act & Assert
        EndpointsOf(rooms.Services).Should().BeEquivalentTo(
            [.. Health, .. RoomManagement, Dispatch, .. InDevelopment(environment, SwaggerRoot)]);
        EndpointsOf(availability.Services).Should().BeEquivalentTo(
            [.. Health, .. Availability, Dispatch, .. InDevelopment(environment, SwaggerRoot)]);
        // No service calls Reservations.
        EndpointsOf(reservations.Services).Should().BeEquivalentTo(
            [.. Health, .. Reservations, .. InDevelopment(environment, SwaggerRoot)]);
        foreach (var client in new[] { rooms.Client(null), availability.Client(null), reservations.Client(null) })
        {
            await ShouldBeHealthyAsync(client);
            await ShouldHaveSwaggerOnlyInDevelopmentAsync(client, environment);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IdentityHost_Endpoints_AreThoseOfTheMap(bool development)
    {
        // Arrange
        await using var identity = await ExampleIdentityHost.StartAsync(development);

        // Act
        var endpoints = EndpointsOf(identity.Services);

        // Assert
        // In Development the root leads to the admin console, which only the settings of Development name.
        endpoints.Should().BeEquivalentTo(
        [
            .. Health,
            .. development ? ["GET /"] : Array.Empty<string>(),
            .. Iam,
            "GET /api/iam/me",
            "GET /api/iam/accounts",
            "GET /api/iam/accounts/details",
            "POST /api/iam/accounts",
            "POST /api/iam/accounts/deactivate",
            "POST /api/iam/accounts/reactivate",
            "POST /api/iam/accounts/delete",
            "POST /api/iam/accounts/reset-password",
            "POST /api/iam/accounts/reset-mfa",
            "POST /api/iam/accounts/revoke-sessions",
            "POST /api/iam/accounts/mfa-enrollment-code",
            "GET /api/iam/clients",
            "POST /api/iam/clients",
            "POST /api/iam/clients/redirect-uris",
            "POST /api/iam/clients/delete",
            "POST /api/iam/clients/rotate-secret"
        ]);
        using var client = identity.Client();
        await ShouldBeHealthyAsync(client);
        foreach (var path in new[] { "/api/swagger/index.html", "/api/swagger/v1/swagger.json", "/iam/roles", "/iam/me" })
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Swagger_OfEveryHostInDevelopment_SignsInFromItsOwnAddress()
    {
        // Arrange
        await using var system = await ServicesSystem.StartAsync(new(Users.All));
        await using var monolith = new MonolithSystem([]) { Identity = system.Identity };
        await system.Identity.SetPasswordAsync("admin");

        // The redirect URIs are those the identity host has registered; the services of the test listen on other ports.
        foreach (var (port, host) in new[]
                 {
                     (7210, monolith.ClientOf(null)),
                     (7211, system.RoomManagement(null)),
                     (7212, system.Availability(null)),
                     (7213, system.Reservations(null))
                 })
        {
            // Act
            var root = await host.GetAsync(port == 7210 ? "/api/swagger" : "/");
            var redirect = await host.GetAsync("/api/swagger/oauth2-redirect.html");
            var browser = new IdentityBrowser(system.Identity.Client(), $"http://localhost:{port}/api/swagger/oauth2-redirect.html");
            await browser.PasswordAsync("admin");
            host.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await browser.TokenAsync());

            // Assert
            root.RequestMessage!.RequestUri!.AbsolutePath.Should().Be("/api/swagger/index.html");
            await root.ShouldBeOkAsync();
            await redirect.ShouldBeOkAsync();
            var module = port switch { 7212 => "availability", 7213 => "reservations", _ => "room-management" };
            await (await host.GetAsync($"/api/{module}/my-rights")).ShouldBeOkAsync();
        }
    }

    private static string[] InDevelopment(string environment, string endpoint) => environment == "Development" ? [endpoint] : [];

    private static List<string> EndpointsOf(IServiceProvider services) =>
        services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.TrimStart('/') is var path
                        // The protocol of the identity host and its login pages do not move and are tested with them.
                        && !path.StartsWith("connect/", StringComparison.Ordinal) && !path.StartsWith("Account/", StringComparison.Ordinal)
                        && !path.StartsWith("_nevo/", StringComparison.Ordinal))
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(method => $"{method} /{e.RoutePattern.RawText!.Trim('/')}"))
            .ToList();

    private static async Task ShouldBeHealthyAsync(HttpClient client)
    {
        await (await client.GetAsync("/health")).ShouldBeOkAsync();
        await (await client.GetAsync("/alive")).ShouldBeOkAsync();
    }

    private static async Task ShouldHaveSwaggerOnlyInDevelopmentAsync(HttpClient client, string environment)
    {
        var expected = environment == "Development" ? HttpStatusCode.OK : HttpStatusCode.NotFound;
        foreach (var path in new[] { "/api/swagger", "/api/swagger/v1/swagger.json", "/api/swagger/oauth2-redirect.html" })
            (await client.GetAsync(path)).StatusCode.Should().Be(expected, path);
        foreach (var path in new[] { "/swagger/v1/swagger.json", "/index.html", "/oauth2-redirect.html" })
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.NotFound, path);
    }

    // Everything a service needs, also outside Development, where its settings file for Development is not read.
    private static ServiceSettings Settings(ExampleIdentityHost identity, string environment, SqliteTestDatabase database)
    {
        var settings = new ServiceSettings(identity) { Environment = environment, Sqlite = database };
        var values = settings.Values;
        values["ConnectionStrings:BookingSql"] = "Server=unused;Database=unused";
        values["Authentication:Schemes:Bearer:Authority"] = "https://issuer.test";
        values["Authentication:Schemes:Bearer:ValidAudiences:0"] = "booking";
        values["ServiceCalls:TokenEndpoint"] = "https://localhost:7204/connect/token";
        values["ServiceCalls:ClientId"] = "reservations";
        values["ServiceCalls:ClientSecret"] = ExampleIdentityHost.ReservationsSecret;
        values["ServiceCalls:Addresses:availability"] = "http://127.0.0.1:1";
        values["ServiceCalls:Addresses:rooms"] = "http://127.0.0.1:1";
        return settings;
    }
}
