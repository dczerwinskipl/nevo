using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using LanguageExt;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

namespace NEvo.Iam.Identity.Tests;

/// <summary>F10: <c>GET {prefix}/me</c> mapped by <c>MapNevoIamIdentity</c>.</summary>
public sealed class OwnProfileTests
{
    [Fact]
    public async Task Me_ForSignedInUserWithoutExtraPermissions_ReturnsAccountAndEffectivePermissions()
    {
        // Arrange
        await using var host = await ManagementIdentityHost.StartAsync(environment: "Development");
        await host.AccountAsync("alice");
        var aliceToken = (await host.Host.AuthorizationCodeAsync("alice")).AccessToken;

        // Act
        var initial = await host.SendAsync(HttpMethod.Get, "/iam/me", aliceToken);
        await host.Grant("user:alice", "iam.accounts.read");
        var afterGrant = await host.SendAsync(HttpMethod.Get, "/iam/me", aliceToken);

        // Assert
        initial.StatusCode.Should().Be(HttpStatusCode.OK, await initial.Content.ReadAsStringAsync());
        using var initialDoc = JsonDocument.Parse(await initial.Content.ReadAsStringAsync());
        var initialRoot = initialDoc.RootElement;
        initialRoot.GetProperty("userName").GetString().Should().Be("alice");
        initialRoot.GetProperty("email").GetString().Should().Be("alice@client.test");
        initialRoot.GetProperty("mfaEnabled").GetBoolean().Should().BeFalse();
        initialRoot.GetProperty("permissions").EnumerateArray().Should().BeEmpty();

        afterGrant.StatusCode.Should().Be(HttpStatusCode.OK, await afterGrant.Content.ReadAsStringAsync());
        using var grantedDoc = JsonDocument.Parse(await afterGrant.Content.ReadAsStringAsync());
        var grantedPermissions = grantedDoc.RootElement.GetProperty("permissions").EnumerateArray().ToList();
        grantedPermissions.Should().ContainSingle();
        var grant = grantedPermissions[0];
        grant.GetProperty("permission").GetString().Should().Be("iam.accounts.read");
        grant.GetProperty("displayName").GetString().Should().NotBeNullOrWhiteSpace();
        grant.TryGetProperty("group", out _).Should().BeTrue();
        grant.TryGetProperty("scope", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Me_WithoutAuthentication_Returns401()
    {
        // Arrange
        await using var host = await ManagementIdentityHost.StartAsync();

        // Act
        var response = await host.SendAsync(HttpMethod.Get, "/iam/me", null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Me_ForServiceApplicationToken_Returns404()
    {
        // Arrange
        await using var host = await ManagementIdentityHost.StartAsync();
        var token = await host.ServiceTokenAsync("worker-me", "iam.accounts.read");

        // Act
        var response = await host.SendAsync(HttpMethod.Get, "/iam/me", token);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Me_ForDeletedUserAccount_Returns404()
    {
        // Arrange
        await using var host = await ManagementIdentityHost.StartAsync();
        await host.AccountAsync("bob");
        var bobToken = (await host.Host.AuthorizationCodeAsync("bob")).AccessToken;
        await host.Ok(new DeleteAccount("bob"));

        // Act
        var response = await host.SendAsync(HttpMethod.Get, "/iam/me", bobToken);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Me_WhenAuthorizationIsRefused_Returns403()
    {
        // Arrange
        await using var host = await ManagementIdentityHost.StartAsync(services: s =>
        {
            s.AddSingleton(new ProfileFailure(() => new UnauthorizedAccessException("Access refused.")));
            s.AddMessageProcessingHandlerMiddleware<ProfileFailureMiddleware>(MessageProcessingHandlerStage.Custom);
        });
        await host.AccountAsync("alice");
        var token = (await host.Host.AuthorizationCodeAsync("alice")).AccessToken;

        // Act
        var response = await host.SendAsync(HttpMethod.Get, "/iam/me", token);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Me_WhenGrantSourceFailsUnexpectedly_Returns500()
    {
        // Arrange
        var interceptor = new FailingGrantStoreInterceptor();
        await using var host = await ManagementIdentityHost.StartAsync(interceptor: interceptor);
        await host.AccountAsync("alice");
        var token = (await host.Host.AuthorizationCodeAsync("alice")).AccessToken;
        interceptor.Fail = true;

        // Act
        var response = await host.SendAsync(HttpMethod.Get, "/iam/me", token);

        // Assert
        interceptor.GrantQueriesFailed.Should().BeGreaterThan(0);
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task Me_AtCustomPrefix_IsMappedAtPrefixAndNotAtDefault()
    {
        // Arrange
        await using var host = await IdentityHost.StartAsync(prefix: "/api/iam");
        await host.CreateUserAsync("alice");
        var token = (await host.AuthorizationCodeAsync("alice")).AccessToken;

        // Act
        var atCustomPrefix = await SendAsync(host.Client, "/api/iam/me", token);
        var atDefaultPrefix = await SendAsync(host.Client, "/iam/me", token);

        // Assert
        atCustomPrefix.StatusCode.Should().Be(HttpStatusCode.OK, await atCustomPrefix.Content.ReadAsStringAsync());
        atDefaultPrefix.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    private sealed record ProfileFailure(Func<Exception> Create);

    private sealed class ProfileFailureMiddleware(ProfileFailure failure) : IMessageProcessingHandlerMiddleware
    {
        public Task<Either<Exception, object>> ExecuteAsync(
            IMessageHandler messageHandler, IMessage message, IMessageContext context,
            Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
            => message is GetOwnProfile
                ? Task.FromResult<Either<Exception, object>>(failure.Create())
                : next();
    }

    private sealed class FailingGrantStoreInterceptor : DbCommandInterceptor
    {
        public bool Fail { get; set; }

        public int GrantQueriesFailed { get; private set; }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            if (ShouldFail(command))
            {
                GrantQueriesFailed++;
                throw new InvalidOperationException("Grant store unavailable.");
            }

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (ShouldFail(command))
            {
                GrantQueriesFailed++;
                throw new InvalidOperationException("Grant store unavailable.");
            }

            return ValueTask.FromResult(result);
        }

        private bool ShouldFail(DbCommand command)
            => Fail && (command.CommandText.Contains("RoleAssignments", StringComparison.OrdinalIgnoreCase)
                        || command.CommandText.Contains("DirectGrants", StringComparison.OrdinalIgnoreCase));
    }
}
