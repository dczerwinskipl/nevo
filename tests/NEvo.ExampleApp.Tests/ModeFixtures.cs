using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Xunit;

namespace NEvo.ExampleApp.Tests;

/// <summary>One mode of the example host with the callers of the scenario, each with a token of the mode's trusted issuer.</summary>
public abstract class ModeFixture : IAsyncLifetime
{
    public ServiceAHost Host { get; protected set; } = default!;

    /// <summary>anna: reads A and B, creates and updates in A, approves in B.</summary>
    public string AccountantToken { get; protected set; } = "";

    /// <summary>mover: accountant of A and B without restrictions.</summary>
    public string MoverToken { get; protected set; } = "";

    /// <summary>An authenticated caller without any grant.</summary>
    public string NobodyToken { get; protected set; } = "";

    public virtual string Issuer => ServiceAHost.UserJwtsIssuer;

    public virtual string Audience => ServiceAHost.Audience;

    public abstract Task InitializeAsync();

    public virtual async Task DisposeAsync() => await Host.DisposeAsync();
}

public sealed class ClaimsRolesFixture : ModeFixture
{
    public override Task InitializeAsync()
    {
        Host = new ServiceAHost("claims-roles");
        AccountantToken = Host.Token("anna", ServiceAHost.AccountantRoleClaim);
        MoverToken = Host.Token("mover", $"accountant;company={Companies.A},{Companies.B}");
        NobodyToken = Host.Token("nobody");
        return Task.CompletedTask;
    }
}

public sealed class LocalRolesFixture : ModeFixture
{
    // The configuration assigns the roles to 'anna' and 'mover'; the tokens carry only the subject.
    public override Task InitializeAsync()
    {
        Host = new ServiceAHost("local-roles");
        AccountantToken = Host.Token("anna");
        MoverToken = Host.Token("mover");
        NobodyToken = Host.Token("nobody");
        return Task.CompletedTask;
    }
}

/// <summary>
/// The walkthrough of embedded IAM: the bootstrapped administrator creates the accounts at the identity host and gives access through the
/// IAM management endpoints of ServiceA. Nothing is written to a database directly.
/// </summary>
public sealed class EmbeddedIamFixture : ModeFixture
{
    public ExampleIdentityHost Identity { get; private set; } = default!;

    public string AdminToken { get; private set; } = "";

    public override string Issuer => ExampleIdentityHost.Issuer;

    public override string Audience => ExampleIdentityHost.Audience;

    public override async Task InitializeAsync()
    {
        Identity = await ExampleIdentityHost.StartAsync();
        Host = new ServiceAHost("embedded-iam", Identity);

        await Identity.SetPasswordAsync("admin");
        AdminToken = await Identity.PasswordTokenAsync("admin");
        foreach (var user in new[] { "anna", "mover", "nobody" })
            await Identity.CreateAccountAsync(AdminToken, user);

        await AssignAsync(IamRequests.Accountant("anna"));
        await AssignAsync(IamRequests.AssignRole("mover", "accountant", [Companies.A, Companies.B]));

        AccountantToken = await Identity.PasswordTokenAsync("anna");
        MoverToken = await Identity.PasswordTokenAsync("mover");
        NobodyToken = await Identity.PasswordTokenAsync("nobody");
    }

    private async Task AssignAsync(object assignment)
    {
        var response = await Host.Client(AdminToken).PostAsJsonAsync("/iam/assignments", assignment);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    public override async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await Identity.DisposeAsync();
    }
}

/// <summary>Bodies of the IAM management endpoints, as in the walkthrough.</summary>
internal static class IamRequests
{
    /// <summary>The scenario's accountant: scope A and B; create and update only in A, approve only in B.</summary>
    public static object Accountant(string user) => AssignRole(user, "accountant", [Companies.A, Companies.B], new Dictionary<string, object>
    {
        ["invoices.create"] = Scope(Companies.A),
        ["invoices.update"] = Scope(Companies.A),
        ["invoices.approve"] = Scope(Companies.B)
    });

    public static object AssignRole(string user, string role, Guid[] companies, Dictionary<string, object>? restrictions = null)
        => new { subject = User(user), roleId = role, scope = companies.Length == 0 ? new { dimensions = new { } } : Scope(companies), restrictions };

    public static object Grant(string user, string permission, params Guid[] companies)
        => new { subject = User(user), permission, scope = Scope(companies) };

    private static object User(string id) => new { kind = "user", id };

    private static object Scope(params Guid[] companies)
        => new { dimensions = new { company = new { values = companies, unrestricted = false } } };
}
