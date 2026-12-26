using NEvo.Authorization.Extensibility;
using System.Security.Claims;
using FluentAssertions;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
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

    private static void AccountantRole(LocalRolesBuilder roles)
        => roles.Role("accountant").Grants<ReadInvoices>().Grants<CreateInvoices>().Grants<UpdateInvoices>().Grants<ApproveInvoices>();

    [Fact]
    public async Task Scoped_claim_value_keeps_the_role_and_its_scope_together()
    {
        using var provider = Build(roles =>
        {
            AccountantRole(roles);
            roles.AssignFromScopedClaim();
        });
        var value = $"accountant;company={CompanyA},{CompanyB};invoices.create:company={CompanyA};invoices.update:company={CompanyA};invoices.approve:company={CompanyB}";

        var (_, result) = await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", value)));

        result.Diagnostics.Should().BeEmpty();
        result.Grants.Single(g => g.Permission == Id<ReadInvoices>()).Constraints["company"].Should().Be(Values(CompanyA, CompanyB));
        result.Grants.Single(g => g.Permission == Id<CreateInvoices>()).Constraints["company"].Should().Be(Values(CompanyA));
        result.Grants.Single(g => g.Permission == Id<UpdateInvoices>()).Constraints["company"].Should().Be(Values(CompanyA));
        result.Grants.Single(g => g.Permission == Id<ApproveInvoices>()).Constraints["company"].Should().Be(Values(CompanyB));
    }

    [Fact]
    public async Task Independent_claims_are_never_crossed_into_a_scope()
    {
        using var provider = Build(roles =>
        {
            AccountantRole(roles);
            roles.AssignFromScopedClaim();
        });
        var claims = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("role", "accountant"), new Claim("company", CompanyA.ToString())], "test"));

        var (_, result) = await Resolve(provider, ExecutionIdentity.For(Anna, claims));

        result.Grants.Should().BeEmpty();   // the bare role is unscoped, the company claim is not a scope source
    }

    [Fact]
    public async Task Two_scoped_claim_values_stay_two_separate_grants()
    {
        using var provider = Build(roles =>
        {
            roles.Role("reader").Grants<ReadInvoices>();
            roles.AssignFromScopedClaim();
        });

        var (_, result) = await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", $"reader;company={CompanyA}", $"reader;company={CompanyB}")));

        result.Grants.Should().HaveCount(2);
        result.Grants.Select(g => ((ScopeConstraint.Values)g.Constraints["company"]).Items.Single())
            .Should().BeEquivalentTo([CompanyA.ToString(), CompanyB.ToString()]);
    }

    [Theory]
    [InlineData("reader;company")]
    [InlineData("reader;company=")]
    [InlineData("reader;company=,")]
    [InlineData("reader;=a")]
    [InlineData("reader;company=a;company=b")]
    [InlineData("reader;Bad.Perm:company=a")]
    [InlineData("reader;invoices.read:company=a;invoices.read:company=b")]
    [InlineData(";company=a")]
    [InlineData(" reader;company=a")]
    [InlineData("unknown;company=a")]
    public async Task Malformed_or_unknown_scoped_claim_values_grant_nothing(string value)
    {
        using var provider = Build(roles =>
        {
            roles.Role("reader").Grants<ReadInvoices>();
            roles.AssignFromScopedClaim();
        });

        var (_, result) = await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", value)));

        result.Grants.Should().BeEmpty();
    }

    [Theory]
    [InlineData("invoices.updat")]       // a mistyped, well-formed id
    [InlineData("invoices.approve")]     // registered, but not granted by this role
    public async Task A_restriction_on_a_permission_the_role_does_not_grant_makes_the_value_grant_nothing(string permission)
    {
        using var provider = Build(roles =>
        {
            roles.Role("editor").Grants<ReadInvoices>().Grants<UpdateInvoices>();
            roles.AssignFromScopedClaim();
        });

        var value = $"editor;company={CompanyA},{CompanyB};{permission}:company={CompanyA}";
        var (_, result) = await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", value)));

        result.Grants.Should().BeEmpty();
    }

    [Fact]
    public async Task Scoped_claim_value_needs_an_explicit_star_for_unrestricted()
    {
        using var provider = Build(roles =>
        {
            roles.Role("reader").Grants<ReadInvoices>();
            roles.AssignFromScopedClaim();
        });

        (await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", "reader")))).Result.Grants.Should().BeEmpty();
        (await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", "reader;company=*")))).Result.Grants
            .Should().ContainSingle().Which.Constraints["company"].Should().BeOfType<ScopeConstraint.Unrestricted>();
    }

    [Fact]
    public async Task Restriction_outside_the_claim_scope_ignores_the_whole_value()
    {
        using var provider = Build(roles =>
        {
            roles.Role("reader").Grants<ReadInvoices>();
            roles.AssignFromScopedClaim();
        });

        var (_, result) = await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", $"reader;company={CompanyA};invoices.read:company={CompanyB}")));

        result.Grants.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(d => d.Kind == GrantDiagnosticKind.RestrictionNotSubset);
    }

    [Fact]
    public async Task Configured_claim_scope_applies_to_every_role_of_the_claim_type()
    {
        using var provider = Build(roles =>
        {
            roles.Role("reader").Grants<ReadInvoices>();
            roles.AssignFromClaim("role", a => a.Scope(InvoiceScopes.Company, CompanyA));
        });

        var (_, result) = await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", "reader")));

        result.Grants.Should().ContainSingle().Which.Constraints["company"].Should().Be(Values(CompanyA));
    }

    [Fact]
    public async Task Scoped_claims_are_ignored_for_a_delegated_subject()
    {
        using var provider = Build(roles =>
        {
            roles.Role("reader").Grants<ReadInvoices>();
            roles.AssignFromScopedClaim();
        });

        var delegated = ExecutionIdentity.For(Anna, ClaimsWith("role", $"reader;company={CompanyA}")) with { Subject = Bob };
        var response = await provider.GetRequiredService<IAccessProvider>().ResolveAsync(new AccessRequest(delegated), CancellationToken.None);

        response.IsLeft.Should().BeTrue();
    }

    [Fact]
    public void Claim_type_cannot_be_assigned_with_two_different_scopings()
    {
        var act = () => new LocalRolesBuilder().AssignFromClaim("role").AssignFromScopedClaim("role");

        act.Should().Throw<AuthorizationConfigurationException>();
    }

    [Fact]
    public async Task BindConfiguration_reads_the_scoped_claim_type()
    {
        var root = new FakeSection("Auth");
        root.Set("ScopedClaimType", "role");
        root.Section("Roles").Section("reader").Array("Permissions", "invoices.read");

        using var provider = Build(roles => roles.BindConfiguration(root));

        var (_, result) = await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", $"reader;company={CompanyA}")));

        result.Grants.Should().ContainSingle().Which.Constraints["company"].Should().Be(Values(CompanyA));
    }

    /// <summary>Starts a host's validation; returns the Warnings logged, also after the options were validated again.</summary>
    private static List<string> StartupWarnings(Action<LocalRolesBuilder> roles)
    {
        var logger = new CapturingValidatorLogger();
        using var provider = Build(roles, a => a.Services.AddSingleton<ILogger<AuthorizationStartupValidator>>(logger));

        _ = provider.GetRequiredService<IOptions<NevoAuthorizationOptions>>().Value;
        using var scope = provider.CreateScope();
        _ = scope.ServiceProvider.GetRequiredService<IOptionsSnapshot<NevoAuthorizationOptions>>().Value;

        return logger.Warnings;
    }

    private static Action StrictStartup(Action<LocalRolesBuilder> roles) => () =>
    {
        using var provider = Build(roles, a => a.Configure(o => o.StrictGrantDiagnostics = true));
        _ = provider.GetRequiredService<IOptions<NevoAuthorizationOptions>>().Value;
    };

    private static void EditorAssignedWithARestrictionItDoesNotGrant(LocalRolesBuilder roles)
    {
        roles.Role("editor").Grants<ReadInvoices>().Grants<UpdateInvoices>();
        roles.Role("approver").Grants<ApproveInvoices>();
        roles.Assign(Anna, "editor", a => a
            .Scope(InvoiceScopes.Company, CompanyA, CompanyB)
            .Restrict<ApproveInvoices, Guid>(InvoiceScopes.Company, CompanyA));
    }

    private static void ConfiguredAssignmentWithAMistypedRestriction(LocalRolesBuilder roles)
    {
        var root = new FakeSection("Auth");
        root.Section("Roles").Section("editor").Array("Permissions", "invoices.read", "invoices.update");
        var assignment = root.Section("Assignments").Section("0");
        assignment.Set("Principal", "user:anna");
        assignment.Set("Role", "editor");
        assignment.Section("Scope").Array("company", W(CompanyA), W(CompanyB));
        assignment.Section("Restrictions").Section("invoices.updat").Array("company", W(CompanyA));
        roles.BindConfiguration(root);
    }

    [Theory]
    [InlineData(false, "invoices.approve")]
    [InlineData(true, "invoices.updat")]
    public async Task An_assignment_restricting_a_permission_its_role_does_not_grant_gives_nothing(bool fromConfiguration, string permission)
    {
        Action<LocalRolesBuilder> roles = fromConfiguration
            ? ConfiguredAssignmentWithAMistypedRestriction
            : EditorAssignedWithARestrictionItDoesNotGrant;
        using var provider = Build(roles);

        (await Resolve(provider, ExecutionIdentity.For(Anna))).Result.Grants.Should().BeEmpty();
        StrictStartup(roles).Should().Throw<AuthorizationConfigurationException>()
            .WithMessage($"*RestrictionOnUngrantedPermission*{permission}*");
        StartupWarnings(roles).Should().ContainSingle()
            .Which.Should().Contain("RestrictionOnUngrantedPermission").And.Contain(permission);
    }

    [Fact]
    public async Task A_claim_restriction_applies_to_the_roles_that_grant_the_permission_only()
    {
        static void Roles(LocalRolesBuilder roles)
        {
            roles.Role("reader").Grants<ReadInvoices>();
            roles.Role("editor").Grants<ReadInvoices>().Grants<UpdateInvoices>();
            roles.AssignFromClaim("role", a => a
                .Scope(InvoiceScopes.Company, CompanyA, CompanyB)
                .Restrict<UpdateInvoices, Guid>(InvoiceScopes.Company, CompanyA));
        }

        using var provider = Build(Roles);

        var reader = (await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", "reader")))).Result;
        reader.Grants.Should().ContainSingle().Which.Constraints["company"].Should().Be(Values(CompanyA, CompanyB));
        var editor = (await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", "editor")))).Result;
        editor.Grants.Single(g => g.Permission == Id<ReadInvoices>()).Constraints["company"].Should().Be(Values(CompanyA, CompanyB));
        editor.Grants.Single(g => g.Permission == Id<UpdateInvoices>()).Constraints["company"].Should().Be(Values(CompanyA));
        StrictStartup(Roles).Should().NotThrow();
        StartupWarnings(Roles).Should().BeEmpty();
    }

    [Fact]
    public async Task A_claim_restriction_outside_the_scope_ignores_only_the_roles_that_grant_the_permission()
    {
        using var provider = Build(roles =>
        {
            roles.Role("reader").Grants<ReadInvoices>();
            roles.Role("editor").Grants<ReadInvoices>().Grants<UpdateInvoices>();
            roles.AssignFromClaim("role", a => a
                .Scope(InvoiceScopes.Company, CompanyA)
                .Restrict<UpdateInvoices, Guid>(InvoiceScopes.Company, CompanyB));
        });

        var reader = (await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", "reader")))).Result;
        var editor = (await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", "editor")))).Result;

        var read = reader.Grants.Should().ContainSingle().Subject;
        read.Permission.Should().Be(Id<ReadInvoices>());
        read.Constraints["company"].Should().Be(Values(CompanyA));
        reader.Diagnostics.Should().BeEmpty();
        editor.Grants.Should().BeEmpty();
        editor.Diagnostics.Should().ContainSingle(d => d.Kind == GrantDiagnosticKind.RestrictionNotSubset);
    }

    [Fact]
    public async Task A_claim_restriction_on_a_permission_no_role_grants_gives_nothing_from_that_claim()
    {
        static void Roles(LocalRolesBuilder roles)
        {
            roles.Role("reader").Grants<ReadInvoices>();
            roles.Role("exporter").Grants<ExportReports>();
            roles.AssignFromClaim("role", a => a
                .Scope(InvoiceScopes.Company, CompanyA)
                .Restrict<UpdateInvoices, Guid>(InvoiceScopes.Company, CompanyA));
        }

        using var provider = Build(Roles);

        (await Resolve(provider, ExecutionIdentity.For(Anna, ClaimsWith("role", "reader", "exporter")))).Result.Grants.Should().BeEmpty();
        provider.GetRequiredService<IAccessProvider>().Capabilities.Should().Be(AccessProviderCapabilities.Grants);
        StrictStartup(Roles).Should().Throw<AuthorizationConfigurationException>()
            .WithMessage("*RestrictionOnUngrantedPermission*invoices.update*");
        StartupWarnings(Roles).Should().ContainSingle()
            .Which.Should().Contain("RestrictionOnUngrantedPermission").And.Contain("invoices.update");
    }

    private sealed class CapturingValidatorLogger : ILogger<AuthorizationStartupValidator>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
                Warnings.Add(formatter(state, exception));
        }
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
