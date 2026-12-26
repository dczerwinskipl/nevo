using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace NEvo.Iam.Web.Tests;

public sealed class IamEndpointTests : IAsyncLifetime
{
    private const string Admin = IamWebHost.Admin;
    private const string Target = "target";

    private static readonly object Unscoped = new { dimensions = new Dictionary<string, object>() };

    private readonly IamWebHost _host = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _host.DisposeAsync();

    /// <summary>One valid request per endpoint; a null body is a GET.</summary>
    private static readonly Dictionary<string, Func<Setup, (string Path, object? Body)>> Endpoints = new()
    {
        ["/catalog"] = _ => ("/iam/catalog", null),
        ["/roles (read)"] = _ => ("/iam/roles", null),
        ["/access"] = _ => ($"/iam/access?kind=user&id={Target}", null),
        ["/audit"] = _ => ("/iam/audit?from=2000-01-01T00:00:00Z&take=10", null),
        ["/roles (create)"] = _ => ("/iam/roles", new { roleId = "created", displayName = "Created", permissions = new[] { "reports.read" } }),
        ["/roles/permissions"] = _ => ("/iam/roles/permissions", new { roleId = "existing", permissions = new[] { "reports.export" } }),
        ["/role-template-proposals/apply"] = s => ("/iam/role-template-proposals/apply", new { proposalId = s.ProposalId }),
        ["/role-template-proposals/dismiss"] = s => ("/iam/role-template-proposals/dismiss", new { proposalId = s.ProposalId }),
        ["/assignments"] = _ => ("/iam/assignments", Assignment(Target, "accountant")),
        ["/assignments/revoke"] = s => ("/iam/assignments/revoke", new { assignmentId = s.AssignmentId }),
        ["/grants"] = _ => ("/iam/grants", Grant(Target, "reports.read")),
        ["/grants/revoke"] = s => ("/iam/grants/revoke", new { grantId = s.GrantId })
    };

    public static TheoryData<string> EndpointNames
    {
        get
        {
            var names = new TheoryData<string>();
            foreach (var name in Endpoints.Keys)
                names.Add(name);
            return names;
        }
    }

    private sealed record Setup(string ProposalId, string AssignmentId, string GrantId);

    private static object Assignment(string user, string role)
        => new { subject = new SubjectRef("user", user), roleId = role, scope = Unscoped };

    private static object Grant(string user, string permission)
        => new { subject = new SubjectRef("user", user), permission, scope = Unscoped };

    /// <summary>A role, an assignment, a direct grant and a pending template proposal, all made through the API.</summary>
    private async Task<Setup> ArrangeAsync()
    {
        await _host.StartAsync();
        await _host.PostAsync("/iam/roles", new { roleId = "existing", displayName = "Existing", permissions = new[] { "reports.read" } });
        await _host.PostAsync("/iam/assignments", Assignment(Target, "existing"));
        await _host.PostAsync("/iam/grants", Grant(Target, "reports.export"));
        await _host.StartAsync(exportInTemplate: true);

        var access = await _host.AccessOf(Target);
        var proposal = (await _host.Roles()).Single(r => r.RoleId == "accountant").PendingProposals.Single();
        return new Setup(proposal.ProposalId, access.Assignments.Single().AssignmentId, access.Grants.Single().GrantId);
    }

    [Theory]
    [MemberData(nameof(EndpointNames))]
    public async Task Endpoint_requires_authentication_and_its_permission(string name)
    {
        var (path, body) = Endpoints[name](await ArrangeAsync());

        (await _host.SendAsync(null, path, body)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var denials = (await _host.Denials()).Count;

        (await _host.SendAsync("nobody", path, body)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // A denied command reaches the message pipeline and is audited; a query is rejected without a record.
        (await _host.Denials()).Should().HaveCount(denials + (body is null ? 0 : 1));

        var granted = await _host.SendAsync(Admin, path, body);
        granted.StatusCode.Should().Be(HttpStatusCode.OK, await granted.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Every_mapped_endpoint_is_covered_and_requires_authorization()
    {
        await _host.StartAsync();

        var endpoints = ((IEndpointRouteBuilder)_host.App).DataSources.SelectMany(d => d.Endpoints).ToList();

        endpoints.Should().HaveCount(Endpoints.Count);
        endpoints.Should().OnlyContain(e => e.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>() != null);
    }

    [Fact]
    public async Task Prefix_can_be_changed()
    {
        await _host.StartAsync(prefix: "/admin/access-control");

        (await _host.SendAsync(Admin, "/admin/access-control/catalog")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _host.SendAsync(Admin, "/iam/catalog")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/iam/grants")]
    [InlineData("/iam/assignments")]
    public async Task Anti_escalation_attempt_is_forbidden_changes_nothing_and_is_audited_once(string path)
    {
        const string delegated = "delegate";
        await _host.StartAsync();
        await _host.PostAsync("/iam/grants", Grant(delegated, "iam.access.manage"));
        var before = await _host.AccessOf(delegated);
        var denials = (await _host.Denials()).Count;

        var body = path == "/iam/grants" ? Grant(delegated, "reports.export") : Assignment(delegated, "iam-administrator");
        var response = await _host.SendAsync(delegated, path, body);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _host.AccessOf(delegated)).Should().BeEquivalentTo(before);
        var recorded = await _host.Denials();
        recorded.Should().HaveCount(denials + 1);
        recorded.Should().ContainSingle(a => a.Actor == new SubjectRef("user", delegated));
    }

    [Fact]
    public async Task Role_conflict_is_409_and_changes_nothing()
    {
        await _host.StartAsync();
        await _host.PostAsync("/iam/roles", new { roleId = "existing", displayName = "Existing", permissions = new[] { "reports.read" } });
        _host.StaleRole.Arm();

        var response = await _host.SendAsync(Admin, "/iam/assignments", Assignment(Target, "existing"));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync());
        // The members of NEvo.Messaging.Web's answer.
        var members = (await response.Content.ReadFromJsonAsync<Dictionary<string, JsonElement>>())!;
        members.Keys.Should().BeEquivalentTo("type", "title", "status", "detail", "nevoOutcome", "nevoCode");
        members["title"].GetString().Should().Be("Conflict");
        members["status"].GetInt32().Should().Be(409);
        members["detail"].GetString().Should().Be("Role 'existing' was changed by another operation; nothing was saved. Send the command again.");
        members["nevoOutcome"].GetString().Should().Be("refused");
        members["nevoCode"].GetString().Should().Be("concurrency-conflict");
        (await _host.AccessOf(Target)).Assignments.Should().BeEmpty();
    }

    [Fact]
    public async Task Failure_other_than_denial_is_500()
    {
        await _host.StartAsync();

        var response = await _host.SendAsync(Admin, "/iam/assignments/revoke", new { assignmentId = Guid.NewGuid().ToString("D") });

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
    }

    [Theory]
    [InlineData(false, true, true, "AddNevoIam")]
    [InlineData(true, false, true, "AddCommands")]
    [InlineData(true, true, false, "AddQueries")]
    public async Task Missing_registration_fails_when_the_endpoints_are_mapped(bool iam, bool commands, bool queries, string missing)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddMessages();
        if (commands)
            builder.Services.AddCommands();
        if (queries)
            builder.Services.AddQueries();
        if (iam)
            builder.Services.AddNevoIam(builder.Configuration, _ => { });
        await using var app = builder.Build();

        var map = () => app.MapNevoIam();

        map.Should().Throw<InvalidOperationException>().WithMessage($"*{missing}*");
    }
}
