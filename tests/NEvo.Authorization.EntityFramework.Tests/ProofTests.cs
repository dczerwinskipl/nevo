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

    [Fact]
    public async Task Sources_that_may_not_denote_the_mapped_entity_are_unprovable_before_snapshot_or_sql()
    {
        using var h = new EfHarness<CtxA>(BindingSets.Basic);
        h.Grant<UpdateInvoices>(A);
        var access = await h.AccessAsync<UpdateInvoices>();
        var db = h.Db;

        foreach (var source in new IQueryable<Invoice>[]
                 {
                     db.Invoices.Select(i => i),
                     db.Invoices.Select(i => i.Parent!),
                     db.Invoices.Concat(db.Invoices),
                     db.Invoices.SelectMany(i => db.Invoices.Where(p => p.Id == i.ParentId))
                 })
            await AssertRejected(h, access.Query(source), s => s.SetProperty(x => x.Status, "x"), "denotes the mapped entity");

        // Row preserving operators stay provable.
        var ok = access.Query(db.Invoices.Where(i => i.Amount > 0).OrderBy(i => i.Number).AsNoTracking());
        (await ok.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "x"), default)).Right();
    }

    [Fact]
    public async Task A_non_relational_source_is_rejected_at_the_update_entry_point()
    {
        using var h = new EfHarness<CtxA>(BindingSets.Basic);
        h.Grant<UpdateInvoices>(A);
        var builder = new ModelBuilder(new ConventionSet());
        builder.Entity<Invoice>().HasKey(i => i.Id);
        var entityType = builder.FinalizeModel().FindEntityType(typeof(Invoice))!;
        var r = (await h.AccessAsync<UpdateInvoices>()).Query(new NonRelationalSource<Invoice>(entityType));

        await AssertRejected(h, r, s => s.SetProperty(x => x.Status, "x"), "non-relational");
    }

    [Fact]
    public async Task Inheritance_resolves_the_exact_derived_member_not_a_sibling()
    {
        using var h = new EfHarness<CtxShapes>(BindingSets.CircleSize, seed: false);
        h.Grant<UpdateInvoices>(A);
        var direct = (await h.AccessAsync<UpdateInvoices>()).Query(h.Db.Set<Circle>());
        await AssertRejectedFor(h, direct, s => s.SetProperty(x => x.Size, 1), "Size");
        (await direct.ExecuteUpdateAsync(s => s.SetProperty(x => x.Label, "l"), default)).Right().Should().Be(0);
    }

    [Fact]
    public async Task Base_root_casts_resolve_the_actual_derived_column()
    {
        using var h = new EfHarness<CtxShapes>(BindingSets.ShapeChildCircleSize, seed: false);
        h.Grant<UpdateInvoices>(A);
        var r = (await h.AccessAsync<UpdateInvoices>()).Query(h.Db.Set<Shape>());

        await AssertRejectedFor(h, r, s => s.SetProperty(x => ((Circle)x).Size, 1), "Size");
        // The sibling's Size is another column: the proof passes (EF itself then refuses a cast target, returned as Left).
        h.Sql.Reset();
        (await r.ExecuteUpdateAsync(s => s.SetProperty(x => ((Square)x).Size, 1), default)).Left().Should().BeOfType<ArgumentException>();
        // A receiver converted twice cannot be established.
        await AssertRejectedFor(h, r, s => s.SetProperty(x => ((Circle)(Shape)x).Size, 1), "more than once");
        // A cast to an unmapped type cannot be resolved.
        await AssertRejectedFor(h, r, s => s.SetProperty(x => ((Unmapped)(object)x).Label, "l"), "Unmapped");
    }

    public sealed class Unmapped : Shape;

    private static async Task AssertRejectedFor<TContext, T>(EfHarness<TContext> h, AuthorizedQuery<T> recipe, Action<AuthorizedUpdateSetters<T>> setters, string messagePart)
        where TContext : DbContext
    {
        var calls = h.Provider.Calls;
        h.Sql.Reset();
        ExecutorTests.Reject(() => recipe.ExecuteUpdateAsync(setters, default)).WithMessage($"*{messagePart}*");
        h.Provider.Calls.Should().Be(calls);
        h.Sql.Commands.Should().BeEmpty();
        await Task.CompletedTask;
    }

    private sealed class NonRelationalSource<T>(IEntityType entityType) : IQueryable<T>, Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider, IQueryProvider
    {
        public Type ElementType => typeof(T);

        public System.Linq.Expressions.Expression Expression => new Microsoft.EntityFrameworkCore.Query.EntityQueryRootExpression(entityType);

        public IQueryProvider Provider => this;

        public IEnumerator<T> GetEnumerator() => throw new NotSupportedException();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => throw new NotSupportedException();

        public IQueryable CreateQuery(System.Linq.Expressions.Expression expression) => throw new NotSupportedException();

        public IQueryable<TElement> CreateQuery<TElement>(System.Linq.Expressions.Expression expression) => throw new NotSupportedException();

        public object? Execute(System.Linq.Expressions.Expression expression) => throw new NotSupportedException();

        public TResult Execute<TResult>(System.Linq.Expressions.Expression expression) => throw new NotSupportedException();

        public TResult ExecuteAsync<TResult>(System.Linq.Expressions.Expression expression, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
