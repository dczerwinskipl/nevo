using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace NEvo.Booking.Tests;

/// <summary><c>/api/iam/me</c>: what the admin console asks before it shows anything.</summary>
public sealed class OwnProfileTests
{
    [Fact]
    public async Task OwnProfile_AnyUser_ShowsOnlyTheOwnAccountAndPermissions()
    {
        // Arrange
        await using var host = await ExampleIdentityHost.StartAsync();
        await host.SetPasswordAsync("admin");
        var adminToken = await host.PasswordTokenAsync("admin");
        await host.CreateAccountAsync(adminToken, "bob");
        var bobToken = await host.PasswordTokenAsync("bob");

        // Act
        var admin = await ProfileAsync(host, adminToken);
        var bob = await ProfileAsync(host, bobToken);

        // Assert
        admin.GetProperty("userName").GetString().Should().Be("admin");
        Permissions(admin).Should().Contain(["iam.accounts.read", "iam.accounts.manage", "iam.roles.manage"]);
        bob.GetProperty("userName").GetString().Should().Be("bob");
        bob.GetProperty("email").GetString().Should().Be("bob@example.test");
        bob.GetProperty("mfaEnabled").GetBoolean().Should().BeFalse();
        Permissions(bob).Should().BeEmpty();

        // Act
        var grant = await SendAsync(host, HttpMethod.Post, "/api/iam/grants", adminToken, new
        {
            grantId = Guid.NewGuid(), subject = new { kind = "user", id = "bob" }, permission = "iam.accounts.read",
            constraints = new Dictionary<string, object>()
        });

        // Assert
        grant.StatusCode.Should().Be(HttpStatusCode.OK, await grant.Content.ReadAsStringAsync());
        Permissions(await ProfileAsync(host, bobToken)).Should().Equal("iam.accounts.read");
    }

    [Fact]
    public async Task OwnProfile_WithoutAUser_IsNotAnswered()
    {
        // Arrange
        await using var host = await ExampleIdentityHost.StartAsync();

        // Act & Assert
        (await SendAsync(host, HttpMethod.Get, "/api/iam/me", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SendAsync(host, HttpMethod.Get, "/api/iam/me", await host.ServiceTokenAsync())).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static IEnumerable<string?> Permissions(JsonElement profile)
        => profile.GetProperty("permissions").EnumerateArray().Select(p => p.GetProperty("permission").GetString());

    private static async Task<JsonElement> ProfileAsync(ExampleIdentityHost host, string token)
    {
        var response = await SendAsync(host, HttpMethod.Get, "/api/iam/me", token);
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return JsonDocument.Parse(body).RootElement;
    }

    private static async Task<HttpResponseMessage> SendAsync(
        ExampleIdentityHost host, HttpMethod method, string path, string? token, object? body = null)
    {
        using var client = host.Client();
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }
}
