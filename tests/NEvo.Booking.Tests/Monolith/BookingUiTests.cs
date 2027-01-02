using System.Net;
using System.Text.Json;
using FluentAssertions;

namespace NEvo.Booking.Tests.Monolith;

public sealed class BookingUiTests
{
    [Fact]
    public async Task Root_WithoutBuild_ExplainsHowToBuild()
    {
        await using var system = new MonolithSystem([]);
        var client = system.ClientOf(null);

        var message = await client.GetStringAsync("/");

        message.Should().Contain("npm ci").And.Contain("npm run build").And.Contain("examples/BookingSystem/NEvo.Booking.Ui");
        (await client.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Get_WithBuild_PrefersEndpointsThenFilesAndOnlyFallsBackOutsideReservedPaths()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            folder.CreateSubdirectory("api");
            File.WriteAllText(Path.Combine(folder.FullName, "index.html"), "Booking");
            File.WriteAllText(Path.Combine(folder.FullName, "api", "file.js"), "script");
            File.WriteAllText(Path.Combine(folder.FullName, "config.json"), "{}");
            await using var system = new MonolithSystem([]) { UiPath = folder.FullName };
            var client = system.ClientOf(null);

            using var config = JsonDocument.Parse(await client.GetStringAsync("/config.json"));
            config.RootElement.GetProperty("authority").GetString().Should().Be("https://localhost:7204");
            config.RootElement.GetProperty("clientId").GetString().Should().Be("booking");
            (await client.GetStringAsync("/api/file.js")).Should().Be("script");
            (await client.GetAsync("/api/room-management/rooms")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            foreach (var path in new[] { "/api", "/API/missing", "/internal/messages/dispatch", "/iam", "/health/x", "/alive/x" })
                (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.NotFound, path);

            foreach (var path in new[] { "/", "/index.html", "/reservations/42?panel=details", "/callback", "/signed-out", "/apiary" })
            {
                var response = await client.GetAsync(path);
                (await response.Content.ReadAsStringAsync()).Should().Be("Booking", path);
                response.Headers.CacheControl!.NoCache.Should().BeTrue();
            }

            foreach (var path in new[] { "/", "/api/file.js", "/config.json", "/api/missing", "/alive" })
                (await client.GetAsync(path)).Headers.GetValues("Content-Security-Policy").Should().Equal("frame-ancestors 'self'");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("http://localhost:7209")]
    [InlineData("http://localhost:7210")]
    public async Task BookingClient_OnEitherHost_ReturnsToCallbackAndSignedOut(string origin)
    {
        await using var identity = await ExampleIdentityHost.StartAsync();
        await identity.SetPasswordAsync("admin");
        using var client = identity.Client();
        var browser = new IdentityBrowser(client, $"{origin}/callback", "booking");
        await browser.PasswordAsync("admin");

        var token = await browser.TokenAsync();
        var logout = await client.GetAsync($"/connect/logout?client_id=booking&post_logout_redirect_uri={Uri.EscapeDataString(origin + "/signed-out")}");

        token.Should().NotBeEmpty();
        logout.Headers.Location!.GetLeftPart(UriPartial.Path).Should().Be($"{origin}/signed-out");
    }
}
