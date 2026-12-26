using NEvo.Authorization.Extensibility;
using FluentAssertions;
using LanguageExt;
using Xunit;
using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using static NEvo.Authorization.Tests.Harness;
using static NEvo.Authorization.Tests.TestData;

namespace NEvo.Authorization.Tests;

public class FrameTests
{
    [Fact]
    public async Task Nested_frames_keep_separate_memos_and_outer_is_restored_intact()
    {
        using var h = new Harness();
        h.Provider.Grants = id => [GrantFor<UpdateInvoices>(id.Actor == Anna ? CompanyA : CompanyB)];
        var invoiceA = new Invoice(CompanyA, 1);
        var invoiceB = new Invoice(CompanyB, 1);

        using (h.Frames.Begin(Identity(Anna)))
        {
            var outer = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();
            h.Provider.Calls.Should().Be(1);

            using (h.Frames.Begin(Identity(Ben)))
            {
                var inner = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();
                h.Provider.Calls.Should().Be(2);
                (await inner.EnsureAsync(invoiceB, default)).Right();
                (await inner.EnsureAsync(invoiceA, default)).Left().Should().BeOfType<PermissionDeniedException>();

                // The outer handle cannot be used under another frame.
                await outer.Invoking(o => o.EnsureAsync(invoiceA, default)).Should().ThrowAsync<AuthorizationConfigurationException>();
            }

            // Back in A: its original snapshot, no re-resolution and no trace of B.
            (await outer.EnsureAsync(invoiceA, default)).Right();
            (await outer.EnsureAsync(invoiceB, default)).Left().Should().BeOfType<PermissionDeniedException>();
            h.Provider.Calls.Should().Be(2);
        }
    }

    [Fact]
    public async Task Handle_used_after_its_frame_ended_throws()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        PermissionAccess access;
        using (h.Frames.Begin(Identity(Anna)))
            access = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();

        await access.Invoking(a => a.IsGrantedAsync(default)).Should().ThrowAsync<AuthorizationConfigurationException>();
    }

    [Fact]
    public async Task Claim_derived_local_roles_differ_per_frame()
    {
        using var h = new Harness(
            b => b.UseLocalRoles(r =>
            {
                r.Role("exporter").Grants<ExportReports>();
                r.AssignFromClaim();
            }),
            useControlledProvider: false);

        static ExecutionIdentity With(Principal p, string role)
            => ExecutionIdentity.For(p, new ClaimsPrincipal(new ClaimsIdentity([new Claim("role", role)])));

        using (h.Frames.Begin(With(Anna, "exporter")))
            (await h.Authorizer.For<ExportReports>().EnsureGrantedAsync(default)).Right();

        using (h.Frames.Begin(With(Ben, "other")))
        {
            (await h.Authorizer.For<ExportReports>().EnsureGrantedAsync(default)).Left().Should().BeOfType<PermissionDeniedException>();
            using (h.Frames.Begin(With(Anna, "exporter")))
                (await h.Authorizer.For<ExportReports>().EnsureGrantedAsync(default)).Right();
            (await h.Authorizer.For<ExportReports>().EnsureGrantedAsync(default)).Left().Should().BeOfType<PermissionDeniedException>();
        }
    }

    [Fact]
    public async Task Root_frame_is_created_from_the_identity_sources()
    {
        using var h = new Harness(rootIdentity: Identity(Anna));
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];

        (await h.Authorizer.For<UpdateInvoices>().EnsureGrantedAsync(default)).Right();
        (await h.Authorizer.For<UpdateInvoices>().EnsureGrantedAsync(default)).Right();
        h.Provider.Calls.Should().Be(1);

        using (h.Frames.Begin(Identity(Ben)))
            (await h.Authorizer.For<UpdateInvoices>().EnsureGrantedAsync(default)).Right();
        h.Provider.Calls.Should().Be(2);
    }

    [Fact]
    public async Task Without_an_identity_checks_fail_closed_without_calling_the_provider()
    {
        using var h = new Harness();

        (await h.Authorizer.For<UpdateInvoices>().EnsureGrantedAsync(default)).Left().Should().BeOfType<IdentityUnavailableException>();
        h.Provider.Calls.Should().Be(0);
    }

    [Fact]
    public void Current_identity_throws_at_construction_without_identity_and_returns_it_with_one()
    {
        using var h = new Harness();
        h.Scope.ServiceProvider.Invoking(sp => sp.GetRequiredService<ICurrentIdentity>()).Should().Throw<IdentityUnavailableException>();

        using (h.Frames.Begin(Identity(Anna)))
        {
            using var scope = h.Root.CreateScope();
            scope.ServiceProvider.GetRequiredService<ICurrentIdentity>().Identity.Actor.Should().Be(Anna);
        }
    }

    [Fact]
    public async Task Handle_captured_by_a_child_context_stops_working_after_the_frame_is_disposed()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        var resume = new TaskCompletionSource();
        var entered = new TaskCompletionSource();
        Task<Either<Exception, bool>> child;
        var frame = h.Frames.Begin(Identity(Anna));
        var access = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();
        child = Task.Run(async () =>
        {
            entered.SetResult();
            await resume.Task;
            return await access.IsGrantedAsync(default);
        });
        await entered.Task;
        frame.Dispose();
        resume.SetResult();

        await child.Invoking(c => c).Should().ThrowAsync<AuthorizationConfigurationException>();
    }

    [Fact]
    public void Current_identity_follows_the_active_frame_on_every_resolution()
    {
        using var h = new Harness();
        using var a = h.Frames.Begin(Identity(Anna));
        var sp = h.Scope.ServiceProvider;

        sp.GetRequiredService<ICurrentIdentity>().Identity.Actor.Should().Be(Anna);
        using (h.Frames.Begin(Identity(Ben)))
            sp.GetRequiredService<ICurrentIdentity>().Identity.Actor.Should().Be(Ben);
        sp.GetRequiredService<ICurrentIdentity>().Identity.Actor.Should().Be(Anna);
    }

    [Fact]
    public async Task Frame_disposal_is_idempotent()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        using var outer = h.Frames.Begin(Identity(Anna));
        var access = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();
        var inner = h.Frames.Begin(Identity(Ben));
        inner.Dispose();
        inner.Dispose();

        (await access.IsGrantedAsync(default)).Right().Should().BeTrue();
    }
}

public class PointCheckTests
{
    [Fact]
    public async Task Missing_grants_never_allow()
    {
        using var h = new Harness();
        using var frame = h.Frames.Begin(Identity(Anna));
        var invoice = new Invoice(CompanyA, 1);

        h.Provider.Grants = _ => [];
        (await h.Authorizer.For<UpdateInvoices>().EnsureGrantedAsync(default)).Left().Should().BeOfType<PermissionDeniedException>();
        (await h.Authorizer.For<UpdateInvoices>().EnsureAsync(invoice, default)).Left().Should().BeOfType<PermissionDeniedException>();
        var access = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();
        (await access.IsGrantedAsync(default)).Right().Should().BeFalse();
        (await access.IsAllowedAsync(invoice, default)).Right().Should().BeFalse();
    }

    [Fact]
    public async Task Unavailable_provider_yields_left_for_every_entry_point()
    {
        using var h = new Harness();
        h.Provider.Down = true;
        using var frame = h.Frames.Begin(Identity(Anna));
        var invoice = new Invoice(CompanyA, 1);

        (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Left().Should().BeOfType<AccessResolutionException>();
        (await h.Authorizer.For<UpdateInvoices>().EnsureGrantedAsync(default)).Left().Should().BeOfType<AccessResolutionException>();
        (await h.Authorizer.For<UpdateInvoices>().EnsureAsync(invoice, default)).Left().Should().BeOfType<AccessResolutionException>();
    }

    [Fact]
    public async Task Scope_is_enforced_per_company()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA), GrantFor<UpdateInvoices>(CompanyB)];
        using var frame = h.Frames.Begin(Identity(Anna));
        var request = h.Authorizer.For<UpdateInvoices>();

        (await request.EnsureAsync(new Invoice(CompanyA, 1), default)).Right();
        (await request.EnsureAsync(new Invoice(CompanyB, 1), default)).Right();
        (await request.EnsureAsync(new Invoice(CompanyC, 1), default)).Left().Should().BeOfType<PermissionDeniedException>();
    }

    [Fact]
    public async Task Unrestricted_grant_allows_any_company()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantUnrestricted<UpdateInvoices>()];
        using var frame = h.Frames.Begin(Identity(Anna));

        (await h.Authorizer.For<UpdateInvoices>().EnsureAsync(new Invoice(CompanyC, 1), default)).Right();
    }

    [Fact]
    public async Task Grants_of_other_permissions_do_not_apply_and_denial_leaks_no_resource_data()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<ReadInvoices>(CompanyA)];
        using var frame = h.Frames.Begin(Identity(Anna));

        var failure = (await h.Authorizer.For<UpdateInvoices>().EnsureAsync(new Invoice(CompanyA, 1), default)).Left();

        failure.Should().BeOfType<PermissionDeniedException>().Which.Permission.Should().Be(Id<UpdateInvoices>());
        failure.Message.Should().NotContain(CompanyA.ToString());
    }

    [Fact]
    public async Task Grants_for_unregistered_permissions_are_filtered_out_of_the_snapshot()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [new Grant(PermissionId.Parse("unknown.thing"), C()), GrantFor<UpdateInvoices>(CompanyA)];
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();
        var state = h.Scope.ServiceProvider.GetRequiredService<IAuthorizationExecutionStateProvider>().Current;

        (await access.GetGrantsAsync(default)).Right().Should().ContainSingle().Which.Permission.Should().Be(Id<UpdateInvoices>());
        state.Memo.Current.IfNoneUnsafe((AccessSnapshot?)null)!.Grants.Should().ContainSingle();
    }

    [Fact]
    public async Task Kind2_condition_applies_on_a_scoped_permission_and_uses_the_context()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<ApproveInvoices>(CompanyA)];
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = (await h.Authorizer.For<ApproveInvoices>().GetAccessAsync(default)).Right();

        (await access.IsAllowedAsync(new Invoice(CompanyA, 10, "ben"), default)).Right().Should().BeTrue();
        (await access.IsAllowedAsync(new Invoice(CompanyA, 5000, "ben"), default)).Right().Should().BeFalse();
        (await access.IsAllowedAsync(new Invoice(CompanyA, 10, "anna"), default)).Right().Should().BeFalse();
        (await access.EnsureAsync(new Invoice(CompanyA, 5000, "ben"), default)).Left().Should().BeOfType<PermissionDeniedException>();
        (await access.EnsureAsync(new Invoice(CompanyB, 10, "ben"), default)).Left().Should().BeOfType<PermissionDeniedException>();
    }

    [Fact]
    public async Task Kind2_condition_applies_on_an_unscoped_permission()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [new Grant(Id<ExportReports>(), C())];
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = (await h.Authorizer.For<ExportReports>().GetAccessAsync(default)).Right();

        (await access.IsAllowedAsync(new Invoice(CompanyC, 10), default)).Right().Should().BeTrue();
        (await access.IsAllowedAsync(new Invoice(CompanyC, 5000), default)).Right().Should().BeFalse();
        (await access.EnsureAsync(new Invoice(CompanyC, 5000), default)).Left().Should().BeOfType<PermissionDeniedException>();
    }

    [Fact]
    public async Task Kind3_condition_throws_for_is_allowed_and_is_evaluated_by_ensure_on_a_scoped_permission()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<ReadInvoices>(CompanyA)];
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = (await h.Authorizer.For<ReadInvoices>().GetAccessAsync(default)).Right();

        await access.Invoking(a => a.IsAllowedAsync(new Invoice(CompanyA, 1), default)).Should().ThrowAsync<AuthorizationConfigurationException>();
        (await access.EnsureAsync(new Invoice(CompanyA, 1), default)).Right();
        (await access.EnsureAsync(new Invoice(CompanyA, 1, Locked: true), default)).Left().Should().BeOfType<PermissionDeniedException>();
        (await access.EnsureAsync(new Invoice(CompanyB, 1), default)).Left().Should().BeOfType<PermissionDeniedException>();
    }

    [Fact]
    public async Task Kind3_condition_on_an_unscoped_permission()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [new Grant(Id<InternalAudit>(), C())];
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = (await h.Authorizer.For<InternalAudit>().GetAccessAsync(default)).Right();

        await access.Invoking(a => a.IsAllowedAsync(new Invoice(CompanyA, 1), default)).Should().ThrowAsync<AuthorizationConfigurationException>();
        (await access.EnsureAsync(new Invoice(CompanyA, 1), default)).Right();
        (await access.EnsureAsync(new Invoice(CompanyA, 1, Locked: true), default)).Left().Should().BeOfType<PermissionDeniedException>();
    }

    [Fact]
    public async Task Missing_binding_for_a_resource_type_throws()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();

        await access.Invoking(a => a.EnsureAsync("not an invoice", default)).Should().ThrowAsync<AuthorizationConfigurationException>();
        await access.Invoking(a => a.IsAllowedAsync("not an invoice", default)).Should().ThrowAsync<AuthorizationConfigurationException>();
    }

    [Fact]
    public async Task Request_level_ensure_reports_a_missing_binding_even_when_the_provider_fails()
    {
        using var h = new Harness();
        h.Provider.Down = true;
        using var frame = h.Frames.Begin(Identity(Anna));

        await h.Authorizer.For<UpdateInvoices>().Invoking(r => r.EnsureAsync("not an invoice", default))
            .Should().ThrowAsync<AuthorizationConfigurationException>();
        h.Provider.Calls.Should().Be(0);
    }

    [Fact]
    public void Unregistered_permission_throws()
    {
        using var h = new Harness();
        PermissionDescriptor unregistered = Permission.Define("not.registered", "No");

        h.Authorizer.Invoking(a => a.For(unregistered)).Should().Throw<AuthorizationConfigurationException>();
    }

    [Fact]
    public async Task Derived_predicate_is_cached_per_snapshot_and_rebuilt_after_refresh()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();
        var invoice = new Invoice(CompanyA, 1);
        var memo = h.Scope.ServiceProvider.GetRequiredService<IAuthorizationExecutionStateProvider>().Current.Memo;
        var snapshot = memo.Current.IfNoneUnsafe((AccessSnapshot?)null)!;
        var bindings = h.Root.GetRequiredService<BindingRegistry>().For<Invoice>();

        var first = PredicateComposer.For(snapshot, UpdateInvoices.Descriptor, bindings);
        (await access.EnsureAsync(invoice, default)).Right();
        PredicateComposer.For(snapshot, UpdateInvoices.Descriptor, bindings).Should().BeSameAs(first);

        h.Time.Advance(TimeSpan.FromMinutes(6));
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyB)];
        (await access.EnsureAsync(invoice, default)).Left().Should().BeOfType<PermissionDeniedException>();
        memo.Current.IfNoneUnsafe((AccessSnapshot?)null).Should().NotBeSameAs(snapshot);
    }

    [Fact]
    public async Task Subject_resolution_not_supported_fails_closed()
    {
        using var h = new Harness();
        var delegated = new ExecutionIdentity(Anna, Ben);
        using var frame = h.Frames.Begin(delegated);

        var failure = (await h.Authorizer.For<UpdateInvoices>().EnsureGrantedAsync(default)).Left();

        failure.Should().BeOfType<AccessResolutionException>().Which.Failure.Should().Be(AccessResolutionFailure.SubjectResolutionNotSupported);
        h.Provider.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Usage_is_recorded_through_the_seam()
    {
        var recorded = new List<PermissionId>();
        using var h = new Harness(b => b.Services.AddScoped<IAuthorizationExecutionStateProvider>(
            sp => new RecordingProvider(sp.GetRequiredService<AuthorizationFrameStack>(), recorded)));
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        using var frame = h.Frames.Begin(Identity(Anna));

        (await h.Authorizer.For<UpdateInvoices>().EnsureAsync(new Invoice(CompanyA, 1), default)).Right();

        recorded.Should().NotBeEmpty().And.OnlyContain(p => p == Id<UpdateInvoices>());
    }

    private sealed class RecordingProvider(AuthorizationFrameStack stack, List<PermissionId> sink) : IAuthorizationExecutionStateProvider
    {
        public IAuthorizationExecutionState Current => new Recording(stack.Current!, sink);
    }

    private sealed class Recording(IAuthorizationExecutionState inner, List<PermissionId> sink) : IAuthorizationExecutionState
    {
        public Option<ExecutionIdentity> Identity => inner.Identity;

        public AccessSnapshotMemo Memo => inner.Memo;

        public void RecordAccessUse(PermissionId permission) => sink.Add(permission);
    }
}
