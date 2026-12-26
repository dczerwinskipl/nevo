using FluentAssertions;
using LanguageExt;
using Xunit;
using System.Linq.Expressions;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization.TestExecutor;
using NEvo.Authorization.Extensibility;
using static NEvo.Authorization.Tests.Harness;
using static NEvo.Authorization.Tests.TestData;

namespace NEvo.Authorization.Tests;

public static class FakeProviderOperators
{
    public static IQueryable<T> IgnoreQueryFilters<T>(this IQueryable<T> source) => source;

    public static IQueryable<T> TagWith<T>(this IQueryable<T> source, string tag) => source;
}

public class AuthorizedQueryTests
{
    private static Invoice[] Rows() =>
    [
        new(CompanyA, 10, "o1", Tags: ["x", "y"]), new(CompanyA, 20, "o2", Tags: ["z"]), new(CompanyA, 30, "o3", Tags: []),
        new(CompanyB, 100, "o4"), new(CompanyB, 200, "o5")
    ];

    private static IQueryable<Invoice> Source() => Rows().AsQueryable();

    private static async Task<PermissionAccess> UpdateAccess(Harness h)
        => (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();

    private static void GrantA(Harness h) => h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];

    [Fact]
    public async Task Clock_table_rows_3_to_7_and_11_with_the_enumerable_executor()
    {
        using var h = new Harness();
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = await UpdateAccess(h);
        var r = access.Query(Source()).Then(q => q.OrderBy(i => i.Amount));

        (await r.ToListAsync(default)).Right().Select(i => i.Amount).Should().Equal(10, 20, 30);

        // Within the bound: a revocation is not seen yet.
        h.Provider.Grants = _ => [];
        h.Time.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        (await r.ToListAsync(default)).Right().Should().HaveCount(3);
        h.Provider.Calls.Should().Be(1);

        // Expiry alone hides nothing when the grants are unchanged.
        GrantA(h);
        h.Time.Advance(TimeSpan.FromSeconds(2));
        (await r.ToListAsync(default)).Right().Should().HaveCount(3);
        h.Provider.Calls.Should().Be(2);

        // Revoked: empty, and repeated execution reflects each refresh.
        h.Provider.Grants = _ => [];
        h.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        (await r.ToListAsync(default)).Right().Should().BeEmpty();
        (await r.CountAsync(default)).Right().Should().Be(0);

        // Provider down: Left, never an empty Right and never the old grants.
        GrantA(h);
        h.Provider.Down = true;
        h.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        (await r.ToListAsync(default)).Left().Should().BeOfType<AccessResolutionException>();
        (await r.CountAsync(default)).Left().Should().BeOfType<AccessResolutionException>();

        // Restored: every operation refreshes and sees A again.
        h.Provider.Down = false;
        h.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        (await r.ToListAsync(default)).Right().Should().HaveCount(3);
    }

    [Fact]
    public async Task Frame_switch_throws_and_the_handle_works_again_afterwards()
    {
        using var h = new Harness();
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = await UpdateAccess(h);
        var r = access.Query(Source());

        using (h.Frames.Begin(Identity(Ben)))
            await r.Invoking(x => x.ToListAsync(default)).Should().ThrowAsync<AuthorizationConfigurationException>();

        (await r.ToListAsync(default)).Right().Should().HaveCount(3);
    }

    [Fact]
    public async Task Empty_source_returns_empty_and_a_down_provider_is_not_an_empty_result()
    {
        using var h = new Harness();
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = await UpdateAccess(h);
        var data = new List<Invoice>();
        var r = access.Query(data.AsQueryable());

        (await r.ToListAsync(default)).Right().Should().BeEmpty();

        h.Provider.Down = true;
        h.Time.Advance(TimeSpan.FromMinutes(6));
        (await r.ToListAsync(default)).Left().Should().BeOfType<AccessResolutionException>();

        h.Provider.Down = false;
        data.Add(new Invoice(CompanyA, 1));
        (await access.Query(data.AsQueryable()).ToListAsync(default)).Right().Should().HaveCount(1);
    }

    [Fact]
    public async Task Terminals_return_materialized_authorized_values()
    {
        using var h = new Harness();
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var r = (await UpdateAccess(h)).Query(Source());

        (await r.CountAsync(default)).Right().Should().Be(3);
        (await r.LongCountAsync(default)).Right().Should().Be(3L);
        (await r.AnyAsync(default)).Right().Should().BeTrue();
        (await r.Then(q => q.Where(i => i.Amount > 1000)).AnyAsync(default)).Right().Should().BeFalse();
        (await r.SumAsync(i => i.Amount, default)).Right().Should().Be(60m);
        (await r.MinAsync(i => i.Amount, default)).Right().IfNone(-1m).Should().Be(10m);
        (await r.MaxAsync(i => i.Amount, default)).Right().IfNone(-1m).Should().Be(30m);
        (await r.AverageAsync(i => i.Amount, default)).Right().IfNone(-1m).Should().Be(20m);
        (await r.Then(q => q.Where(i => i.Amount > 1000)).AverageAsync(i => i.Amount, default)).Right().IsNone.Should().BeTrue();
        (await r.Then(q => q.OrderBy(i => i.Amount)).FirstOrNoneAsync(default)).Right().IfNoneUnsafe((Invoice?)null)!.Amount.Should().Be(10m);
        (await r.Then(q => q.Where(i => i.Amount > 1000)).FirstOrNoneAsync(default)).Right().IsNone.Should().BeTrue();
        (await r.Then(q => q.Where(i => i.Amount > 1000)).SingleOrNoneAsync(default)).Right().IsNone.Should().BeTrue();
        (await r.Then(q => q.Where(i => i.Amount == 20)).SingleOrNoneAsync(default)).Right().IfNoneUnsafe((Invoice?)null)!.Owner.Should().Be("o2");
        (await r.SingleOrNoneAsync(default)).Left().Should().BeOfType<InvalidOperationException>();
        (await r.ToListAsync(default)).Right().Should().BeOfType<List<Invoice>>();
    }

    [Fact]
    public async Task Accepted_shapes_only_ever_produce_authorized_derived_elements()
    {
        using var h = new Harness();
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var r = (await UpdateAccess(h)).Query(Source());
        var flags = new[] { 10m, 20m }.AsQueryable();

        (await r.Then(q => q.OrderBy(i => i.Amount).Skip(1).Take(1)).ToListAsync(default)).Right().Single().Amount.Should().Be(20m);
        (await r.Then(q => q.Select(i => i.Amount)).ToListAsync(default)).Right().Should().BeEquivalentTo(new[] { 10m, 20m, 30m });
        (await r.Then(q => q.GroupBy(i => i.CompanyId).Select(g => new { g.Key, Total = g.Sum(i => i.Amount) })).ToListAsync(default))
            .Right().Should().ContainSingle().Which.Total.Should().Be(60m);
        (await r.Then(q => q.SelectMany(i => i.Tags!)).ToListAsync(default)).Right().Should().BeEquivalentTo("x", "y", "z");
        (await r.Then(q => q.Where(i => flags.Any(f => f == i.Amount))).CountAsync(default)).Right().Should().Be(2);
        (await r.Then(q => q.Where(i => i.Amount > 10)).Then(q => q.OrderByDescending(i => i.Amount)).ToListAsync(default))
            .Right().Select(i => i.Amount).Should().Equal(30, 20);
    }

    [Fact]
    public async Task Rejected_shapes_throw_before_any_snapshot_or_provider_call()
    {
        var spy = new SpyQueryProvider();
        var executor = new RecordingExecutor();
        using var h = new Harness(b => b.Services.AddSingleton<IAuthorizedQueryExecutor>(executor));
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = await UpdateAccess(h);
        var callsBefore = h.Provider.Calls;
        var source = new SpyQueryable<Invoice>(Rows(), spy);
        var other = source;
        var r = access.Query(source);

        void Rejected<TOut>(Expression<Func<IQueryable<Invoice>, IQueryable<TOut>>> shape)
            => r.Invoking(x => x.Then(shape)).Should().Throw<AuthorizationConfigurationException>();

        Rejected(q => q.Concat(other));
        Rejected(q => q.Union(other));
        Rejected(q => q.Intersect(other));
        Rejected(q => q.Except(other));
        Rejected(q => q.Append(new Invoice(CompanyB, 1)));
        Rejected(q => q.Prepend(new Invoice(CompanyB, 1)));
        Rejected(q => q.DefaultIfEmpty());
        Rejected(q => q.Join(other, a => a.Owner, b => b.Owner, (a, b) => a));
        Rejected(q => q.GroupJoin(other, a => a.Owner, b => b.Owner, (a, bs) => a));
        Rejected(q => q.Zip(other, (a, b) => a));
        Rejected(q => q.IgnoreQueryFilters());
        Rejected(q => q.Select(i => other.Count()));
        Rejected(q => q.OrderBy(i => other.Count()));
        Rejected(q => q.Select(i => i.Amount + other.Sum(o => o.Amount)));
        Rejected(q => q.Select((i, index) => i));
        Rejected(q => q.GroupBy(i => i.CompanyId, EqualityComparer<Guid>.Default));
        Rejected(q => q.SelectMany(i => other));
        Rejected(q => q.SelectMany(i => i.Tags!.Select(t => t)));
        Rejected(q => q.AsQueryable());
        // Parameter escape: used twice, inside a nested lambda or inside a projection.
        Rejected(q => q.Select(i => q.Count()));
        Rejected(q => q.Select(i => new Holder(q)));
        Rejected(q => q.Where(i => q.Any()));
        Rejected(q => q.Take(q.Count()));
        // The terminal selectors follow the non-predicate rule.
        r.Invoking(x => { _ = x.SumAsync(i => other.Count(), default); }).Should().Throw<AuthorizationConfigurationException>();

        spy.Calls.Should().BeEmpty();
        h.Provider.Calls.Should().Be(callsBefore);

        // Predicate positions admit extra roots.
        r.Invoking(x => x.Then(q => q.Where(i => other.Any(o => o.Owner == i.Owner)))).Should().NotThrow();
        r.Invoking(x => x.Then(q => q.TakeWhile(i => other.Any()))).Should().NotThrow();
    }

    private sealed record Holder(IQueryable<Invoice> Source);

    [Fact]
    public async Task Executor_pass_through_operators_are_admitted_and_keep_mutation_safety()
    {
        var executor = new RecordingExecutor();
        executor.PassThrough.Add(typeof(FakeProviderOperators).GetMethod(nameof(FakeProviderOperators.TagWith))!);
        using var h = new Harness(b => b.Services.AddSingleton<IAuthorizedQueryExecutor>(executor));
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var r = (await UpdateAccess(h)).Query(new SpyQueryable<Invoice>(Rows()));

        r.Invoking(x => x.Then(q => q.TagWith("hello"))).Should().NotThrow();
        r.Invoking(x => x.Then(q => q.IgnoreQueryFilters())).Should().Throw<AuthorizationConfigurationException>();
        // TagWith keeps the recipe mutation-safe, so the bulk checks pass (the proof is reached).
        r.Then(q => q.TagWith("t")).Invoking(x => { _ = x.ExecuteUpdateAsync(s => s.SetProperty(i => i.Owner, "z"), default); }).Should().NotThrow();
        executor.ProofCalls.Should().Be(1);
    }

    [Fact]
    public async Task Query_configuration_errors_throw()
    {
        using var h = new Harness(b => b.AddScopeBindings<WeirdBindings>());
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = await UpdateAccess(h);

        // No binding for the declared dimension.
        access.Invoking(a => a.Query(new[] { "x" }.AsQueryable())).Should().Throw<AuthorizationConfigurationException>();

        // Kind-3 condition for (read, Invoice).
        h.Provider.Grants = _ => [GrantFor<ReadInvoices>(CompanyA)];
        using var read = h.Frames.Begin(Identity(Ben));
        var readAccess = (await h.Authorizer.For<ReadInvoices>().GetAccessAsync(default)).Right();
        readAccess.Invoking(a => a.Query(Source())).Should().Throw<AuthorizationConfigurationException>();

        // A provider without an executor, named in the message.
        var unknown = new SpyQueryable<Invoice>(Rows());
        access.Invoking(a => a.Query(unknown)).Should().Throw<AuthorizationConfigurationException>().WithMessage($"*{typeof(SpyQueryProvider).FullName}*");
    }

    [Fact]
    public async Task Bulk_calls_on_linq_to_objects_and_on_non_mutation_safe_recipes_throw_before_any_io()
    {
        var executor = new RecordingExecutor();
        using var h = new Harness(b => b.Services.AddSingleton<IAuthorizedQueryExecutor>(executor));
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = await UpdateAccess(h);
        var calls = h.Provider.Calls;

        var linq = access.Query(Source());
        linq.Invoking(x => { _ = x.ExecuteDeleteAsync(default); }).Should().Throw<AuthorizationConfigurationException>();
        linq.Invoking(x => { _ = x.ExecuteUpdateAsync(s => s.SetProperty(i => i.Owner, "z"), default); }).Should().Throw<AuthorizationConfigurationException>();

        var spy = access.Query(new SpyQueryable<Invoice>(Rows()));
        spy.Then(q => q.OrderBy(i => i.Amount).Take(1)).Invoking(x => { _ = x.ExecuteDeleteAsync(default); }).Should().Throw<AuthorizationConfigurationException>();
        spy.Then(q => q.Select(i => i)).Invoking(x => { _ = x.ExecuteDeleteAsync(default); }).Should().Throw<AuthorizationConfigurationException>();
        spy.Then(q => Queryable.Distinct(q)).Invoking(x => { _ = x.ExecuteDeleteAsync(default); }).Should().Throw<AuthorizationConfigurationException>();
        spy.Then(q => q.Where(i => i.Amount > 1).OrderBy(i => i.Amount)).Invoking(x => { _ = x.ExecuteUpdateAsync(s => s.SetProperty(i => i.Owner, "z"), default); })
            .Should().Throw<AuthorizationConfigurationException>();

        executor.DeleteCalls.Should().Be(0);
        executor.ProofCalls.Should().Be(0);
        h.Provider.Calls.Should().Be(calls);

        // Where-only recipes run as one statement against the authorized rows.
        (await spy.Then(q => q.Where(i => i.Amount > 10)).ExecuteDeleteAsync(default)).Right().Should().Be(2);
        executor.DeleteCalls.Should().Be(1);
    }

    [Fact]
    public async Task Bulk_update_runs_only_with_a_proven_disjointness_and_hands_both_setter_forms_to_the_visitor()
    {
        var executor = new RecordingExecutor();
        using var h = new Harness(b => b.Services.AddSingleton<IAuthorizedQueryExecutor>(executor));
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = await UpdateAccess(h);
        var r = access.Query(new SpyQueryable<Invoice>(Rows())).Then(q => q.Where(i => i.Amount > 0));
        var calls = h.Provider.Calls;

        IReadOnlyList<ProtectedPath>? seen = null;
        executor.Proof = paths =>
        {
            seen = paths;
            return new UpdateDisjointness.Unprovable("no proof");
        };

        r.Invoking(x => { _ = x.ExecuteUpdateAsync(s => s.SetProperty(i => i.Owner, "z"), default); })
            .Should().Throw<AuthorizationConfigurationException>().WithMessage("*no proof*per-resource*");
        seen.Should().ContainSingle().Which.Origin.Should().Contain("company");
        executor.Updates.Should().BeEmpty();
        h.Provider.Calls.Should().Be(calls, "the proof runs before the frame check, the snapshot and any I/O");

        executor.Proof = _ => throw new InvalidOperationException("boom");
        r.Invoking(x => { _ = x.ExecuteUpdateAsync(s => s.SetProperty(i => i.Owner, "z"), default); }).Should().Throw<AuthorizationConfigurationException>();

        var overlap = access.Query(new SpyQueryable<Invoice>(Rows())).Then(q => q.Where(i => true));
        executor.Proof = paths => new UpdateDisjointness.Overlap(paths[0], (Expression<Func<Invoice, Guid>>)(i => i.CompanyId), "dbo.Invoices.CompanyId");
        overlap.Invoking(x => { _ = x.ExecuteUpdateAsync(s => s.SetProperty(i => i.CompanyId, CompanyB), default); })
            .Should().Throw<AuthorizationConfigurationException>().WithMessage("*dbo.Invoices.CompanyId*");
        executor.Updates.Should().BeEmpty();
        h.Provider.Calls.Should().Be(calls);

        executor.Proof = _ => new UpdateDisjointness.Proven();
        var result = await r.ExecuteUpdateAsync(s => s
            .SetProperty(i => i.Owner, "z")
            .SetProperty(i => i.Amount, i => i.Amount + 1), default);

        result.Right().Should().Be(3);
        executor.Updates.Should().HaveCount(2);
        executor.Updates[0].Should().Contain("const").And.Contain("Owner").And.Contain("z");
        executor.Updates[1].Should().Contain("computed").And.Contain("Amount");
    }

    [Fact]
    public async Task Update_plan_rejects_empty_duplicate_and_query_valued_assignments()
    {
        var executor = new RecordingExecutor();
        using var h = new Harness(b => b.Services.AddSingleton<IAuthorizedQueryExecutor>(executor));
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var other = Source();
        var r = (await UpdateAccess(h)).Query(new SpyQueryable<Invoice>(Rows()));

        r.Invoking(x => { _ = x.ExecuteUpdateAsync(_ => { }, default); }).Should().Throw<AuthorizationConfigurationException>();
        r.Invoking(x => { _ = x.ExecuteUpdateAsync(s => s.SetProperty(i => i.Owner, "a").SetProperty(j => j.Owner, "b"), default); })
            .Should().Throw<AuthorizationConfigurationException>();
        r.Invoking(x => { _ = x.ExecuteUpdateAsync(s => s.SetProperty(i => i.Amount, i => other.Sum(o => o.Amount)), default); })
            .Should().Throw<AuthorizationConfigurationException>();
        executor.ProofCalls.Should().Be(0);
    }

    [Fact]
    public async Task An_unanalyzable_binding_rejects_every_update_even_when_the_executor_claims_a_proof()
    {
        var executor = new RecordingExecutor();
        using var h = new Harness(b =>
        {
            b.AddScopeBindings<WeirdBindings>();
            b.Services.AddSingleton<IAuthorizedQueryExecutor>(executor);
        });
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        using var frame = h.Frames.Begin(Identity(Anna));
        var r = (await UpdateAccess(h)).Query(new SpyQueryable<Weird>([new Weird(CompanyA, "n")]));

        r.Invoking(x => { _ = x.ExecuteUpdateAsync(s => s.SetProperty(w => w.Note, "z"), default); })
            .Should().Throw<AuthorizationConfigurationException>().WithMessage("*unanalyzable*");
        executor.Updates.Should().BeEmpty();
    }

    [Fact]
    public async Task Shape_validation_and_selectors_never_invoke_property_getters()
    {
        var executor = new RecordingExecutor();
        using var h = new Harness(b => b.Services.AddSingleton<IAuthorizedQueryExecutor>(executor));
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var r = (await UpdateAccess(h)).Query(new SpyQueryable<Invoice>(Rows()));
        var holder = new ProtectedPathTests.Holder();

        r.Invoking(x => x.Then(q => q.Select(i => holder.Id))).Should().NotThrow();
        using var cancelled = new CancellationTokenSource(); // the cancelled call stops before executing the selector
        cancelled.Cancel();
        (await r.SumAsync(i => holder.Id == Guid.Empty ? i.Amount : 0m, cancelled.Token)).Left().Should().BeAssignableTo<OperationCanceledException>();
        r.Invoking(x => x.Then(q => q.Select(i => holder.Items.Count()))).Should().Throw<AuthorizationConfigurationException>();

        holder.Invoked.Should().Be(0);
    }

    public static class InertStatics
    {
        public static int Initialized;

        public static class Holder
        {
            public static readonly IEnumerable<Guid> Items = Init();

            private static IEnumerable<Guid> Init()
            {
                Interlocked.Increment(ref Initialized);
                return [];
            }
        }
    }

    [Fact]
    public async Task Static_fields_are_classified_by_metadata_without_running_type_initializers()
    {
        var executor = new RecordingExecutor();
        using var h = new Harness(b => b.Services.AddSingleton<IAuthorizedQueryExecutor>(executor));
        GrantA(h);
        using var frame = h.Frames.Begin(Identity(Anna));
        var r = (await UpdateAccess(h)).Query(new SpyQueryable<Invoice>(Rows()));

        r.Invoking(x => x.Then(q => q.Select(i => InertStatics.Holder.Items.Count()))).Should().Throw<AuthorizationConfigurationException>();
        r.Invoking(x => { _ = x.SumAsync(i => InertStatics.Holder.Items.Count(), default); }).Should().Throw<AuthorizationConfigurationException>();

        InertStatics.Initialized.Should().Be(0);
    }

    [Fact]
    public async Task An_unbound_nested_lambda_prevents_execution_even_when_the_executor_reports_proven()
    {
        var executor = new RecordingExecutor();
        using var h = new Harness(b =>
        {
            b.AddScopeBindings<UnboundBindings>();
            b.Services.AddSingleton<IAuthorizedQueryExecutor>(executor);
        });
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        using var frame = h.Frames.Begin(Identity(Anna));
        var r = (await UpdateAccess(h)).Query(new SpyQueryable<Unbound>([new Unbound(CompanyA, "n")]));

        r.Invoking(x => { _ = x.ExecuteUpdateAsync(s => s.SetProperty(w => w.Note, "z"), default); })
            .Should().Throw<AuthorizationConfigurationException>().WithMessage("*unanalyzable*");
        executor.Updates.Should().BeEmpty();
    }

    public sealed class UnboundBindings : IScopeBindingProvider
    {
        private static readonly Guid[] Known = [CompanyA];

        public void Configure(ScopeBindingBuilder bindings)
            => bindings.For<Unbound>().Dimension(InvoiceScopes.Company, w => Known.Any(k => k == w.CompanyId) ? w.CompanyId : Guid.Empty);
    }

    public sealed record Unbound(Guid CompanyId, string Note);

    [Fact]
    public async Task Protected_paths_of_a_permission_cover_bindings_and_kind_2_conditions()
    {
        var executor = new RecordingExecutor();
        using var h = new Harness(b => b.Services.AddSingleton<IAuthorizedQueryExecutor>(executor));
        h.Provider.Grants = _ => [GrantFor<ApproveInvoices>(CompanyA)];
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = (await h.Authorizer.For<ApproveInvoices>().GetAccessAsync(default)).Right();
        IReadOnlyList<ProtectedPath>? seen = null;
        executor.Proof = p =>
        {
            seen = p;
            return new UpdateDisjointness.Proven();
        };

        await access.Query(new SpyQueryable<Invoice>(Rows())).ExecuteUpdateAsync(s => s.SetProperty(i => i.Locked, true), default);

        seen!.Select(p => p.Segments.Single().Body.ToString()).Should().BeEquivalentTo("i.CompanyId", "i.Amount", "i.Owner");
    }

    [Fact]
    public void No_public_member_exposes_an_enumerable_queryable_or_enumerator()
    {
        static bool Forbidden(Type type)
        {
            if (type.IsGenericType)
            {
                var definition = type.GetGenericTypeDefinition();
                if (definition == typeof(Expression<>))
                    return false;
                if (definition == typeof(IEnumerable<>) || definition == typeof(IAsyncEnumerable<>) || definition == typeof(IQueryable<>) || definition == typeof(IEnumerator<>))
                    return true;
                return type.GetGenericArguments().Any(Forbidden);
            }

            return type == typeof(System.Collections.IEnumerable) || type == typeof(System.Collections.IEnumerator) || type == typeof(IQueryable);
        }

        foreach (var type in new[] { typeof(PermissionAccess), typeof(AuthorizedQuery<Invoice>), typeof(AuthorizedUpdateSetters<Invoice>) })
        {
            foreach (var method in type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
            {
                Forbidden(method.ReturnType).Should().BeFalse($"{type.Name}.{method.Name} must not return a deferred sequence");
                foreach (var parameter in method.GetParameters().Where(p => typeof(Delegate).IsAssignableFrom(p.ParameterType)))
                    Forbidden(parameter.ParameterType).Should().BeFalse($"{type.Name}.{method.Name} must not accept a delegate over a sequence");
            }

            type.GetProperties().Where(p => Forbidden(p.PropertyType)).Should().BeEmpty();
        }

        typeof(AuthorizedQuery<Invoice>).GetMethod(nameof(AuthorizedQuery<Invoice>.ToListAsync))!.ReturnType
            .Should().Be(typeof(Task<Either<Exception, IReadOnlyList<Invoice>>>));
    }

    [Fact]
    public void Plans_and_assignments_cannot_be_constructed_outside_the_core()
    {
        typeof(AuthorizedUpdatePlan<Invoice>).GetConstructors().Should().BeEmpty();
        typeof(AuthorizedAssignment<Invoice>).GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
            .Should().OnlyContain(c => !c.IsPublic && !c.IsFamily && !c.IsFamilyOrAssembly);
        typeof(AuthorizedUpdateSetters<Invoice>).GetConstructors().Should().BeEmpty();
        typeof(RecordingExecutor).Assembly.GetReferencedAssemblies().Select(a => a.Name).Should().NotContain(n => n!.EndsWith("Tests"));
    }

    public sealed class WeirdBindings : IScopeBindingProvider
    {
        public void Configure(ScopeBindingBuilder bindings)
            => bindings.For<Weird>().Dimension(InvoiceScopes.Company, w => Weird.CompanyOf(w));
    }

    public sealed record Weird(Guid CompanyId, string Note)
    {
        public static Guid CompanyOf(Weird weird) => weird.CompanyId;
    }
}
