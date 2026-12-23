using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Xunit;

using static NEvo.Authorization.EntityFramework.Tests.Ids;

namespace NEvo.Authorization.EntityFramework.Tests;

/// <summary>Architecture §3b query case 21 and the consumer-API refinement (DEC-21) on SQLite.</summary>
public class ConsumerApiTests
{
    private static EfHarness<CtxA> Create(bool withIdentity = true) => new(BindingSets.Basic, withIdentity: withIdentity);

    [Fact]
    public async Task Typed_chain_produces_the_same_sql_as_the_equivalent_Then_chain_with_the_authorization_where_first()
    {
        using var h = Create();
        h.Grant<UpdateInvoices>(A);

        var typed = h.Authorizer.For<UpdateInvoices>().Query(h.Db.Invoices.AsNoTracking())
            .Where(i => i.Amount > 5)
            .OrderBy(i => i.Number).ThenByDescending(i => i.Amount)
            .Skip(1).Take(5)
            .Select(i => new { i.Number, i.Amount });
        var then = h.Authorizer.For<UpdateInvoices>().Query(h.Db.Invoices.AsNoTracking())
            .Then(q => q.Where(i => i.Amount > 5).OrderBy(i => i.Number).ThenByDescending(i => i.Amount).Skip(1).Take(5).Select(i => new { i.Number, i.Amount }));

        h.Sql.Reset();
        var typedRows = (await typed.ToListAsync(default)).Right();
        var typedSql = h.Sql.Commands.Single();
        h.Sql.Reset();
        var thenRows = (await then.ToListAsync(default)).Right();
        var thenSql = h.Sql.Commands.Single();

        typedSql.Should().Be(thenSql);
        typedRows.Should().Equal(thenRows);
        typedRows.Select(r => r.Number).Should().Equal("a2", "a3");
        typedSql.IndexOf("CompanyId", StringComparison.Ordinal).Should().BeLessThan(typedSql.IndexOf("ORDER BY", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Request_recipe_is_bound_to_the_frame_current_when_Query_is_called()
    {
        using var h = Create();
        h.Grant<UpdateInvoices>(A);
        var recipe = h.Authorizer.For<UpdateInvoices>().Query(h.Db.Invoices);

        h.Sql.Reset();
        using (h.Frames.Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, "ben"))))
            await recipe.Invoking(r => r.ToListAsync(default)).Should().ThrowAsync<AuthorizationConfigurationException>();
        h.Sql.Commands.Should().BeEmpty();

        (await recipe.ToListAsync(default)).Right().Should().HaveCount(3);
    }

    [Fact]
    public async Task Request_recipe_without_an_identity_is_returned_and_every_terminal_fails_without_sql()
    {
        using var h = Create(withIdentity: false);
        h.Grant<UpdateInvoices>(A);
        var recipe = h.Authorizer.For<UpdateInvoices>().Query(h.Db.Invoices);

        (await recipe.ToListAsync(default)).Left().Should().BeOfType<IdentityUnavailableException>();
        (await recipe.Where(i => i.Amount > 1).CountAsync(default)).Left().Should().BeOfType<IdentityUnavailableException>();
        (await recipe.SingleOrNoneAsync(default)).Left().Should().BeOfType<IdentityUnavailableException>();
        (await recipe.MaxAsync(i => i.Amount, default)).Left().Should().BeOfType<IdentityUnavailableException>();
        (await recipe.Where(i => i.Amount > 1).ExecuteDeleteAsync(default)).Left().Should().BeOfType<IdentityUnavailableException>();
        h.Sql.Commands.Should().BeEmpty();
        h.Provider.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Bulk_delete_is_allowed_after_Where_and_rejected_after_any_other_operator_before_any_io()
    {
        using var h = Create();
        h.Grant<UpdateInvoices>(A);
        var request = h.Authorizer.For<UpdateInvoices>();

        h.Sql.Reset();
        ExecutorTests.Reject(() => request.Query(h.Db.Invoices).OrderBy(i => i.Number).ExecuteDeleteAsync(default));
        ExecutorTests.Reject(() => request.Query(h.Db.Invoices).Skip(1).ExecuteDeleteAsync(default));
        ExecutorTests.Reject(() => request.Query(h.Db.Invoices).Take(1).ExecuteDeleteAsync(default));
        ExecutorTests.Reject(() => request.Query(h.Db.Invoices).Distinct().ExecuteDeleteAsync(default));
        ExecutorTests.Reject(() => request.Query(h.Db.Invoices).Select(i => i).ExecuteDeleteAsync(default));
        ExecutorTests.Reject(() => request.Query(h.Db.Invoices).GroupBy(i => i.Status).ExecuteDeleteAsync(default));
        ExecutorTests.Reject(() => request.Query(h.Db.Invoices).SelectMany(i => i.Lines).ExecuteDeleteAsync(default));
        h.Sql.Commands.Should().BeEmpty();

        (await request.Query(h.Db.Invoices).Where(i => i.Number == "a1").ExecuteDeleteAsync(default)).Right().Should().Be(1);
        h.Invoices.Should().HaveCount(4);
    }

    [Fact]
    public async Task Select_FirstOrNone_distinguishes_a_zero_value_from_no_row_and_fails_closed_when_the_provider_is_down()
    {
        using var h = Create();
        h.Db.Add(new Invoice { Id = Guid.NewGuid(), CompanyId = A, Number = "zero", Amount = 0 });
        await h.Db.SaveChangesAsync();
        h.Grant<UpdateInvoices>(A);
        var request = h.Authorizer.For<UpdateInvoices>();

        var zero = await request.Query(h.Db.Invoices.AsNoTracking()).Where(i => i.Number == "zero").Select(i => i.Amount).FirstOrNoneAsync(default);
        zero.Right().IsSome.Should().BeTrue();
        zero.Right().IfNone(-1).Should().Be(0);

        var hidden = await request.Query(h.Db.Invoices.AsNoTracking()).Where(i => i.Number == "b1").Select(i => i.Amount).FirstOrNoneAsync(default);
        hidden.Right().IsNone.Should().BeTrue();

        h.Provider.Down = true;
        h.Time.Advance(TimeSpan.FromMinutes(6));
        h.Sql.Reset();
        (await request.Query(h.Db.Invoices.AsNoTracking()).Select(i => i.Amount).FirstOrNoneAsync(default)).Left().Should().BeOfType<AccessResolutionException>();
        h.Sql.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task Single_and_extreme_terminals_use_Option()
    {
        using var h = Create();
        h.Grant<UpdateInvoices>(A);
        var query = h.Authorizer.For<UpdateInvoices>().Query(h.Db.Invoices.AsNoTracking());

        (await query.MaxAsync(i => i.Amount, default)).Right().IfNone(-1).Should().Be(30);
        (await query.MinAsync(i => i.Amount, default)).Right().IfNone(-1).Should().Be(10);
        (await query.AverageAsync(i => i.Amount, default)).Right().IfNone(-1).Should().Be(20.0);
        (await query.SumAsync(i => i.Amount, default)).Right().Should().Be(60);
        ((object?)(await query.MaxAsync(i => i.Number, default)).Right().IfNoneUnsafe((string?)null)).Should().Be("a3");
        (await query.SingleOrNoneAsync(default)).Left().Should().BeOfType<InvalidOperationException>();
        (await query.Where(i => i.Number == "a2").SingleOrNoneAsync(default)).Right().IsSome.Should().BeTrue();

        var empty = h.Authorizer.For<UpdateInvoices>().Query(h.Db.Invoices.AsNoTracking()).Where(i => i.Amount > 100000);
        (await empty.MaxAsync(i => i.Amount, default)).Right().IsNone.Should().BeTrue();
        (await empty.MinAsync(i => i.Amount, default)).Right().IsNone.Should().BeTrue();
        (await empty.AverageAsync(i => i.Amount, default)).Right().IsNone.Should().BeTrue();
        (await empty.SumAsync(i => i.Amount, default)).Right().Should().Be(0);

        h.Provider.Grants = () => [];
        h.Time.Advance(TimeSpan.FromMinutes(6));
        (await query.MaxAsync(i => i.Amount, default)).Right().IsNone.Should().BeTrue("no authorized rows");
    }

    [Fact]
    public async Task A_projected_null_element_becomes_None()
    {
        using var h = Create();
        h.Grant<UpdateInvoices>(A);
        var query = h.Authorizer.For<UpdateInvoices>().Query(h.Db.Invoices.AsNoTracking());

        (await query.Where(i => i.Number == "a1").Select(i => i.Note).FirstOrNoneAsync(default)).Right().IsNone.Should().BeTrue();
        (await query.Where(i => i.Number == "a1").Select(i => i.Note).MaxAsync(i => i, default)).Right().IsNone.Should().BeTrue();
    }

    [Fact]
    public async Task Typed_operators_are_accepted_or_rejected_exactly_like_their_Then_equivalents()
    {
        using var h = Create();
        h.Grant<UpdateInvoices>(A);
        var query = h.Authorizer.For<UpdateInvoices>().Query(h.Db.Invoices);

        // Additional roots only inside Where.
        query.Where(i => h.Db.Companies.Any(c => c.Id == i.CompanyId));
        query.Then(q => q.Where(i => h.Db.Companies.Any(c => c.Id == i.CompanyId)));
        Action[] typedRejected =
        [
            () => query.Select(i => h.Db.Companies.Count()),
            () => query.OrderBy(i => h.Db.Companies.Count()),
            () => query.GroupBy(i => h.Db.Companies.Count()),
            () => query.SelectMany(i => h.Db.Companies)
        ];
        Action[] thenRejected =
        [
            () => query.Then(q => q.Select(i => h.Db.Companies.Count())),
            () => query.Then(q => q.OrderBy(i => h.Db.Companies.Count())),
            () => query.Then(q => q.GroupBy(i => h.Db.Companies.Count())),
            () => query.Then(q => q.SelectMany(i => h.Db.Companies))
        ];
        foreach (var action in typedRejected.Concat(thenRejected))
            action.Should().Throw<AuthorizationConfigurationException>();

        // SelectMany takes a navigation only.
        query.SelectMany(i => i.Lines);
        Action indirect = () => query.SelectMany(i => i.Lines.Where(l => l.Qty > 0));
        Action thenIndirect = () => query.Then(q => q.SelectMany(i => i.Lines.Where(l => l.Qty > 0)));
        indirect.Should().Throw<AuthorizationConfigurationException>();
        thenIndirect.Should().Throw<AuthorizationConfigurationException>();
    }

    [Fact]
    public async Task AsNoTracking_and_Include_are_accepted_and_translated()
    {
        using var h = Create();
        h.Grant<UpdateInvoices>(A);
        var request = h.Authorizer.For<UpdateInvoices>();

        h.Sql.Reset();
        var included = (await request.Query(h.Db.Invoices).AsNoTracking().Include(i => i.Company).Where(i => i.Number == "a1").ToListAsync(default)).Right();
        included.Single().Company.Should().NotBeNull();
        h.Sql.Commands.Single().Should().Contain("JOIN").And.Contain("CompanyId");
        h.Db.ChangeTracker.Entries().Should().BeEmpty("AsNoTracking");

        var tracked = (await request.Query(h.Db.Invoices).Where(i => i.Number == "a2").SingleOrNoneAsync(default)).Right();
        h.Db.ChangeTracker.Entries<Invoice>().Should().ContainSingle();
        tracked.IsSome.Should().BeTrue();
    }

    [Fact]
    public async Task IsAllowedAsync_on_the_request_agrees_with_the_handle()
    {
        using var h = Create();
        h.Grant<UpdateInvoices>(A);
        var request = h.Authorizer.For<UpdateInvoices>();
        var access = await h.AccessAsync<UpdateInvoices>();
        var rows = await h.Db.Invoices.AsNoTracking().Include(i => i.Company).ToListAsync();

        foreach (var row in rows)
        {
            var viaRequest = (await request.IsAllowedAsync(row, default)).Right();
            var viaHandle = (await access.IsAllowedAsync(row, default)).Right();
            viaRequest.Should().Be(viaHandle);
            viaRequest.Should().Be(row.CompanyId == A);
        }
    }
}
