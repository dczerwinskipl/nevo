extern alias ServiceA;

using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using ServiceA::NEvo.ExampleApp.ServiceA.Api.Invoicing;
using Xunit;

namespace NEvo.ExampleApp.Tests;

/// <summary>
/// The Invoice scenario (accountant: read A,B; create/update A; approve B; no delete) over HTTP against the example host, started with the
/// configuration of its launch profile and validating real JWTs. The handlers are identical in every mode: only composition differs.
/// </summary>
public abstract class InvoiceScenarioTests(ModeFixture fixture) : IAsyncLifetime
{
    protected ServiceAHost Host => fixture.Host;

    public Task InitializeAsync() => Host.ResetInvoicesAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private HttpClient Accountant() => Host.Client(fixture.AccountantToken);

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body) => client.PostAsJsonAsync(path, body);

    // ---- message-level checks (before any handler runs) -------------------------------------------------------------------

    [Fact]
    public async Task Create_in_a_granted_company_succeeds_and_persists()
    {
        var response = await PostAsync(Accountant(), "/api/invoices", new { companyId = Companies.A, number = "A-NEW", amount = 10 });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Host.WithDb(db => db.Invoices.CountAsync(i => i.Number == "A-NEW"))).Should().Be(1);
    }

    [Theory]
    [InlineData("b")]    // read and approve are granted there, create is not
    [InlineData("c")]    // nothing is granted there
    public async Task Create_target_outside_the_create_scope_is_403_and_the_handler_never_runs(string company)
    {
        var companyId = company == "b" ? Companies.B : Companies.C;

        var response = await PostAsync(Accountant(), "/api/invoices", new { companyId, number = "DENIED", amount = 10 });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Host.WithDb(db => db.Invoices.CountAsync(i => i.Number == "DENIED"))).Should().Be(0);
    }

    [Fact]
    public async Task Delete_is_not_granted_so_it_is_403_and_the_row_stays()
    {
        var response = await PostAsync(Accountant(), "/api/invoices/delete", new { invoiceId = Seed.A1 });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Host.WithDb(db => db.Invoices.CountAsync(i => i.Id == Seed.A1))).Should().Be(1);
    }

    // ---- filtered lists: before paging and count --------------------------------------------------------------------------

    [Fact]
    public async Task List_contains_exactly_the_invoices_of_the_read_scope()
    {
        var page = await Accountant().GetFromJsonAsync<InvoicePage>("/api/invoices?skip=0&take=50", Json);

        page!.Total.Should().Be(6);
        page.Items.Select(i => i.Id).Should().BeEquivalentTo([Seed.A1, Seed.A2, Seed.A3, Seed.B1, Seed.B2, Seed.B3]);
    }

    [Fact]
    public async Task Paging_and_total_apply_to_the_authorized_rows_only()
    {
        var page = await Accountant().GetFromJsonAsync<InvoicePage>("/api/invoices?skip=4&take=5", Json);

        page!.Total.Should().Be(6);
        page.Items.Select(i => i.Number).Should().Equal("B-002", "B-003");   // ordered by number, the foreign C-001 never takes a slot
    }

    // ---- read by id: no existence leak ----------------------------------------------------------------------------------

    [Fact]
    public async Task Read_by_id_returns_a_visible_invoice()
    {
        var dto = await Accountant().GetFromJsonAsync<InvoiceDto>($"/api/invoices/{Seed.B2}", Json);

        dto!.Number.Should().Be("B-002");
    }

    [Fact]
    public async Task Absent_and_invisible_invoices_give_the_same_404()
    {
        var client = Accountant();

        var absent = await client.GetAsync($"/api/invoices/{Seed.Absent}");
        var invisible = await client.GetAsync($"/api/invoices/{Seed.C1}");

        absent.StatusCode.Should().Be(HttpStatusCode.NotFound);
        invisible.StatusCode.Should().Be(HttpStatusCode.NotFound);
        Detail(await invisible.Content.ReadAsStringAsync()).Should().Be($"Invoice {Seed.C1} not found.");
        Detail(await absent.Content.ReadAsStringAsync()).Should().Be($"Invoice {Seed.Absent} not found.");
    }

    // ---- update and destination change --------------------------------------------------------------------------------------

    [Fact]
    public async Task Update_in_the_update_scope_succeeds()
    {
        var response = await PostAsync(Accountant(), "/api/invoices/change-amount", new { invoiceId = Seed.A1, amount = 123 });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Host.WithDb(db => db.Invoices.Where(i => i.Id == Seed.A1).Select(i => i.Amount).SingleAsync())).Should().Be(123m);
    }

    [Fact]
    public async Task Update_of_a_readable_but_not_updatable_invoice_is_404_and_changes_nothing()
    {
        var response = await PostAsync(Accountant(), "/api/invoices/change-amount", new { invoiceId = Seed.B2, amount = 1 });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Host.WithDb(db => db.Invoices.Where(i => i.Id == Seed.B2).Select(i => i.Amount).SingleAsync())).Should().Be(300m);
    }

    [Fact]
    public async Task Moving_an_invoice_to_a_company_without_update_access_is_403_and_the_invoice_stays()
    {
        var response = await PostAsync(Accountant(), "/api/invoices/move", new { invoiceId = Seed.A1, newCompanyId = Companies.B });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Host.WithDb(db => db.Invoices.Where(i => i.Id == Seed.A1).Select(i => i.CompanyId).SingleAsync())).Should().Be(Companies.A);
    }

    [Fact]
    public async Task Moving_an_invoice_between_two_companies_with_update_access_persists_the_new_company()
    {
        var client = Host.Client(fixture.MoverToken);

        var response = await PostAsync(client, "/api/invoices/move", new { invoiceId = Seed.A1, newCompanyId = Companies.B });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Host.WithDb(db => db.Invoices.Where(i => i.Id == Seed.A1).Select(i => i.CompanyId).SingleAsync())).Should().Be(Companies.B);
    }

    // ---- approval and the approval-limit rule -----------------------------------------------------------------------------

    [Fact]
    public async Task Approve_in_the_approve_scope_within_the_limit_succeeds()
    {
        var response = await PostAsync(Accountant(), "/api/invoices/approve", new { invoiceId = Seed.B1 });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Host.WithDb(db => db.Invoices.Where(i => i.Id == Seed.B1).Select(i => i.Status).SingleAsync())).Should().Be(InvoiceStatus.Issued);
    }

    [Fact]
    public async Task Approve_above_the_approval_limit_is_404_and_the_invoice_stays_a_draft()
    {
        var response = await PostAsync(Accountant(), "/api/invoices/approve", new { invoiceId = Seed.B3 });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Host.WithDb(db => db.Invoices.Where(i => i.Id == Seed.B3).Select(i => i.Status).SingleAsync())).Should().Be(InvoiceStatus.Draft);
    }

    [Fact]
    public async Task Approve_outside_the_approve_scope_is_404()
    {
        var response = await PostAsync(Accountant(), "/api/invoices/approve", new { invoiceId = Seed.A3 });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Host.WithDb(db => db.Invoices.Where(i => i.Id == Seed.A3).Select(i => i.Status).SingleAsync())).Should().Be(InvoiceStatus.Draft);
    }

    // ---- point checks agree with collection checks ------------------------------------------------------------------------

    [Fact]
    public async Task Point_checks_agree_with_the_filtered_collections_for_every_permission()
    {
        using var scope = Host.Services.CreateScope();
        var frames = scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>();
        var authorizer = scope.ServiceProvider.GetRequiredService<IAuthorizer>();
        var db = scope.ServiceProvider.GetRequiredService<ServiceA::NEvo.ExampleApp.ServiceA.Api.Database.ExampleDbContext>();
        var identity = ExecutionIdentity.For(new Principal(PrincipalKind.User, "anna"), AccountantClaims());
        var all = await db.Invoices.AsNoTracking().ToListAsync();

        using var _ = frames.Begin(identity);

        await AssertAgreeAsync<ReadInvoices>(authorizer, db, all, [Seed.A1, Seed.A2, Seed.A3, Seed.B1, Seed.B2, Seed.B3]);
        await AssertAgreeAsync<UpdateInvoices>(authorizer, db, all, [Seed.A1, Seed.A2, Seed.A3]);
        await AssertAgreeAsync<ApproveInvoices>(authorizer, db, all, [Seed.B1, Seed.B2]);   // B3 is above the approval limit
        await AssertAgreeAsync<DeleteInvoices>(authorizer, db, all, []);
    }

    private static async Task AssertAgreeAsync<TPermission>(IAuthorizer authorizer, ServiceA::NEvo.ExampleApp.ServiceA.Api.Database.ExampleDbContext db, List<Invoice> all, Guid[] expected)
        where TPermission : IPermissionDefinition
    {
        var request = authorizer.For<TPermission>();
        var points = new List<Guid>();
        foreach (var invoice in all)
        {
            var allowed = (await request.IsAllowedAsync(invoice, CancellationToken.None)).Match(r => r, e => throw e);
            if (allowed)
                points.Add(invoice.Id);
        }

        var listed = await request.Query(db.Invoices).AsNoTracking().Select(i => i.Id).ToListAsync(CancellationToken.None);

        points.Should().BeEquivalentTo(expected, typeof(TPermission).Name);
        listed.Match(l => l, e => throw e).Should().BeEquivalentTo(points, typeof(TPermission).Name + " (collection)");
    }

    private ClaimsPrincipal AccountantClaims()
        => Host.Mode == "claims-roles"
            ? new ClaimsPrincipal(new ClaimsIdentity([new Claim("role", ServiceAHost.AccountantRoleClaim)], "test"))
            : new ClaimsPrincipal(new ClaimsIdentity([], "test"));

    // ---- authentication and trust ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Requests_without_a_token_are_401()
    {
        (await Host.Client(null).GetAsync("/api/invoices")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_foreign_signed_token_with_role_claims_is_401()
    {
        var token = ServiceAHost.Sign(Host.ForeignKey, fixture.Issuer, "anna", [ServiceAHost.AccountantRoleClaim], fixture.Audience);

        (await Host.Client(token).GetAsync("/api/invoices")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task An_unsigned_token_with_role_claims_is_401()
    {
        var token = ServiceAHost.Sign([], fixture.Issuer, "anna", [ServiceAHost.AccountantRoleClaim], fixture.Audience, unsigned: true);

        (await Host.Client(token).GetAsync("/api/invoices")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_client_header_cannot_add_roles()
    {
        var client = Host.Client(fixture.NobodyToken);
        client.DefaultRequestHeaders.Add("role", ServiceAHost.AccountantRoleClaim);
        client.DefaultRequestHeaders.Add("X-Roles", "accountant");
        client.DefaultRequestHeaders.Add("user-context", "{\"roles\":[\"accountant\"]}");

        (await client.GetAsync("/api/invoices")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task An_authenticated_caller_without_any_grant_is_403_on_commands_and_queries()
    {
        var client = Host.Client(fixture.NobodyToken);

        (await client.GetAsync("/api/invoices")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync($"/api/invoices/{Seed.A1}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await PostAsync(client, "/api/invoices", new { companyId = Companies.A, number = "X", amount = 1 })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string? Detail(string problem) => JsonDocument.Parse(problem).RootElement.GetProperty("detail").GetString();
}

public sealed class ClaimsRolesInvoiceTests(ClaimsRolesFixture fixture) : InvoiceScenarioTests(fixture), IClassFixture<ClaimsRolesFixture>
{
    [Fact]
    public async Task Without_the_role_claim_the_token_has_no_access_even_for_a_configured_subject()
    {
        // 'anna' is assigned in configuration, but this mode never reads that assignment: only validated role claims count.
        (await Host.Client(Host.Token("anna")).GetAsync("/api/invoices")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_bare_role_claim_has_no_scope_and_so_no_access_to_scoped_permissions()
    {
        (await Host.Client(Host.Token("anna", "accountant")).GetAsync("/api/invoices")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_role_claim_scoped_to_one_company_sees_only_that_company()
    {
        var token = Host.Token("carol", $"accountant;company={Companies.B}");

        var page = await Host.Client(token).GetFromJsonAsync<InvoicePage>("/api/invoices?skip=0&take=50", new JsonSerializerOptions(JsonSerializerDefaults.Web));

        page!.Items.Select(i => i.Id).Should().BeEquivalentTo([Seed.B1, Seed.B2, Seed.B3]);
    }
}

public sealed class LocalRolesInvoiceTests(LocalRolesFixture fixture) : InvoiceScenarioTests(fixture), IClassFixture<LocalRolesFixture>
{
    [Fact]
    public async Task A_role_claim_grants_nothing_in_this_mode()
    {
        var token = Host.Token("mallory", ServiceAHost.AccountantRoleClaim, "accountant");

        (await Host.Client(token).GetAsync("/api/invoices")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_role_claim_on_the_assigned_subject_adds_nothing_to_the_configured_scope()
    {
        // anna is assigned A and B in configuration; a role claim naming C must not widen that.
        var token = Host.Token("anna", $"accountant;company={Companies.C}");

        var page = await Host.Client(token).GetFromJsonAsync<InvoicePage>("/api/invoices?skip=0&take=50", new JsonSerializerOptions(JsonSerializerDefaults.Web));

        page!.Items.Select(i => i.Id).Should().NotContain(Seed.C1);
        page.Total.Should().Be(6);
    }
}
