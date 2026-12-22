using NEvo.Authorization.Extensibility;
using System.Security.Claims;
using FluentAssertions;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static NEvo.Authorization.Tests.TestData;

namespace NEvo.Authorization.Tests;

public class LocalRolesTests
{
    private static readonly Principal Anna = new(PrincipalKind.User, "anna");
    private static readonly Principal Bob = new(PrincipalKind.User, "bob");
    private static readonly Principal ServiceAnna = new(PrincipalKind.Service, "anna");

    private static ServiceProvider Build(Action<LocalRolesBuilder> roles, Action<NevoAuthorizationBuilder>? more = null)
        => new ServiceCollection()
            .AddNevoAuthorization(a =>
            {
                a.AddPermissionsFrom(typeof(ReadInvoices).Assembly).UseLocalRoles(roles);
                more?.Invoke(a);
            })
            .BuildServiceProvider();

    private static async Task<(AccessSource Source, NormalizationResult Result)> Resolve(ServiceProvider provider, ExecutionIdentity identity)
    {
        var access = provider.GetRequiredService<IAccessProvider>();
        var source = (await access.ResolveAsync(new AccessRequest(identity), CancellationToken.None))
            .Match(s => s, e => throw e);
        return (source, GrantNormalizer.Normalize(source, provider.GetRequiredService<IPermissionRegistry>()));
    }

    private static ClaimsPrincipal ClaimsWith(string type, params string[] values)
        => new(new ClaimsIdentity(values.Select(v => new Claim(type, v)), "test"));

    [Fact]
    public async Task Api_draft_composition_compiles_and_resolves_for_the_principal()
    {
        using var provider = Build(roles =>
        {
            roles.Role("accountant").Grants<ReadInvoices>().Grants<CreateInvoices>().Grants<UpdateInvoices>().Grants<ApproveInvoices>();
            roles.Assign(Anna, "accountant", a => a
                .Scope(InvoiceScopes.Company, CompanyA, CompanyB)
                .Restrict<CreateInvoices, Guid>(InvoiceScopes.Company, CompanyA)
                .Restrict<UpdateInvoices, Guid>(InvoiceScopes.Company, CompanyA)
                .Restrict<ApproveInvoices, Guid>(InvoiceScopes.Company, CompanyB));
        });

        var (_, result) = await Resolve(provider, ExecutionIdentity.For(Anna));

        result.Diagnostics.Should().BeEmpty();
        result.Grants.Single(g => g.Permission == Id<ReadInvoices>()).Constraints["company"].Should().Be(Values(CompanyA, CompanyB));
        result.Grants.Single(g => g.Permission == Id<CreateInvoices>()).Constraints["company"].Should().Be(Values(CompanyA));
        result.Grants.Single(g => g.Permission == Id<ApproveInvoices>()).Constraints["company"].Should().Be(Values(CompanyB));
    }

    [Fact]
    public async Task Principal_keyed_assignment_applies_only_to_that_principal()
    {
        using var provider = Build(roles =>
        {
            roles.Role("r").Grants<ReadInvoices>();
            roles.Assign(Anna, "r", a => a.Scope(InvoiceScopes.Company, CompanyA));
        });

        (await Resolve(provider, ExecutionIdentity.For(Bob))).Result.Grants.Should().BeEmpty();
        (await Resolve(provider, ExecutionIdentity.For(ServiceAnna))).Result.Grants.Should().BeEmpty();
        (await Resolve(provider, ExecutionIdentity.For(Anna))).Result.Grants.Should().ContainSingle();
    }

    [Fact]
    public async Task Claim_based_assignment_uses_claim_values_as_role_ids()
    {
        using var provider = Build(roles =>
        {
            roles.Role("exporter").Grants<ExportReports>();
            roles.AssignFromClaim();
        });

        var withRole = ExecutionIdentity.For(Anna, ClaimsWith("role", "exporter", "unrelated"));
        var withoutRole = ExecutionIdentity.For(Anna, ClaimsWith("role", "other"));
        var noClaims = ExecutionIdentity.For(Anna);

        var granted = await Resolve(provider, withRole);
        granted.Result.Diagnostics.Should().BeEmpty();
        granted.Result.Grants.Should().ContainSingle().Which.Permission.Should().Be(Id<ExportReports>());
        (await Resolve(provider, withoutRole)).Result.Grants.Should().BeEmpty();
        (await Resolve(provider, noClaims)).Result.Grants.Should().BeEmpty();
    }

    [Fact]
    public async Task Claim_type_is_configurable()
    {
        using var provider = Build(roles =>
        {
            roles.Role("exporter").Grants<ExportReports>();
            roles.AssignFromClaim("groups");
        });

        (await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", "exporter")))).Result.Grants.Should().BeEmpty();
        (await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("groups", "exporter")))).Result.Grants.Should().ContainSingle();
    }

    [Fact]
    public async Task Direct_grant_for_a_principal_is_resolved()
    {
        using var provider = Build(roles =>
            roles.Grant(Anna, Id<ReadInvoices>(), c => c.Scope(InvoiceScopes.Company, CompanyC)));

        var (_, result) = await Resolve(provider, ExecutionIdentity.For(Anna));

        result.Grants.Should().ContainSingle().Which.Constraints["company"].Should().Be(Values(CompanyC));
    }

    [Fact]
    public async Task Unscoped_claim_assignment_of_a_scoped_permission_gives_no_access()
    {
        using var provider = Build(roles =>
        {
            roles.Role("reader").Grants<ReadInvoices>();
            roles.AssignFromClaim();
        });

        var (_, result) = await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", "reader")));

        result.Grants.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(d => d.Kind == GrantDiagnosticKind.MissingDeclaredDimension);
    }

    [Fact]
    public void Capabilities_include_subject_resolution_without_claim_assignments()
    {
        using var provider = Build(roles => roles.Role("r").Grants<ExportReports>());

        provider.GetRequiredService<IAccessProvider>().Capabilities
            .Should().Be(AccessProviderCapabilities.Grants | AccessProviderCapabilities.SubjectResolution);
    }

    [Fact]
    public void Capabilities_are_grants_only_with_claim_assignments()
    {
        using var provider = Build(roles => roles.AssignFromClaim());

        provider.GetRequiredService<IAccessProvider>().Capabilities.Should().Be(AccessProviderCapabilities.Grants);
    }

    [Fact]
    public async Task Subject_resolution_resolves_for_the_subject_when_supported()
    {
        using var provider = Build(roles =>
        {
            roles.Role("r").Grants<ReadInvoices>();
            roles.Assign(Bob, "r", a => a.Scope(InvoiceScopes.Company, CompanyA));
        });

        var delegated = ExecutionIdentity.For(Anna) with { Subject = Bob };
        var (_, result) = await Resolve(provider, delegated);

        result.Grants.Should().ContainSingle();
    }

    [Fact]
    public async Task Subject_resolution_fails_when_claim_assignments_are_configured()
    {
        using var provider = Build(roles => roles.AssignFromClaim());

        var delegated = ExecutionIdentity.For(Anna) with { Subject = Bob };
        var response = await provider.GetRequiredService<IAccessProvider>().ResolveAsync(new AccessRequest(delegated), CancellationToken.None);

        response.IsLeft.Should().BeTrue();
        response.IfLeft(e => e.Should().BeOfType<AccessResolutionException>()
            .Which.Failure.Should().Be(AccessResolutionFailure.SubjectResolutionNotSupported));
    }

    [Fact]
    public async Task Subject_equal_to_actor_is_not_delegation()
    {
        using var provider = Build(roles =>
        {
            roles.Role("exporter").Grants<ExportReports>();
            roles.AssignFromClaim();
        });

        var identity = ExecutionIdentity.For(Anna, ClaimsWith("role", "exporter")) with { Subject = Anna };

        (await Resolve(provider, identity)).Result.Grants.Should().ContainSingle();
    }

    [Fact]
    public async Task BindConfiguration_builds_the_same_model()
    {
        var root = new FakeSection("Auth");
        root.Set("ClaimType", "role");
        root.Section("Roles").Section("accountant").Array("Permissions", "invoices.read", "invoices.create");
        var assignment = root.Section("Assignments").Section("0");
        assignment.Set("Principal", "user:anna");
        assignment.Set("Role", "accountant");
        assignment.Section("Scope").Array("company", W(CompanyA), W(CompanyB));
        assignment.Section("Restrictions").Section("invoices.create").Array("company", W(CompanyA));
        var grant = root.Section("Grants").Section("0");
        grant.Set("Principal", "user:anna");
        grant.Set("Permission", "invoices.update");
        grant.Section("Constraints").Set("company", "*");

        using var provider = Build(roles => roles.BindConfiguration(root));

        var (_, result) = await Resolve(provider, ExecutionIdentity.For(Anna));

        result.Diagnostics.Should().BeEmpty();
        result.Grants.Single(g => g.Permission == Id<ReadInvoices>()).Constraints["company"].Should().Be(Values(CompanyA, CompanyB));
        result.Grants.Single(g => g.Permission == Id<CreateInvoices>()).Constraints["company"].Should().Be(Values(CompanyA));
        result.Grants.Single(g => g.Permission == Id<UpdateInvoices>()).Constraints["company"].Should().BeOfType<ScopeConstraint.Unrestricted>();
        provider.GetRequiredService<IAccessProvider>().Capabilities.Should().Be(AccessProviderCapabilities.Grants);
    }

    [Fact]
    public void BindConfiguration_rejects_malformed_principal_keys()
    {
        var root = new FakeSection("Auth");
        root.Section("Assignments").Section("0").Set("Principal", "nonsense");

        var act = () => new LocalRolesBuilder().BindConfiguration(root);

        act.Should().Throw<AuthorizationConfigurationException>();
    }
}
