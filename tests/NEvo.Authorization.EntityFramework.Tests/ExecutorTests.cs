using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Xunit;

using static NEvo.Authorization.EntityFramework.Tests.Ids;

namespace NEvo.Authorization.EntityFramework.Tests;

public class ExecutorTests
{
    internal static FluentAssertions.Specialized.ExceptionAssertions<AuthorizationConfigurationException> Reject<T>(Func<Task<T>> call)
    {
        Action action = () => call();
        return action.Should().Throw<AuthorizationConfigurationException>();
    }

    private static EfHarness<CtxA> Create() => new(BindingSets.Basic);

    [Fact]
    public async Task Clock_rows_1_to_7_and_11_on_sqlite()
    {
        using var h = Create();
        h.Grant<UpdateInvoices>(A);
        var access = await h.AccessAsync<UpdateInvoices>();
        var r = access.Query(h.Db.Invoices.AsNoTracking()).Then(q => q.OrderBy(i => i.Number));

        (await r.ToListAsync(default)).Right().Select(i => i.Number).Should().Equal("a1", "a2", "a3");

        h.Provider.Grants = () => [];
        h.Time.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        (await r.ToListAsync(default)).Right().Should().HaveCount(3);
        h.Provider.Calls.Should().Be(1);

        h.Grant<UpdateInvoices>(A);
        h.Time.Advance(TimeSpan.FromSeconds(2));
        (await r.ToListAsync(default)).Right().Should().HaveCount(3);
        h.Provider.Calls.Should().Be(2);

        h.Provider.Grants = () => [];
        h.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        (await r.ToListAsync(default)).Right().Should().BeEmpty();
        (await r.CountAsync(default)).Right().Should().Be(0);

        h.Grant<UpdateInvoices>(A);
        h.Provider.Down = true;
        h.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        var sqlBefore = h.Sql.Commands.Count;
        (await r.ToListAsync(default)).Left().Should().BeOfType<AccessResolutionException>();
        (await r.CountAsync(default)).Left().Should().BeOfType<AccessResolutionException>();
        (await access.Query(h.Db.Invoices).ExecuteDeleteAsync(default)).Left().Should().BeOfType<AccessResolutionException>();
        h.Sql.Commands.Should().HaveCount(sqlBefore, "no SQL is sent when the provider is down");

        h.Provider.Down = false;
        h.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        (await r.ToListAsync(default)).Right().Should().HaveCount(3);
    }

    [Fact]
    public async Task Empty_source_returns_empty_and_picks_up_inserted_rows()
    {
        using var h = new EfHarness<CtxA>(BindingSets.Basic, seed: false);
        h.Grant<UpdateInvoices>(A);
        var r = (await h.AccessAsync<UpdateInvoices>()).Query(h.Db.Invoices);

        (await r.ToListAsync(default)).Right().Should().BeEmpty();

        h.Db.Add(new Company { Id = A, Name = "A" });
        h.Db.Add(new Invoice { Id = Guid.NewGuid(), CompanyId = A, Number = "n" });
        await h.Db.SaveChangesAsync();
        (await r.ToListAsync(default)).Right().Should().HaveCount(1);
    }

    [Fact]
    public async Task Frame_switch_throws_and_the_handle_works_again()
    {
        using var h = Create();
        h.Grant<UpdateInvoices>(A);
        var access = await h.AccessAsync<UpdateInvoices>();
        var r = access.Query(h.Db.Invoices);

        using (h.Frames.Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, "ben"))))
            await r.Invoking(x => x.ToListAsync(default)).Should().ThrowAsync<AuthorizationConfigurationException>();

        (await r.ToListAsync(default)).Right().Should().HaveCount(3);
    }

    [Fact]
    public async Task Row_9_every_reader_is_disposed_before_the_task_completes()
    {
        using var h = Create();
        h.Grant<UpdateInvoices>(A);
        var r = (await h.AccessAsync<UpdateInvoices>()).Query(h.Db.Invoices.AsNoTracking());

        var rows = (await r.ToListAsync(default)).Right();
        h.Sql.ReadersOpened.Should().Be(1);
        h.Sql.ReadersDisposed.Should().Be(1);
        rows.Should().BeOfType<List<Invoice>>();
        rows.Select(i => i.Number).Should().Contain("a1");

        (await r.FirstOrDefaultAsync(default)).Right().IsSome.Should().BeTrue();
        (await r.CountAsync(default)).Right().Should().Be(3);
        (await r.SumAsync(i => i.Amount, default)).Right().Should().Be(60);
        h.Sql.ReadersDisposed.Should().Be(h.Sql.ReadersOpened);
        h.Sql.ReadersOpened.Should().Be(4);
    }

    [Fact]
    public async Task Row_9_cancellation_after_the_reader_opened_returns_left_and_disposes_the_reader()
    {
        using var h = Create();
        h.Grant<UpdateInvoices>(A);
        var r = (await h.AccessAsync<UpdateInvoices>()).Query(h.Db.Invoices.AsNoTracking());
        using var cts = new CancellationTokenSource();
        h.Sql.AfterReaderOpened = cts.Cancel;

        var result = await r.ToListAsync(cts.Token);

        result.Left().Should().BeAssignableTo<OperationCanceledException>();
        h.Sql.ReadersOpened.Should().Be(1);
        h.Sql.ReadersDisposed.Should().Be(1);
    }

    [Fact]
    public async Task Row_12_authorization_is_composed_server_side_before_ordering_and_paging()
    {
        using var h = Create();
        h.Grant<UpdateInvoices>(A);
        var r = (await h.AccessAsync<UpdateInvoices>()).Query(h.Db.Invoices.AsNoTracking());

        (await r.Then(q => q.OrderBy(i => i.Number).Skip(1).Take(1)).ToListAsync(default)).Right().Select(i => i.Number).Should().Equal("a2");
        var paged = h.Sql.Commands[^1];
        paged.IndexOf("WHERE", StringComparison.Ordinal).Should().BeGreaterThan(0);
        paged.IndexOf("WHERE", StringComparison.Ordinal).Should().BeLessThan(paged.IndexOf("ORDER BY", StringComparison.Ordinal));
        paged.IndexOf("ORDER BY", StringComparison.Ordinal).Should().BeLessThan(paged.IndexOf("LIMIT", StringComparison.Ordinal));

        (await r.CountAsync(default)).Right().Should().Be(3);
        h.Sql.Commands[^1].Should().Contain("COUNT(*)").And.Contain("WHERE");
        (await r.SumAsync(i => i.Amount, default)).Right().Should().Be(60);
        h.Sql.Commands[^1].Should().Contain("SUM(").And.Contain("WHERE");

        var grouped = await r.Then(q => q.GroupBy(i => i.CompanyId).Select(g => new { g.Key, Total = g.Sum(i => i.Amount) })).ToListAsync(default);
        grouped.Right().Should().ContainSingle().Which.Total.Should().Be(60);
        h.Sql.Commands[^1].Should().Contain("GROUP BY");
    }

    [Fact]
    public async Task Row_12_bulk_operations_are_single_statements_over_authorized_rows()
    {
        using var h = new EfHarness<CtxA>(BindingSets.Basic);
        h.Grant<UpdateInvoices>(A);
        var r = (await h.AccessAsync<UpdateInvoices>()).Query(h.Db.Invoices);

        h.Sql.Commands.Clear();
        (await r.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Archived"), default)).Right().Should().Be(3);
        h.Sql.Commands.Should().ContainSingle().Which.Should().StartWith("UPDATE").And.Contain("WHERE");
        h.Invoices.Where(i => i.Status == "Archived").Select(i => i.CompanyId).Distinct().Should().Equal(A);

        h.Grant<DeleteInvoices>(A);
        h.Time.Advance(TimeSpan.FromMinutes(6));
        var deletes = (await h.AccessAsync<DeleteInvoices>()).Query(h.Db.Invoices);
        h.Sql.Commands.Clear();
        (await deletes.Then(q => q.Where(i => i.Amount > 15)).ExecuteDeleteAsync(default)).Right().Should().Be(2);
        h.Sql.Commands.Should().ContainSingle().Which.Should().StartWith("DELETE");
        h.Invoices.Select(i => i.Number).Should().BeEquivalentTo("a1", "b1", "b2");
    }

    [Fact]
    public async Task Row_15_rejected_shapes_never_resolve_a_snapshot_or_send_sql()
    {
        using var h = Create();
        h.Grant<ReadInvoices>(A);
        var db = h.Db;
        var r = (await h.AccessAsync<ReadInvoices>()).Query(db.Invoices.AsNoTracking());
        var calls = h.Provider.Calls;
        h.Sql.Commands.Clear();

        var rejected = new Action[]
        {
            () => r.Then(q => q.Concat(db.Invoices)),
            () => r.Then(q => q.Union(db.Invoices)),
            () => r.Then(q => q.Intersect(db.Invoices)),
            () => r.Then(q => q.Except(db.Invoices)),
            () => r.Then(q => q.DefaultIfEmpty()),
            () => r.Then(q => q.IgnoreQueryFilters()),
            () => r.Then(q => q.Select(x => db.Invoices.Count()))
        };
        foreach (var action in rejected)
            action.Should().Throw<AuthorizationConfigurationException>();

        h.Provider.Calls.Should().Be(calls);
        h.Sql.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task Row_15_accepted_shapes_return_only_authorized_derived_elements()
    {
        using var h = Create();
        h.Grant<ReadInvoices>(A);
        var db = h.Db;
        var r = (await h.AccessAsync<ReadInvoices>()).Query(db.Invoices.AsNoTracking());

        (await r.CountAsync(default)).Right().Should().Be(3);
        (await r.Then(q => q.OrderBy(i => i.Number).Skip(1).Take(5)).ToListAsync(default)).Right().Should().HaveCount(2);
        (await r.Then(q => q.Select(i => i.CompanyId)).ToListAsync(default)).Right().Should().OnlyContain(c => c == A);
        (await r.Then(q => q.GroupBy(i => i.CompanyId).Select(g => new { g.Key, Total = g.Sum(i => i.Amount) })).ToListAsync(default))
            .Right().Should().ContainSingle().Which.Key.Should().Be(A);
        (await r.Then(q => q.SelectMany(i => i.Lines)).ToListAsync(default)).Right().Should().ContainSingle();
        (await r.Then(q => q.Include(i => i.Lines).AsSplitQuery().TagWith("t")).ToListAsync(default)).Right().Should().HaveCount(3);
        (await r.Then(q => q.AsNoTrackingWithIdentityResolution().Include(i => i.Lines).ThenInclude(l => l.Product)).ToListAsync(default))
            .Right().Single(i => i.Number == "a1").Lines.Single().Product.CategoryId.Should().Be(5);
        (await r.Then(q => q.Where(i => db.Flags.Any(f => f.InvoiceId == i.Id))).ToListAsync(default)).Right().Should().ContainSingle();
    }

    [Fact]
    public async Task Row_16_mutation_shapes()
    {
        using var h = Create();
        h.Grant<DeleteInvoices>(A);
        var r = (await h.AccessAsync<DeleteInvoices>()).Query(h.Db.Invoices);
        var calls = h.Provider.Calls;
        h.Sql.Commands.Clear();

        foreach (var shaped in new[]
                 {
                     r.Then(q => q.OrderBy(i => i.Number).Take(1)),
                     r.Then(q => Queryable.Distinct(q))
                 })
            Reject(() => shaped.ExecuteDeleteAsync(default));
        Reject(() => r.Then(q => q.Select(i => i)).ExecuteDeleteAsync(default));

        h.Provider.Calls.Should().Be(calls);
        h.Sql.Commands.Should().BeEmpty();
        h.Invoices.Should().HaveCount(5);

        (await r.Then(q => q.Where(i => i.Amount == 10)).ExecuteDeleteAsync(default)).Right().Should().Be(1);
        h.Invoices.Should().HaveCount(4);
    }

    [Fact]
    public async Task Row_17_bulk_setter_policy()
    {
        using var h = new EfHarness<CtxA>(BindingSets.AmountCondition);
        h.Grant<UpdateInvoices>(A);
        var r = (await h.AccessAsync<UpdateInvoices>()).Query(h.Db.Invoices);
        var calls = h.Provider.Calls;
        h.Sql.Commands.Clear();

        Reject(() => r.ExecuteUpdateAsync(s => s.SetProperty(i => i.CompanyId, B), default));
        Reject(() => r.ExecuteUpdateAsync(s => s.SetProperty(i => i.CompanyId, i => i.PreviousCompanyId ?? B), default));
        Reject(() => r.ExecuteUpdateAsync(s => s.SetProperty(i => i.Amount, 5), default))
            .WithMessage("*Amount*");

        h.Provider.Calls.Should().Be(calls);
        h.Sql.Commands.Should().BeEmpty();
        h.Invoices.Count(i => i.CompanyId == A).Should().Be(3);

        h.Sql.Commands.Clear();
        (await r.ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, "Archived"), default)).Right().Should().Be(3);
        (await r.ExecuteUpdateAsync(s => s.SetProperty(i => i.Note, i => i.Note + "!"), default)).Right().Should().Be(3);
        h.Sql.Commands.Should().HaveCount(2).And.OnlyContain(c => c.StartsWith("UPDATE"));
        h.Invoices.Where(i => i.CompanyId == A).Should().OnlyContain(i => i.Status == "Archived");
        h.Invoices.Where(i => i.CompanyId == B).Should().OnlyContain(i => i.Status == "New");
    }

    [Fact]
    public async Task Row_17_an_unanalyzable_binding_rejects_every_update()
    {
        using var h = new EfHarness<CtxA>(BindingSets.Whole);
        h.Grant<UpdateInvoices>(A);
        var r = (await h.AccessAsync<UpdateInvoices>()).Query(h.Db.Invoices);

        Reject(() => r.ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, "x"), default));
    }

    [Fact]
    public async Task Row_14_per_resource_move_is_denied_for_an_ungranted_destination()
    {
        using var h = Create();
        h.Grant<UpdateInvoices>(A);
        var access = await h.AccessAsync<UpdateInvoices>();
        var invoice = (await access.Query(h.Db.Invoices).Then(q => q.Where(i => i.Number == "a1")).SingleOrDefaultAsync(default)).Right().IfNone(() => throw new InvalidOperationException());

        invoice.CompanyId = B;
        (await access.EnsureAsync(invoice, default)).Left().Should().BeOfType<PermissionDeniedException>();
        h.Db.ChangeTracker.Clear();
        h.Invoices.Single(i => i.Number == "a1").CompanyId.Should().Be(A);
    }

    [Fact]
    public async Task AC3_an_unsupported_filter_fails_explicitly_and_the_provider_down_sends_no_sql()
    {
        using var h = Create();
        h.Grant<ReadInvoices>(A);
        var access = await h.AccessAsync<ReadInvoices>();
        var r = access.Query(h.Db.Invoices);
        var failure = () => r.Then(q => q.IgnoreQueryFilters());
        failure.Should().Throw<AuthorizationConfigurationException>().WithMessage("*IgnoreQueryFilters*");

        h.Provider.Down = true;
        h.Time.Advance(TimeSpan.FromMinutes(6));
        h.Sql.Commands.Clear();
        (await r.ToListAsync(default)).Left().Should().BeOfType<AccessResolutionException>();
        h.Sql.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task Dual_path_terminals_and_point_checks_agree_including_null_members_and_navigations()
    {
        using var h = Create();
        var restricted = new Company { Id = Guid.NewGuid(), Name = "R", Region = "restricted" };
        var nullRegion = new Company { Id = Guid.NewGuid(), Name = "N", Region = null };
        h.Db.AddRange(restricted, nullRegion);
        h.Db.AddRange(
            new Invoice { Id = Guid.NewGuid(), CompanyId = A, Number = "n-secret", Note = "secret" },
            new Invoice { Id = Guid.NewGuid(), CompanyId = A, Number = "n-restricted", Note = "x", Amount = 1 },
            new Invoice { Id = Guid.NewGuid(), CompanyId = A, Number = "n-null" });
        await h.Db.SaveChangesAsync();
        h.Db.Invoices.Where(i => i.Number == "n-restricted").ExecuteUpdate(s => s.SetProperty(i => i.CompanyId, restricted.Id));
        h.Db.Invoices.Where(i => i.Number == "n-null").ExecuteUpdate(s => s.SetProperty(i => i.CompanyId, nullRegion.Id));
        h.Db.ChangeTracker.Clear();

        h.Provider.Grants = () => [EfHarness<CtxA>.GrantFor<ReadInvoices>(A, restricted.Id, nullRegion.Id)];
        var access = await h.AccessAsync<ReadInvoices>();

        var allowedByQuery = (await access.Query(h.Db.Invoices.Include(i => i.Company).AsNoTracking()).ToListAsync(default)).Right();
        var all = await h.Db.Invoices.Include(i => i.Company).AsNoTracking().ToListAsync();
        var allowedByPoint = new List<string>();
        foreach (var invoice in all)
        {
            if ((await access.IsAllowedAsync(invoice, default)).Right())
                allowedByPoint.Add(invoice.Number);
        }

        allowedByQuery.Select(i => i.Number).Should().BeEquivalentTo(allowedByPoint);
        allowedByPoint.Should().Contain(["a1", "a2", "n-null"]).And.NotContain(["n-secret", "n-restricted", "b1"]);
    }
}
