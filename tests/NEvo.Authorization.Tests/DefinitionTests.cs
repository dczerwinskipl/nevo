using FluentAssertions;
using Xunit;

namespace NEvo.Authorization.Tests;

public class DefinitionTests
{
    [Theory]
    [InlineData("invoices.read")]
    [InlineData("iam.roles.manage")]
    [InlineData("a-b.c1")]
    public void Valid_permission_ids_parse(string id) => PermissionId.Parse(id).Value.Should().Be(id);

    [Theory]
    [InlineData("")]
    [InlineData("invoices")]
    [InlineData("Invoices.read")]
    [InlineData("invoices.")]
    [InlineData(".read")]
    [InlineData("1a.read")]
    [InlineData("invoices.read\n")]
    public void Invalid_permission_ids_throw(string id)
    {
        var act = () => PermissionId.Parse(id);

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("Company")]
    [InlineData("1company")]
    [InlineData("a.b")]
    [InlineData("")]
    public void Invalid_dimension_ids_throw(string id)
    {
        var act = () => new ScopeDimension<Guid>(id);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Descriptor_builder_collects_group_and_dimensions()
    {
        ReadInvoices.Descriptor.Id.Value.Should().Be("invoices.read");
        ReadInvoices.Descriptor.Group.Should().Be("invoices");
        ReadInvoices.Descriptor.IsScoped.Should().BeTrue();
        ExportReports.Descriptor.IsScoped.Should().BeFalse();
    }

    [Fact]
    public void Dimension_wire_values_use_invariant_culture()
    {
        var region = InvoiceScopes.Region;

        region.ToWire(1234).Should().Be("1234");
        region.IsValidWireValue("12").Should().BeTrue();
        region.IsValidWireValue("1,2").Should().BeFalse();
        InvoiceScopes.Company.IsValidWireValue("not-a-guid").Should().BeFalse();
    }

    [Fact]
    public void RequirePermission_exposes_descriptor_without_generic_access()
    {
        IRequirePermission attribute = new RequirePermissionAttribute<ReadInvoices>();

        attribute.Permission.Should().BeSameAs(ReadInvoices.Descriptor);
    }
}
