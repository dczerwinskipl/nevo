using NEvo.Authorization.Extensibility;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace NEvo.Authorization.Tests;

public class RegistryAndStartupTests
{
    private static ServiceProvider Build(Action<NevoAuthorizationBuilder> configure)
        => new ServiceCollection().AddNevoAuthorization(configure).BuildServiceProvider();

    private static Action Validate(Action<NevoAuthorizationBuilder> configure)
        => () => Build(configure).GetRequiredService<IOptions<NevoAuthorizationOptions>>().Value.Should().NotBeNull();

    [Fact]
    public void Registry_contains_explicitly_added_permissions()
    {
        using var provider = Build(a => a.AddPermission<ReadInvoices>().AddPermission<ExportReports>().UseLocalRoles(_ => { }));

        var registry = provider.GetRequiredService<IPermissionRegistry>();

        registry.All.Select(d => d.Id.Value).Should().BeEquivalentTo("invoices.read", "reports.export");
        registry.Find(PermissionId.Parse("invoices.read")).IsSome.Should().BeTrue();
        registry.Find(PermissionId.Parse("invoices.update")).IsNone.Should().BeTrue();
    }

    [Fact]
    public void Registering_the_same_definition_twice_is_idempotent()
    {
        using var provider = Build(a => a.AddPermission<ReadInvoices>().AddPermission<ReadInvoices>().UseLocalRoles(_ => { }));

        provider.GetRequiredService<IPermissionRegistry>().All.Should().ContainSingle();
    }

    [Fact]
    public void Assembly_scan_registers_concrete_definitions_of_the_named_assembly_regardless_of_visibility()
    {
        using var provider = Build(a => a.AddPermissionsFrom(typeof(ReadInvoices).Assembly).UseLocalRoles(_ => { }));

        provider.GetRequiredService<IPermissionRegistry>().All.Select(d => d.Id.Value)
            .Should().BeEquivalentTo("invoices.read", "invoices.create", "invoices.update", "invoices.approve", "invoices.regional", "reports.export", "internal.audit");
    }

    [Fact]
    public void Assembly_scan_does_not_pick_up_definitions_from_other_assemblies()
    {
        using var provider = Build(a => a.AddPermissionsFrom(typeof(Principal).Assembly).UseLocalRoles(_ => { }));

        provider.GetRequiredService<IPermissionRegistry>().All.Should().BeEmpty();
    }

    [Fact]
    public void Duplicate_ids_fail_at_startup()
    {
        Validate(a => a.AddPermission<ReadInvoices>().AddPermission<DuplicateReadInvoices<int>>().UseLocalRoles(_ => { }))
            .Should().Throw<AuthorizationConfigurationException>().WithMessage("*invoices.read*duplicate*");
    }

    [Fact]
    public void Same_id_with_different_descriptors_fails_at_startup()
    {
        Validate(a => a.AddPermission<ReadInvoices>().AddPermission<ConflictingReadInvoices<int>>().UseLocalRoles(_ => { }))
            .Should().Throw<AuthorizationConfigurationException>().WithMessage("*invoices.read*conflicting*");
    }

    [Fact]
    public void Invalid_id_format_fails_at_startup()
    {
        Validate(a => a.AddPermission<BadIdPermission<int>>().UseLocalRoles(_ => { }))
            .Should().Throw<AuthorizationConfigurationException>().WithMessage("*NotValid*");
    }

    [Fact]
    public void Same_dimension_with_different_value_types_fails_at_startup()
    {
        Validate(a => a.AddPermission<ReadInvoices>().AddPermission<ConflictingDimensionType<int>>().UseLocalRoles(_ => { }))
            .Should().Throw<AuthorizationConfigurationException>().WithMessage("*company*conflicting value types*");
    }

    [Fact]
    public void Missing_access_provider_fails_at_startup()
    {
        Validate(a => a.AddPermission<ReadInvoices>())
            .Should().Throw<AuthorizationConfigurationException>().WithMessage("*No IAccessProvider*");
    }

    [Fact]
    public void More_than_one_access_provider_fails_at_startup()
    {
        Validate(a => a.AddPermission<ReadInvoices>().UseAccessProvider<StubProvider>().UseAccessProvider<OtherStubProvider>())
            .Should().Throw<AuthorizationConfigurationException>().WithMessage("*Exactly one*");
    }

    [Fact]
    public void Local_roles_combined_with_another_provider_fails_at_startup()
    {
        Validate(a => a.UseLocalRoles(_ => { }).UseAccessProvider<StubProvider>())
            .Should().Throw<AuthorizationConfigurationException>();
    }

    [Fact]
    public void Keyed_only_access_provider_fails_at_startup()
    {
        Validate(a => a.Services.AddKeyedScoped<IAccessProvider, StubProvider>("k"))
            .Should().Throw<AuthorizationConfigurationException>().WithMessage("*No IAccessProvider*");
    }

    [Fact]
    public void Keyed_registration_next_to_one_unkeyed_provider_is_valid()
    {
        Validate(a =>
        {
            a.UseAccessProvider<StubProvider>();
            a.Services.AddKeyedScoped<IAccessProvider, OtherStubProvider>("k");
        }).Should().NotThrow();
    }

    [Fact]
    public void Strict_mode_rejects_claim_assignment_of_a_scoped_role()
    {
        Validate(a => a
                .AddPermission<ReadInvoices>()
                .Configure(o => o.StrictGrantDiagnostics = true)
                .UseLocalRoles(r =>
                {
                    r.Role("reader").Grants<ReadInvoices>();
                    r.AssignFromClaim();
                }))
            .Should().Throw<AuthorizationConfigurationException>().WithMessage("*MissingDeclaredDimension*");
    }

    [Fact]
    public void Strict_mode_accepts_claim_assignment_of_an_unscoped_role()
    {
        Validate(a => a
                .AddPermission<ExportReports>()
                .Configure(o => o.StrictGrantDiagnostics = true)
                .UseLocalRoles(r =>
                {
                    r.Role("exporter").Grants<ExportReports>();
                    r.AssignFromClaim();
                })).Should().NotThrow();
    }

    [Fact]
    public void Strict_mode_accepts_scoped_claim_values_whose_scope_is_only_known_at_request_time()
    {
        Validate(a => a
                .AddPermission<ReadInvoices>()
                .Configure(o => o.StrictGrantDiagnostics = true)
                .UseLocalRoles(r =>
                {
                    r.Role("reader").Grants<ReadInvoices>();
                    r.AssignFromScopedClaim();
                })).Should().NotThrow();
    }

    [Fact]
    public void Strict_mode_validates_the_configured_claim_scope()
    {
        Validate(a => a
                .AddPermission<ReadInvoices>()
                .Configure(o => o.StrictGrantDiagnostics = true)
                .UseLocalRoles(r =>
                {
                    r.Role("reader").Grants<ReadInvoices>();
                    r.AssignFromClaim("role", c => c.Scope(InvoiceScopes.Company, TestData.CompanyA));
                })).Should().NotThrow();
    }

    [Fact]
    public void Single_custom_provider_is_valid()
    {
        Validate(a => a.AddPermission<ReadInvoices>().UseAccessProvider<StubProvider>()).Should().NotThrow();
    }

    [Fact]
    public void Strict_grant_diagnostics_fail_startup_for_local_roles()
    {
        Validate(a => a
                .AddPermission<ReadInvoices>()
                .Configure(o => o.StrictGrantDiagnostics = true)
                .UseLocalRoles(r => r.Role("r").Grants<ExportReports>()))
            .Should().Throw<AuthorizationConfigurationException>().WithMessage("*UnknownPermission*");
    }

    [Fact]
    public void Non_strict_diagnostics_do_not_fail_startup()
    {
        Validate(a => a.AddPermission<ReadInvoices>().UseLocalRoles(r => r.Role("r").Grants<ExportReports>())).Should().NotThrow();
    }

    [Fact]
    public void Strict_mode_accepts_clean_configuration()
    {
        Validate(a => a
                .AddPermission<ReadInvoices>()
                .Configure(o => o.StrictGrantDiagnostics = true)
                .UseLocalRoles(r => r
                    .Role("r").Grants<ReadInvoices>())
                )
            .Should().NotThrow();
    }

    [Fact]
    public void Options_have_documented_defaults_and_time_provider_is_registered()
    {
        using var provider = Build(a => a.UseLocalRoles(_ => { }));

        provider.GetRequiredService<IOptions<NevoAuthorizationOptions>>().Value.AccessSnapshotMaxAge.Should().Be(TimeSpan.FromMinutes(5));
        provider.GetRequiredService<TimeProvider>().Should().BeSameAs(TimeProvider.System);
    }
}
