using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

using Xunit;

using static NEvo.Authorization.EntityFramework.Tests.Ids;

namespace NEvo.Authorization.EntityFramework.Tests;

public class ProofTests
{
    private static async Task<AuthorizedQuery<Invoice>> Recipe<TContext>(EfHarness<TContext> h) where TContext : DbContext
    {
        h.Grant<UpdateInvoices>(A);
        return (await h.AccessAsync<UpdateInvoices>()).Query(h.Db.Set<Invoice>());
    }

    /// <summary>Asserts the rejection, that no snapshot was resolved and no SQL was sent.</summary>
    private static async Task AssertRejected<TContext>(EfHarness<TContext> h, AuthorizedQuery<Invoice> recipe, Action<AuthorizedUpdateSetters<Invoice>> setters, string? messagePart = null)
        where TContext : DbContext
    {
        var calls = h.Provider.Calls;
        h.Sql.Reset();
        var rejection = ExecutorTests.Reject(() => recipe.ExecuteUpdateAsync(setters, default));
        if (messagePart is not null)
            rejection.WithMessage($"*{messagePart}*");
        h.Provider.Calls.Should().Be(calls);
        h.Sql.Commands.Should().BeEmpty();
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Row_18_context_A_the_CLR_foreign_key_overlaps()
    {
        using var h = new EfHarness<CtxA>(BindingSets.ByCompanyNavigation);
        var r = await Recipe(h);

        await AssertRejected(h, r, s => s.SetProperty(x => x.CompanyId, B), "Invoices.CompanyId");
        await AssertRejected(h, r, s => s.SetProperty(x => x.CompanyId, x => x.PreviousCompanyId ?? B), "Invoices.CompanyId");
        h.Invoices.Count(i => i.CompanyId == A).Should().Be(3);
    }

    [Fact]
    public async Task Row_18_context_B_the_same_setter_is_proven_and_the_shadow_foreign_key_overlaps()
    {
        using var h = new EfHarness<CtxB>(BindingSets.ByCompanyNavigation);
        var r = await Recipe(h);

        (await r.ExecuteUpdateAsync(s => s.SetProperty(x => x.CompanyId, B), default)).Right().Should().Be(3);

        await AssertRejected(h, r, s => s.SetProperty(x => EF.Property<Guid>(x, "CompanyKey"), B), "CompanyKey");
        await AssertRejected(h, r, s => s.SetProperty(x => EF.Property<Guid>(x, "CompanyKey"), x => EF.Property<Guid>(x, "CompanyKey")), "CompanyKey");
    }

    [Fact]
    public async Task Row_18_a_source_without_an_entity_query_root_is_unprovable()
    {
        using var h = new EfHarness<CtxA>(BindingSets.Basic);
        h.Grant<UpdateInvoices>(A);
        var raw = h.Db.Invoices.FromSqlRaw("select * from Invoices");
        var r = (await h.AccessAsync<UpdateInvoices>()).Query(raw);

        await AssertRejected(h, r, s => s.SetProperty(x => x.Status, "x"), "raw SQL");
    }

    [Fact]
    public async Task Row_20_table_splitting_shares_the_column_with_the_root_property()
    {
        using var h = new EfHarness<CtxD>(BindingSets.ByRouting, createSchema: false);
        var r = await Recipe(h);

        await AssertRejected(h, r, s => s.SetProperty(x => x.OwnerCompanyId, B), "Invoices.CompanyId");
        await AssertRejected(h, r, s => s.SetProperty(x => x.OwnerCompanyId, x => x.OwnerCompanyId), "Invoices.CompanyId");
    }

    [Fact]
    public async Task Row_20_self_reference_overlaps_on_the_parent_company_column()
    {
        using var h = new EfHarness<CtxA>(BindingSets.ByParent);
        var r = await Recipe(h);

        await AssertRejected(h, r, s => s.SetProperty(x => x.CompanyId, B), "Invoices.CompanyId");
        (await r.ExecuteUpdateAsync(s => s.SetProperty(x => x.Note, "n"), default)).Right();
    }

    [Fact]
    public async Task Row_20_a_collection_segment_leaves_unrelated_columns_provable()
    {
        using var h = new EfHarness<CtxA>(BindingSets.ByLines);
        var r = await Recipe(h);

        (await r.ExecuteUpdateAsync(s => s.SetProperty(x => x.Note, "n"), default)).Right().Should().Be(1, "only a1 has a line of category 5");
        await AssertRejected(h, r, s => s.SetProperty(x => x.CompanyId, B));
    }

    [Fact]
    public async Task Row_20_a_protected_computed_column_is_unprovable()
    {
        using var h = new EfHarness<CtxComputed>(BindingSets.ByNumber, createSchema: false);
        var r = await Recipe(h);

        await AssertRejected(h, r, s => s.SetProperty(x => x.Note, "n"), "computed");
    }

    [Fact]
    public async Task Row_20_a_declared_trigger_is_unprovable()
    {
        using var h = new EfHarness<CtxTrigger>(BindingSets.Basic, createSchema: false);
        var r = await Recipe(h);

        await AssertRejected(h, r, s => s.SetProperty(x => x.Note, "n"), "triggers");
    }

    [Fact]
    public async Task Row_20_a_path_entity_mapped_to_a_view_is_unprovable()
    {
        using var h = new EfHarness<CtxView>(BindingSets.ByCompanyNavigation, createSchema: false);
        var r = await Recipe(h);

        await AssertRejected(h, r, s => s.SetProperty(x => x.Note, "n"), "view");
    }

    [Fact]
    public void Row_20_a_model_without_a_relational_model_is_non_relational()
    {
        var builder = new ModelBuilder(new ConventionSet());
        builder.Entity<Invoice>().HasKey(i => i.Id);
        var model = builder.FinalizeModel();

        RelationalUpdateProof.TryGetRelationalModel(model).Should().BeNull();
    }
}
