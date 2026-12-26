using NEvo.Authorization.Extensibility;
using FluentAssertions;
using Xunit;
using static NEvo.Authorization.Tests.TestData;

namespace NEvo.Authorization.Tests;

public class GrantNormalizerTests
{
    private static readonly PermissionId Read = Id<ReadInvoices>();
    private static readonly PermissionId Create = Id<CreateInvoices>();
    private static readonly PermissionId Approve = Id<ApproveInvoices>();
    private static readonly PermissionId Export = Id<ExportReports>();
    private static readonly PermissionId Regional = Id<ReadRegionInvoices>();

    private static NormalizationResult Run(
        IEnumerable<RoleDefinition>? roles = null,
        IEnumerable<RoleAssignment>? assignments = null,
        IEnumerable<Grant>? direct = null)
        => GrantNormalizer.Normalize(new AccessSource([.. roles ?? []], [.. assignments ?? []], [.. direct ?? []], null), Registry());

    private static RoleAssignment Assign(string role, IReadOnlyDictionary<string, ScopeConstraint> scope, IReadOnlyDictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>? restrictions = null)
        => new("a1", role, scope, restrictions ?? NoRestrictions);

    private static ScopeConstraint CompanyOf(Grant grant) => grant.Constraints["company"];

    [Fact]
    public void Role_assignment_yields_one_grant_per_permission_with_assignment_scope()
    {
        var result = Run(
            [new("accountant", [Read, Create])],
            [Assign("accountant", C(("company", Values(CompanyA, CompanyB))))]);

        result.Diagnostics.Should().BeEmpty();
        result.Grants.Select(g => g.Permission).Should().BeEquivalentTo([Read, Create]);
        result.Grants.Should().OnlyContain(g => CompanyOf(g).Equals(Values(CompanyA, CompanyB)));
        result.Grants.Should().OnlyContain(g => g.Provenance!.RoleId == "accountant" && g.Provenance.AssignmentId == "a1");
    }

    [Fact]
    public void Restriction_narrows_one_permission_only()
    {
        var result = Run(
            [new("accountant", [Read, Create])],
            [Assign("accountant", C(("company", Values(CompanyA, CompanyB))), R((Create, C(("company", Values(CompanyA))))))]);

        result.Diagnostics.Should().BeEmpty();
        CompanyOf(result.Grants.Single(g => g.Permission == Read)).Should().Be(Values(CompanyA, CompanyB));
        CompanyOf(result.Grants.Single(g => g.Permission == Create)).Should().Be(Values(CompanyA));
    }

    [Fact]
    public void Restriction_against_unrestricted_scope_is_intersection_with_restriction()
    {
        var result = Run(
            [new("r", [Read])],
            [Assign("r", C(("company", Unrestricted)), R((Read, C(("company", Values(CompanyB))))))]);

        CompanyOf(result.Grants.Single()).Should().Be(Values(CompanyB));
    }

    [Fact]
    public void Unrestricted_restriction_keeps_scope()
    {
        var result = Run(
            [new("r", [Read])],
            [Assign("r", C(("company", Values(CompanyA))), R((Read, C(("company", Unrestricted)))))]);

        // Unrestricted is not a subset of a Values scope: the whole assignment is invalid.
        result.Grants.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(d => d.Kind == GrantDiagnosticKind.RestrictionNotSubset);
    }

    [Fact]
    public void Restriction_that_is_not_a_subset_invalidates_the_whole_assignment()
    {
        var result = Run(
            [new("r", [Read, Create])],
            [Assign("r", C(("company", Values(CompanyA))), R((Create, C(("company", Values(CompanyA, CompanyC))))))]);

        result.Grants.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(d => d.Kind == GrantDiagnosticKind.RestrictionNotSubset)
            .Which.Provenance!.AssignmentId.Should().Be("a1");
    }

    [Fact]
    public void Correlated_dimensions_are_never_cross_combined()
    {
        var region = InvoiceScopes.Region;
        var result = Run(
            direct:
            [
                new Grant(Regional, C(("company", Values(CompanyA)), ("region", Values("1")))),
                new Grant(Regional, C(("company", Values(CompanyB)), ("region", Values("2"))))
            ]);

        result.Diagnostics.Should().BeEmpty();
        result.Grants.Should().HaveCount(2);
        result.Grants.Select(g => (CompanyOf(g), g.Constraints["region"]))
            .Should().BeEquivalentTo(new[] { (Values(CompanyA), Values("1")), (Values(CompanyB), Values("2")) });
        result.Grants.Should().NotContain(g => CompanyOf(g).Equals(Values(CompanyA)) && g.Constraints["region"].Equals(Values("2")));
        region.Id.Should().Be("region");
    }

    [Fact]
    public void Union_of_assignments_is_additive_and_duplicates_stay_separate()
    {
        var result = Run(
            [new("r", [Read])],
            [Assign("r", C(("company", Values(CompanyA)))), Assign("r", C(("company", Values(CompanyA))))]);

        result.Grants.Should().HaveCount(2);
    }

    [Fact]
    public void Undeclared_dimension_makes_the_grant_inapplicable()
    {
        var result = Run(direct: [new Grant(Export, C(("company", Values(CompanyA))))]);

        result.Grants.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(d => d.Kind == GrantDiagnosticKind.UndeclaredDimension);
    }

    [Fact]
    public void Missing_declared_dimension_means_no_access()
    {
        var result = Run(direct: [new Grant(Read, C())]);

        result.Grants.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(d => d.Kind == GrantDiagnosticKind.MissingDeclaredDimension);
    }

    [Fact]
    public void Partially_missing_dimension_is_no_access_through_the_grant()
    {
        var result = Run(direct: [new Grant(Regional, C(("company", Values(CompanyA))))]);

        result.Grants.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(d => d.Kind == GrantDiagnosticKind.MissingDeclaredDimension);
    }

    [Fact]
    public void Empty_value_set_means_no_access()
    {
        var result = Run(direct: [new Grant(Read, C(("company", Values(Array.Empty<string>()))))]);

        result.Grants.Should().BeEmpty();
    }

    [Fact]
    public void Explicit_unrestricted_is_kept()
    {
        var result = Run(direct: [new Grant(Read, C(("company", Unrestricted)))]);

        result.Grants.Should().ContainSingle().Which.Constraints["company"].Should().BeOfType<ScopeConstraint.Unrestricted>();
    }

    [Fact]
    public void Unscoped_permission_needs_no_constraints()
    {
        var result = Run([new("r", [Export])], [Assign("r", C())]);

        result.Diagnostics.Should().BeEmpty();
        result.Grants.Should().ContainSingle().Which.Permission.Should().Be(Export);
    }

    [Fact]
    public void Unparseable_value_invalidates_the_constraint_and_fails_closed()
    {
        var result = Run(direct: [new Grant(Read, C(("company", Values(W(CompanyA), "not-a-guid"))))]);

        result.Grants.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(d => d.Kind == GrantDiagnosticKind.UnparseableValue);
    }

    [Fact]
    public void Null_wire_value_at_runtime_invalidates_the_grant()
    {
        var items = new HashSet<string>(StringComparer.Ordinal) { null! };
        var result = Run(direct: [new Grant(Read, C(("company", new ScopeConstraint.Values(items))))]);

        result.Grants.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(d => d.Kind == GrantDiagnosticKind.UnparseableValue);
    }

    [Fact]
    public void Null_value_next_to_a_valid_one_is_still_detected()
    {
        var items = new HashSet<string>(StringComparer.Ordinal) { W(CompanyA), null! };
        var result = Run(direct: [new Grant(Read, C(("company", new ScopeConstraint.Values(items))))]);

        result.Grants.Should().BeEmpty();
    }

    private sealed class CustomDimension() : ScopeDimension("custom")
    {
        public override Type ValueType => typeof(string);
    }

    private sealed class CustomScoped<T> : IPermissionDefinition
    {
        public static PermissionDescriptor Descriptor { get; } = Permission.Define("custom.read", "Custom").ScopedBy(new CustomDimension());
    }

    [Fact]
    public void Dimension_without_a_parser_fails_closed()
    {
        var registry = new DimensionRegistryFake(CustomScoped<int>.Descriptor);
        var source = new AccessSource([], [], [new Grant(CustomScoped<int>.Descriptor.Id, C(("custom", Values("x"))))], null);

        var result = GrantNormalizer.Normalize(source, registry);

        result.Grants.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(d => d.Kind == GrantDiagnosticKind.UnparseableValue);
    }

    [Fact]
    public void Unknown_role_contributes_nothing()
    {
        var result = Run(assignments: [Assign("ghost", C(("company", Values(CompanyA))))]);

        result.Grants.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(d => d.Kind == GrantDiagnosticKind.UnknownRole);
    }

    [Fact]
    public void Unknown_permission_is_dropped_with_a_diagnostic()
    {
        var result = Run(direct: [new Grant(PermissionId.Parse("other.app"), C())]);

        result.Grants.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(d => d.Kind == GrantDiagnosticKind.UnknownPermission);
    }

    [Fact]
    public void Direct_grants_are_taken_as_they_are()
    {
        var provenance = new GrantProvenance("iam", null, "g1");
        var result = Run(direct: [new Grant(Read, C(("company", Values(CompanyA))), provenance)]);

        result.Grants.Should().ContainSingle().Which.Provenance.Should().Be(provenance);
    }

    [Fact]
    public void Restriction_on_dimension_missing_from_scope_is_not_a_subset()
    {
        var result = Run(
            [new("r", [Read])],
            [Assign("r", C(), R((Read, C(("company", Values(CompanyA))))))]);

        result.Grants.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(d => d.Kind == GrantDiagnosticKind.RestrictionNotSubset);
    }

    [Fact]
    public void Property_intersection_never_exceeds_scope_nor_restriction()
    {
        var random = new Random(1234);
        var pool = Enumerable.Range(0, 6).Select(i => Guid.Parse($"00000000-0000-0000-0000-00000000000{i}")).ToArray();

        for (var i = 0; i < 300; i++)
        {
            var scope = pool.Where(_ => random.Next(2) == 0).ToArray();
            var restriction = scope.Where(_ => random.Next(2) == 0).ToArray();

            var result = Run([new("r", [Read])], [Assign("r", C(("company", Values(scope))), R((Read, C(("company", Values(restriction))))))]);

            if (restriction.Length == 0 || scope.Length == 0)
            {
                result.Grants.Should().BeEmpty();
                continue;
            }

            var granted = ((ScopeConstraint.Values)CompanyOf(result.Grants.Single())).Items;
            granted.Should().BeEquivalentTo(restriction.Select(W));
            granted.Should().BeSubsetOf(scope.Select(W));
        }
    }
}
