using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using LanguageExt;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NEvo.EventSourcingExample.Documents.Api.Contracts;
using NEvo.EventSourcingExample.Documents.Api.UseCases;
using NEvo.Messaging.Events;
using Xunit;

namespace NEvo.EventSourcingExample.Tests;

/// <summary>The Documents example: an unscoped permission (<c>documents.approve</c>) through the same two reference modes.</summary>
public abstract class DocumentsApprovalTests(string mode) : IDisposable
{
    private const string ApproverSub = "22222222-2222-2222-2222-222222222222";   // assigned in appsettings.Development.json (local-roles)
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    private readonly DocumentsHost _host = new(mode, RandomNumberGenerator.GetBytes(32));

    public void Dispose() => _host.Dispose();

    private string Token(string sub, params string[] roles) => UserJwts.Sign(_host.Key, UserJwts.Issuer, sub, roles, "http://localhost:5299");

    private async Task<(HttpClient Client, Guid Id)> CreatedDocumentAsync(string? token)
    {
        var client = _host.CreateClient();
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var id = Guid.NewGuid();
        (await client.PostAsJsonAsync("/api/documents", new { documentId = id, data = "hello" })).StatusCode.Should().Be(HttpStatusCode.OK);
        return (client, id);
    }

    [Fact]
    public async Task ApproveDocument_WithoutAToken_Returns401()
    {
        // Arrange
        var (client, id) = await CreatedDocumentAsync(null);

        // Act
        var response = await client.PostAsJsonAsync("/api/documents/approve", new { documentId = id });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ApproveDocument_TokenSignedByAnotherKey_Returns401()
    {
        // Arrange
        var token = UserJwts.Sign(_key, UserJwts.Issuer, ApproverSub, ["approver"], "http://localhost:5299");
        var (client, id) = await CreatedDocumentAsync(token);

        // Act
        var response = await client.PostAsJsonAsync("/api/documents/approve", new { documentId = id });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ApproveDocument_CallerWithoutThePermission_Returns403()
    {
        // Arrange
        var (client, id) = await CreatedDocumentAsync(Token("11111111-1111-1111-1111-111111111111"));

        // Act
        var response = await client.PostAsJsonAsync("/api/documents/approve", new { documentId = id });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ApproveDocument_RoleInAClientHeader_Returns403()
    {
        // Arrange
        var (client, id) = await CreatedDocumentAsync(Token("11111111-1111-1111-1111-111111111111"));
        client.DefaultRequestHeaders.Add("X-Demo-Roles", "Approver");
        client.DefaultRequestHeaders.Add("role", "approver");

        // Act
        var response = await client.PostAsJsonAsync("/api/documents/approve", new { documentId = id });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ApproveDocument_CallerWithThePermission_RecordsTheApprover()
    {
        // Arrange
        var (client, id) = await CreatedDocumentAsync(Token(ApproverSub, mode == "claims-roles" ? ["approver"] : []));

        // Act
        var response = await client.PostAsJsonAsync("/api/documents/approve", new { documentId = id });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var document = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}");
        document.GetProperty("approved").GetBoolean().Should().BeTrue();
        document.GetProperty("approvedBy").GetString().Should().Be($"user:{ApproverSub}");
    }

    [Fact]
    public async Task Approve_DocumentApproved_PublishesOnlyDocumentWasApproved()
    {
        // Arrange
        var (client, id) = await CreatedDocumentAsync(Token(ApproverSub, mode == "claims-roles" ? ["approver"] : []));
        (await client.PostAsJsonAsync("/api/documents/change", new { documentId = id, data = "updated" })).StatusCode.Should().Be(HttpStatusCode.OK);
        var publishedBeforeApproval = _host.Publisher.Published.ToArray();

        // Act
        var response = await client.PostAsJsonAsync("/api/documents/approve", new { documentId = id });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        publishedBeforeApproval.Should().BeEmpty();
        _host.Publisher.Published.Should().ContainSingle()
            .Which.Should().BeOfType<DocumentWasApproved>().Which.DocumentId.Should().Be(id);
    }

    [Fact]
    public async Task GetDocument_NoDocumentWithTheId_Returns404()
    {
        // Arrange
        var client = _host.CreateClient();

        // Act
        var response = await client.GetAsync($"/api/documents/{Guid.NewGuid()}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/alive")]
    public async Task HealthEndpoint_RunningHost_Returns200(string address)
    {
        // Arrange
        var client = _host.CreateClient();

        // Act
        var response = await client.GetAsync(address);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<Event> Published { get; } = [];

        public Task<Either<Exception, Unit>> PublishAsync(Event @event, CancellationToken cancellationToken)
        {
            Published.Add(@event);
            return Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
        }
    }

    private sealed class DocumentsHost(string mode, byte[] key) : WebApplicationFactory<CreateDocument>
    {
        public byte[] Key { get; } = key;

        /// <summary>Takes the place of the publisher, so a test sees what leaves the domain.</summary>
        public RecordingPublisher Publisher { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Authorization:Mode", mode);
            builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Issuer", UserJwts.Issuer);
            builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Value", Convert.ToBase64String(Key));
            builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Length", "32");
            builder.ConfigureTestServices(services => services.AddSingleton<IEventPublisher>(Publisher));
        }
    }
}

public sealed class ClaimsRolesDocumentsTests() : DocumentsApprovalTests("claims-roles");

public sealed class LocalRolesDocumentsTests() : DocumentsApprovalTests("local-roles")
{
}
