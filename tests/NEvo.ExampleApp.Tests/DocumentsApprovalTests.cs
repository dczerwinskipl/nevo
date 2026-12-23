extern alias Documents;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace NEvo.ExampleApp.Tests;

/// <summary>The Documents example: an unscoped permission (<c>documents.approve</c>) through the same two reference modes.</summary>
public abstract class DocumentsApprovalTests(string mode) : IDisposable
{
    private const string ApproverSub = "22222222-2222-2222-2222-222222222222";   // assigned in appsettings.Development.json (local-roles)
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    private readonly DocumentsHost _host = new(mode, RandomNumberGenerator.GetBytes(32));

    public void Dispose() => _host.Dispose();

    private string Token(string sub, params string[] roles) => ServiceAHost.Sign(_host.Key, ServiceAHost.UserJwtsIssuer, sub, roles, "http://localhost:5299");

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
    public async Task Approve_without_a_token_is_401()
    {
        var (client, id) = await CreatedDocumentAsync(null);

        (await client.PostAsJsonAsync("/api/documents/approve", new { documentId = id })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Approve_with_a_foreign_signed_token_is_401()
    {
        var token = ServiceAHost.Sign(_key, ServiceAHost.UserJwtsIssuer, ApproverSub, ["approver"], "http://localhost:5299");
        var (client, id) = await CreatedDocumentAsync(token);

        (await client.PostAsJsonAsync("/api/documents/approve", new { documentId = id })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Approve_without_the_permission_is_403()
    {
        var (client, id) = await CreatedDocumentAsync(Token("11111111-1111-1111-1111-111111111111"));

        (await client.PostAsJsonAsync("/api/documents/approve", new { documentId = id })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_client_header_cannot_grant_the_permission()
    {
        var (client, id) = await CreatedDocumentAsync(Token("11111111-1111-1111-1111-111111111111"));
        client.DefaultRequestHeaders.Add("X-Demo-Roles", "Approver");
        client.DefaultRequestHeaders.Add("role", "approver");

        (await client.PostAsJsonAsync("/api/documents/approve", new { documentId = id })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Approve_with_the_permission_records_the_approver_identity()
    {
        var (client, id) = await CreatedDocumentAsync(Token(ApproverSub, mode == "claims-roles" ? ["approver"] : []));

        (await client.PostAsJsonAsync("/api/documents/approve", new { documentId = id })).StatusCode.Should().Be(HttpStatusCode.OK);

        var document = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}");
        document.GetProperty("approved").GetBoolean().Should().BeTrue();
        document.GetProperty("approvedBy").GetString().Should().Be($"user:{ApproverSub}");
    }

    private sealed class DocumentsHost(string mode, byte[] key) : WebApplicationFactory<Documents::NEvo.ExampleApp.Documents.Api.Domain.CreateDocument>
    {
        public byte[] Key { get; } = key;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Authorization:Mode", mode);
            builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Issuer", ServiceAHost.UserJwtsIssuer);
            builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Value", Convert.ToBase64String(Key));
            builder.UseSetting("Authentication:Schemes:Bearer:SigningKeys:0:Length", "32");
        }
    }
}

public sealed class ClaimsRolesDocumentsTests() : DocumentsApprovalTests("claims-roles");

public sealed class LocalRolesDocumentsTests() : DocumentsApprovalTests("local-roles")
{
}
