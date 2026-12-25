extern alias ServiceA;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Context;
using NEvo.Messaging.Transporting;
using ServiceA::NEvo.ExampleApp.ServiceA.Api.Invoicing;
using Xunit;

namespace NEvo.ExampleApp.Tests;

/// <summary>The scenario in <c>embedded-iam</c>, and what only this mode has: delegation, its audit and its own database.</summary>
public sealed class EmbeddedIamInvoiceTests(EmbeddedIamFixture fixture) : InvoiceScenarioTests(fixture), IClassFixture<EmbeddedIamFixture>
{
    [Fact]
    public async Task The_administrator_cannot_grant_delete_which_they_do_not_hold_and_the_refusal_is_audited()
    {
        var admin = Host.Client(fixture.AdminToken);
        var before = (await DenialsAsync(admin)).Count;

        var response = await admin.PostAsJsonAsync("/iam/grants", IamRequests.Grant("anna", "invoices.delete", Companies.A));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var denials = await DenialsAsync(admin);
        denials.Should().HaveCount(before + 1);
        denials[^1].GetProperty("operation").GetString().Should().Be("iam.access.grant-permission");
        denials[^1].GetRawText().Should().Contain("admin");
        (await Host.Client(fixture.AccountantToken).PostAsJsonAsync("/api/invoices/delete", new { invoiceId = Seed.A1 }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_bootstrap_gives_the_administrator_the_listed_invoice_permissions_and_not_delete()
    {
        var admin = Host.Client(fixture.AdminToken);

        (await admin.PostAsJsonAsync("/api/invoices", new { companyId = Companies.C, number = "C-ADMIN", amount = 5 })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.PostAsJsonAsync("/api/invoices/delete", new { invoiceId = Seed.A1 })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    /// <summary>I3 (architecture §7g, DEC-35): the inbox of the invoices takes no part in the transactions of the IAM database.</summary>
    [Fact]
    public async Task The_inbox_leaves_iam_commands_alone_and_runs_a_business_command_delivered_twice_once()
    {
        var admin = Host.Client(fixture.AdminToken);
        var before = await InboxAsync();

        (await admin.PostAsJsonAsync("/iam/assignments", IamRequests.AssignRole("inbox", "accountant", [Companies.A])))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await InboxAsync()).Should().Be(before, "an IAM command commits in another database");

        using var scope = Host.Services.CreateScope();
        var envelope = scope.ServiceProvider.GetRequiredService<IMessageEnvelopeMapper>()
            .ToMessageEnvelopeDTO(new MessageEnvelope(new CreateInvoice(Companies.C, "C-TWICE", 5m), new MessageContextHeaders()))
            .Match(dto => dto, error => throw error);
        for (var delivery = 0; delivery < 2; delivery++)
            (await admin.PostAsJsonAsync("/api/messages/dispatch", envelope)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await Host.WithDb(db => db.Invoices.CountAsync(i => i.Number == "C-TWICE"))).Should().Be(1);
        (await InboxAsync()).Should().Be((before.Messages + 1, before.Handlers + 1));

        Task<(int Messages, int Handlers)> InboxAsync()
            => Host.WithDb(async db => (await db.InboxProcessedMessages.CountAsync(), await db.InboxProcessedHandlers.CountAsync()));
    }

    [Fact]
    public async Task The_accountant_has_no_management_access()
    {
        var client = Host.Client(fixture.AccountantToken);

        (await client.GetAsync("/iam/roles")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PostAsJsonAsync("/iam/assignments", IamRequests.Accountant("nobody"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_token_of_the_development_key_is_401_even_for_the_administrator()
    {
        (await Host.Client(Host.Token("admin")).GetAsync("/iam/roles")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public void Iam_and_the_invoices_are_in_separate_databases()
    {
        var (business, iam) = Host.Tables();

        business.Should().Contain("Invoices").And.NotContain(["IamRoles", "RoleAssignments", "audit_records"]);
        iam.Should().Contain(["IamRoles", "RoleAssignments", "audit_records", "__EFMigrationsHistory"]).And.NotContain("Invoices");
    }

    [Fact]
    public async Task The_swagger_ui_signs_in_at_the_identity_host_with_the_trusted_redirect_uri()
    {
        var client = Host.CreateClient();

        var document = JsonDocument.Parse(await client.GetStringAsync("/swagger/v1/swagger.json")).RootElement;
        document.GetProperty("components").GetProperty("securitySchemes").GetProperty("Identity").GetProperty("flows")
            .GetProperty("authorizationCode").GetProperty("authorizationUrl").GetString().Should().Be("https://localhost:7204/connect/authorize");
        (await client.GetAsync("/oauth2-redirect.html")).StatusCode.Should().Be(HttpStatusCode.OK);
        fixture.Identity.RedirectUri.Should().Be("http://localhost:7205/oauth2-redirect.html");

        // The page calls the token endpoint from its own origin.
        using var identity = fixture.Identity.Client();
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/connect/token");
        preflight.Headers.Add("Origin", "http://localhost:7205");
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "x-requested-with");
        (await identity.SendAsync(preflight)).Headers.GetValues("Access-Control-Allow-Origin").Should().Equal("http://localhost:7205");
    }

    private static async Task<List<JsonElement>> DenialsAsync(HttpClient admin)
        => (await admin.GetFromJsonAsync<List<JsonElement>>("/iam/audit?take=1000"))!
            .Where(a => a.GetProperty("outcome").GetString() == "Denied").ToList();
}

/// <summary><c>embedded-iam</c> outside Development: management access needs a sign-in with MFA (architecture §7f, DEC-29 and DEC-31).</summary>
public sealed class EmbeddedIamProductionTests
{
    [Fact]
    public async Task Management_needs_a_token_of_an_mfa_session()
    {
        await using var identity = await ExampleIdentityHost.StartAsync(development: false);
        await using var host = new ServiceAHost("embedded-iam", identity, "Production");

        // The first administrator: password by mail, then the bootstrap enrollment code. The password alone gives no session.
        await identity.SetPasswordAsync("admin");
        var admin = identity.Browser();
        var (enroll, _) = await admin.PasswordAsync("admin");
        enroll.Headers.Location!.ToString().Should().Be("/Account/Mfa");
        (await admin.AuthorizeAsync()).Location.ToString().Should().Contain("/Account/Login");
        var key = await admin.EnrollAsync(ExampleIdentityHost.BootstrapCode);
        await admin.TwoFactorAsync("admin", key);
        var adminToken = await admin.TokenAsync();

        // A second administrator of ServiceA only: the identity host does not know that role, so it issues a token for the password alone.
        await identity.CreateAccountAsync(adminToken, "manager");
        (await host.Client(adminToken).PostAsJsonAsync("/iam/assignments", IamRequests.AssignRole("manager", "iam-administrator", [])))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var manager = identity.Browser();
        await manager.PasswordAsync("manager");
        var passwordOnly = await manager.TokenAsync();

        (await host.Client(passwordOnly).GetAsync("/iam/roles")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await host.Client(passwordOnly).PostAsJsonAsync("/iam/roles", NewRole)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var managerKey = await manager.EnrollAsync();
        var withMfa = identity.Browser();
        await withMfa.TwoFactorAsync("manager", managerKey);
        var mfaToken = await withMfa.TokenAsync();

        (await host.Client(mfaToken).GetAsync("/iam/roles")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await host.Client(mfaToken).PostAsJsonAsync("/iam/roles", NewRole)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static readonly object NewRole = new { roleId = "empty", displayName = "Empty", permissions = Array.Empty<string>() };
}

/// <summary><c>local-roles</c> with the identity host as an additional trusted issuer.</summary>
public sealed class LocalRolesWithIdentityTests
{
    [Fact]
    public async Task Both_issuers_are_accepted_and_the_configuration_assigns_the_role()
    {
        await using var identity = await ExampleIdentityHost.StartAsync();
        await using var host = new ServiceAHost("local-roles", identity, settings: ("Authentication:Schemes:NevoIdentity:Authority", "https://localhost:7204"));
        await host.ResetInvoicesAsync();
        await identity.SetPasswordAsync("admin");
        var admin = await identity.PasswordTokenAsync("admin");
        await identity.CreateAccountAsync(admin, "anna");
        var anna = await identity.PasswordTokenAsync("anna");

        (await host.Client(anna).GetAsync($"/api/invoices/{Seed.A1}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await host.Client(host.Token("anna")).GetAsync($"/api/invoices/{Seed.A1}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await host.Client(admin).GetAsync("/api/invoices")).StatusCode.Should().Be(HttpStatusCode.Forbidden, "admin has no configured role here");

        // The issuer claim only selects the scheme: a token that names the identity host but is signed with another key is rejected.
        foreach (var issuer in new[] { ExampleIdentityHost.Issuer, ServiceAHost.UserJwtsIssuer })
            (await host.Client(ServiceAHost.Sign(host.ForeignKey, issuer, "anna", [], ExampleIdentityHost.Audience)).GetAsync("/api/invoices"))
                .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await host.Client("not-a-token").GetAsync("/api/invoices")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}

/// <summary>Embedded IAM stays behind the composition: no invoice code and no ServiceB code knows its context.</summary>
public sealed class IamIsolationTests
{
    [Fact]
    public void Only_the_iam_folder_and_the_migrations_name_the_iam_context()
    {
        var serviceA = ExampleRepository.Example("NEvo.ExampleApp.ServiceA.Api");
        var files = new[] { serviceA, ExampleRepository.Example("NEvo.ExampleApp.ServiceB.Api"), Path.Combine(ExampleRepository.Root, "examples", "EventSourcing", "NEvo.EventSourcingExample.Documents.Api") }
            .SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]")).ToList();

        files.Should().HaveCountGreaterThan(20);
        files.Where(f => File.ReadAllText(f).Contains("IamDbContext", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(serviceA, f).Replace('\\', '/'))
            .Should().OnlyContain(f => f.StartsWith("Iam/") || f.StartsWith("Migrations/Iam/")).And.Contain("Iam/IamDatabase.cs");
    }
}
