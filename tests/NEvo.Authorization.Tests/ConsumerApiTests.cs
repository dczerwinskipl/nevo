using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;

using NEvo.Authorization.Extensibility;
using NEvo.Authorization.TestExecutor;

using Xunit;

using static NEvo.Authorization.Tests.Harness;
using static NEvo.Authorization.Tests.TestData;

namespace NEvo.Authorization.Tests;

/// <summary>The handle-free common path, typed operators and Option terminals (DEC-21) with the in-memory executors.</summary>
public class ConsumerApiTests
{
    private static Invoice[] Rows() =>
    [
        new(CompanyA, 10, "o1", Tags: ["x", "y"]), new(CompanyA, 20, "o2", Tags: ["z"]), new(CompanyA, 30, "o3", Tags: []),
        new(CompanyB, 100, "o4"), new(CompanyB, 200, "o5")
    ];

    private static void GrantA(Harness h) => h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];

    [Fact]
    public async Task Typed_operators_give_the_same_rows_as_the_equivalent_Then_chain()
    {
        using var h = new Harness();
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var request = h.Authorizer.For<UpdateInvoices>();

        var typed = await request.Query(Rows().AsQueryable())
            .Where(i => i.Amount >= 10).OrderByDescending(i => i.Owner).ThenBy(i => i.Amount).Skip(1).Take(2).Select(i => i.Amount).ToListAsync(default);
        var then = await request.Query(Rows().AsQueryable())
            .Then(q => q.Where(i => i.Amount >= 10).OrderByDescending(i => i.Owner).ThenBy(i => i.Amount).Skip(1).Take(2).Select(i => i.Amount)).ToListAsync(default);

        typed.Right().Should().Equal(20m, 10m);
        typed.Right().Should().Equal(then.Right());

        (await request.Query(Rows().AsQueryable()).Select(i => i.CompanyId).Distinct().CountAsync(default)).Right().Should().Be(1);
        (await request.Query(Rows().AsQueryable()).SelectMany(i => i.Tags!).ToListAsync(default)).Right().Should().BeEquivalentTo("x", "y", "z");
        (await request.Query(Rows().AsQueryable()).GroupBy(i => i.CompanyId).Select(g => g.Sum(i => i.Amount)).ToListAsync(default)).Right().Should().Equal(60m);
    }

    [Fact]
    public async Task Request_recipe_is_bound_to_its_frame_and_a_recipe_without_identity_fails_closed()
    {
        using var h = new Harness();
        GrantA(h);
        var request = h.Authorizer.For<UpdateInvoices>();

        var anonymous = request.Query(Rows().AsQueryable());
        (await anonymous.ToListAsync(default)).Left().Should().BeOfType<IdentityUnavailableException>();
        (await anonymous.Where(i => i.Amount > 1).AnyAsync(default)).Left().Should().BeOfType<IdentityUnavailableException>();
        h.Provider.Calls.Should().Be(0);

        using var frameA = h.Frames.Begin(Identity(Anna));
        await anonymous.Invoking(x => x.ToListAsync(default)).Should().ThrowAsync<AuthorizationConfigurationException>();

        var recipe = request.Query(Rows().AsQueryable());
        (await recipe.ToListAsync(default)).Right().Should().HaveCount(3);
        using (h.Frames.Begin(Identity(Ben)))
            await recipe.Invoking(x => x.ToListAsync(default)).Should().ThrowAsync<AuthorizationConfigurationException>();
        (await recipe.ToListAsync(default)).Right().Should().HaveCount(3);
    }

    [Fact]
    public async Task Request_IsAllowedAsync_agrees_with_the_handle_and_uses_the_current_frame()
    {
        using var h = new Harness();
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var request = h.Authorizer.For<UpdateInvoices>();
        var access = (await request.GetAccessAsync(default)).Right();

        foreach (var row in Rows())
            (await request.IsAllowedAsync(row, default)).Right().Should().Be((await access.IsAllowedAsync(row, default)).Right());

        (await request.IsAllowedAsync(Rows()[0], default)).Right().Should().BeTrue();
        (await request.IsAllowedAsync(Rows()[3], default)).Right().Should().BeFalse();

        h.Provider.Grants = _ => [];
        h.Time.Advance(TimeSpan.FromMinutes(6));
        (await request.IsAllowedAsync(Rows()[0], default)).Right().Should().BeFalse("a fresh snapshot is resolved");

        // Point-only conditions are a configuration error here, as on the handle.
        var read = h.Authorizer.For<ReadInvoices>();
        await read.Invoking(r => r.IsAllowedAsync(Rows()[0], default)).Should().ThrowAsync<AuthorizationConfigurationException>();
    }

    [Fact]
    public async Task Request_IsAllowedAsync_acquires_one_snapshot_even_when_time_passes_during_the_operation()
    {
        using var h = new Harness();
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        h.Time.Tick = TimeSpan.FromMinutes(10);

        (await h.Authorizer.For<UpdateInvoices>().IsAllowedAsync(Rows()[0], default)).Right().Should().BeTrue();

        h.Provider.Calls.Should().Be(1);
    }

    [Fact]
    public async Task An_anonymous_recipe_fails_without_io_in_its_own_frame_and_is_rejected_in_another()
    {
        using var h = new Harness();
        GrantA(h);
        var recipe = h.Authorizer.For<UpdateInvoices>().Query(Rows().AsQueryable());

        (await recipe.ToListAsync(default)).Left().Should().BeOfType<IdentityUnavailableException>();
        (await recipe.CountAsync(default)).Left().Should().BeOfType<IdentityUnavailableException>();
        h.Provider.Calls.Should().Be(0);

        using (h.Frames.Begin(Identity(Anna)))
            await recipe.Invoking(r => r.ToListAsync(default)).Should().ThrowAsync<AuthorizationConfigurationException>();

        (await recipe.ToListAsync(default)).Left().Should().BeOfType<IdentityUnavailableException>();
    }

    [Fact]
    public async Task Only_Where_keeps_the_recipe_mutation_safe()
    {
        var executor = new RecordingExecutor();
        using var h = new Harness(b => b.Services.AddSingleton<IAuthorizedQueryExecutor>(executor));
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var spy = h.Authorizer.For<UpdateInvoices>().Query(new SpyQueryable<Invoice>(Rows()));

        Action[] rejected =
        [
            () => _ = spy.OrderBy(i => i.Amount).ExecuteDeleteAsync(default),
            () => _ = spy.OrderByDescending(i => i.Amount).ExecuteDeleteAsync(default),
            () => _ = spy.OrderBy(i => i.Amount).ThenBy(i => i.Owner).ExecuteDeleteAsync(default),
            () => _ = spy.Skip(1).ExecuteDeleteAsync(default),
            () => _ = spy.Take(1).ExecuteDeleteAsync(default),
            () => _ = spy.Distinct().ExecuteDeleteAsync(default),
            () => _ = spy.Select(i => i).ExecuteDeleteAsync(default),
            () => _ = spy.GroupBy(i => i.Owner).ExecuteDeleteAsync(default),
            () => _ = spy.SelectMany(i => i.Tags!).ExecuteDeleteAsync(default)
        ];
        foreach (var call in rejected)
            call.Should().Throw<AuthorizationConfigurationException>();

        executor.DeleteCalls.Should().Be(0);
        (await spy.Where(i => i.Amount > 10).Where(i => i.Amount < 1000).ExecuteDeleteAsync(default)).Right().Should().Be(2);
        executor.DeleteCalls.Should().Be(1);
    }

    [Fact]
    public async Task Typed_operators_enforce_the_allowlist_like_Then()
    {
        using var h = new Harness();
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var query = h.Authorizer.For<UpdateInvoices>().Query(Rows().AsQueryable());
        var other = Rows().AsQueryable();

        // Additional roots are allowed in Where only (rule 4), through either spelling.
        query.Where(i => other.Any(o => o.Owner == i.Owner));
        query.Then(q => q.Where(i => other.Any(o => o.Owner == i.Owner)));

        foreach (var call in new Action[]
                 {
                     () => query.Select(i => other.Count()),
                     () => query.Then(q => q.Select(i => other.Count())),
                     () => query.OrderBy(i => other.Count()),
                     () => query.Then(q => q.OrderBy(i => other.Count())),
                     () => query.GroupBy(i => other.Count()),
                     () => query.Then(q => q.GroupBy(i => other.Count())),
                     () => query.SelectMany(i => other.Where(o => o.Amount > 0)),
                     () => query.Then(q => q.SelectMany(i => other.Where(o => o.Amount > 0))),
                     () => query.SelectMany(i => i.Tags!.Where(t => t != "x")),
                     () => query.Then(q => q.SelectMany(i => i.Tags!.Where(t => t != "x")))
                 })
            call.Should().Throw<AuthorizationConfigurationException>();

        // Typed operators validate before any snapshot or I/O.
        h.Provider.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Option_terminals_return_None_for_absence_and_Some_for_zero_and_null_projections_become_None()
    {
        using var h = new Harness();
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var request = h.Authorizer.For<UpdateInvoices>();
        IQueryable<Invoice> Source() => Rows().Append(new Invoice(CompanyA, 0, "zero", Tags: null)).AsQueryable();

        var zero = (await request.Query(Source()).Where(i => i.Owner == "zero").Select(i => i.Amount).FirstOrNoneAsync(default)).Right();
        zero.IsSome.Should().BeTrue();
        zero.IfNone(-1m).Should().Be(0m);
        (await request.Query(Source()).Where(i => i.Owner == "o4").Select(i => i.Amount).FirstOrNoneAsync(default)).Right().IsNone.Should().BeTrue();
        (await request.Query(Source()).Where(i => i.Owner == "zero").Select(i => i.Tags).FirstOrNoneAsync(default)).Right().IsNone.Should().BeTrue("a projected null is None");

        (await request.Query(Source()).MaxAsync(i => i.Amount, default)).Right().IfNone(-1m).Should().Be(30m);
        (await request.Query(Source()).MinAsync(i => i.Amount, default)).Right().IfNone(-1m).Should().Be(0m);
        (await request.Query(Source()).Where(i => i.Amount > 5000).MaxAsync(i => i.Amount, default)).Right().IsNone.Should().BeTrue();
        (await request.Query(Source()).Where(i => i.Amount > 5000).AverageAsync(i => i.Amount, default)).Right().IsNone.Should().BeTrue();
        (await request.Query(Source()).AverageAsync(i => (int)i.Amount, default)).Right().IfNone(-1).Should().Be(15.0);
        (await request.Query(Source()).Where(i => i.Amount > 5000).SumAsync(i => i.Amount, default)).Right().Should().Be(0m);

        h.Provider.Down = true;
        h.Time.Advance(TimeSpan.FromMinutes(6));
        (await request.Query(Source()).Select(i => i.Amount).FirstOrNoneAsync(default)).Left().Should().BeOfType<AccessResolutionException>();
        (await request.Query(Source()).MaxAsync(i => i.Amount, default)).Left().Should().BeOfType<AccessResolutionException>();
    }
}
