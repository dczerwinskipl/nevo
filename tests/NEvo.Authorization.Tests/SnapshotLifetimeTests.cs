using FluentAssertions;
using LanguageExt;
using Xunit;
using static NEvo.Authorization.Tests.Harness;
using static NEvo.Authorization.Tests.TestData;

namespace NEvo.Authorization.Tests;

public class SnapshotLifetimeTests
{
    private static readonly TimeSpan Max = TimeSpan.FromMinutes(5);

    [Fact]
    public async Task Frame_creation_never_calls_the_provider_and_first_need_resolves_once()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];

        using (h.Frames.Begin(Identity(Anna)))
        {
            h.Provider.Calls.Should().Be(0);
            var access = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();
            h.Provider.Calls.Should().Be(1);
            (await access.IsGrantedAsync(default)).Right().Should().BeTrue();
            (await access.IsGrantedAsync(default)).Right().Should().BeTrue();
            h.Provider.Calls.Should().Be(1);
        }
    }

    [Fact]
    public async Task Expired_snapshot_is_refreshed_and_evaluated_with_new_grants()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();
        var invoice = new Invoice(CompanyA, 1);

        h.Time.Advance(Max + TimeSpan.FromSeconds(1));
        h.Provider.Grants = _ => [];

        (await access.EnsureAsync(invoice, default)).Left().Should().BeOfType<PermissionDeniedException>();
        h.Provider.Calls.Should().Be(2);
    }

    [Fact]
    public async Task Failed_refresh_fails_closed_and_never_uses_expired_grants()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();
        var invoice = new Invoice(CompanyA, 1);
        (await access.EnsureAsync(invoice, default)).Right();

        h.Time.Advance(Max + TimeSpan.FromSeconds(1));
        h.Provider.Down = true;

        (await access.EnsureAsync(invoice, default)).Left().Should().BeOfType<AccessResolutionException>();
        (await access.IsAllowedAsync(invoice, default)).Left().Should().BeOfType<AccessResolutionException>();
        (await access.IsGrantedAsync(default)).Left().Should().BeOfType<AccessResolutionException>();

        // Failures are not memoized: recovery works on the next operation.
        h.Provider.Down = false;
        (await access.EnsureAsync(invoice, default)).Right();
    }

    [Fact]
    public async Task Provider_exception_becomes_an_access_resolution_exception()
    {
        using var h = new Harness();
        h.Provider.Throws = true;
        using var frame = h.Frames.Begin(Identity(Anna));

        var failure = (await h.Authorizer.For<UpdateInvoices>().EnsureGrantedAsync(default)).Left();

        failure.Should().BeOfType<AccessResolutionException>().Which.Failure.Should().Be(AccessResolutionFailure.ProviderUnavailable);
    }

    [Fact]
    public async Task Cancellation_is_returned_as_left_and_not_memoized()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        var gate = new TaskCompletionSource();
        h.Provider.Gate = gate.Task;
        using var frame = h.Frames.Begin(Identity(Anna));
        using var cts = new CancellationTokenSource();

        var pending = h.Authorizer.For<UpdateInvoices>().EnsureGrantedAsync(cts.Token);
        await Task.Delay(50);
        await cts.CancelAsync();
        (await pending).Left().Should().BeAssignableTo<OperationCanceledException>();

        h.Provider.Gate = null;
        (await h.Authorizer.For<UpdateInvoices>().EnsureGrantedAsync(default)).Right();
    }

    [Fact]
    public async Task Throwing_cancellation_callback_keeps_the_cancellation_result_and_later_retry_succeeds()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        h.Provider.Gate = new TaskCompletionSource().Task;
        h.Provider.OnCancel = () => throw new InvalidOperationException("callback");
        using var frame = h.Frames.Begin(Identity(Anna));
        using var cts = new CancellationTokenSource();

        var pending = h.Authorizer.For<UpdateInvoices>().EnsureGrantedAsync(cts.Token);
        await Task.Delay(50);
        await cts.CancelAsync();
        (await pending).Left().Should().BeAssignableTo<OperationCanceledException>();

        h.Provider.Gate = null;
        h.Provider.OnCancel = null;
        (await h.Authorizer.For<UpdateInvoices>().EnsureGrantedAsync(default)).Right();
    }

    [Fact]
    public async Task Abandoned_flight_completing_during_a_retry_never_publishes()
    {
        using var h = new Harness();
        var release = new TaskCompletionSource();
        h.Provider.IgnoreCancellation = true;
        h.Provider.Gate = release.Task;
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyB)];
        using var frame = h.Frames.Begin(Identity(Anna));
        using var cts = new CancellationTokenSource();

        var abandoned = h.Authorizer.For<UpdateInvoices>().EnsureGrantedAsync(cts.Token);
        await Task.Delay(50);
        await cts.CancelAsync();
        (await abandoned).Left().Should().BeAssignableTo<OperationCanceledException>();

        // Retry resolves its own flight with company B.
        h.Provider.Gate = null;
        var access = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();

        // The abandoned flight now completes with different grants and must not overwrite the snapshot.
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        release.SetResult();
        await Task.Delay(100);

        (await access.EnsureAsync(new Invoice(CompanyB, 1), default)).Right();
        h.Provider.Calls.Should().Be(2);
    }

    [Fact]
    public async Task Already_cancelled_token_does_not_call_the_provider()
    {
        using var h = new Harness();
        using var frame = h.Frames.Begin(Identity(Anna));

        var result = await h.Authorizer.For<UpdateInvoices>().EnsureGrantedAsync(new CancellationToken(true));

        result.Left().Should().BeAssignableTo<OperationCanceledException>();
        h.Provider.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Concurrent_callers_share_one_resolution()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        var gate = new TaskCompletionSource();
        h.Provider.Gate = gate.Task;
        using var frame = h.Frames.Begin(Identity(Anna));
        var request = h.Authorizer.For<UpdateInvoices>();

        var calls = Enumerable.Range(0, 8).Select(_ => request.EnsureGrantedAsync(default)).ToList();
        await Task.Delay(50);
        gate.SetResult();
        var results = await Task.WhenAll(calls);

        results.Should().OnlyContain(r => r.IsRight);
        h.Provider.Calls.Should().Be(1);
    }

    [Fact]
    public async Task One_waiter_cancelling_does_not_cancel_the_shared_resolution()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        var gate = new TaskCompletionSource();
        h.Provider.Gate = gate.Task;
        using var frame = h.Frames.Begin(Identity(Anna));
        var request = h.Authorizer.For<UpdateInvoices>();
        using var cts = new CancellationTokenSource();

        var cancelled = request.EnsureGrantedAsync(cts.Token);
        var kept = request.EnsureGrantedAsync(default);
        await Task.Delay(50);
        await cts.CancelAsync();
        (await cancelled).Left().Should().BeAssignableTo<OperationCanceledException>();
        gate.SetResult();

        (await kept).Right();
        h.Provider.Calls.Should().Be(1);
    }

    [Fact]
    public async Task Clock_table_for_point_checks()
    {
        using var h = new Harness();
        var invoiceA = new Invoice(CompanyA, 1);
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();

        // 1: t0 granted.
        (await access.EnsureAsync(invoiceA, default)).Right();

        // 2: t0+4m59s, revoked: still within the bound.
        h.Time.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        h.Provider.Grants = _ => [];
        (await access.EnsureAsync(invoiceA, default)).Right();

        // 3: t0+5m01s, grants restored: refresh evaluates the new data.
        h.Time.Advance(TimeSpan.FromSeconds(2));
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        (await access.EnsureAsync(invoiceA, default)).Right();

        // 4: t0+10m02s revoked: refresh denies.
        h.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        h.Provider.Grants = _ => [];
        (await access.EnsureAsync(invoiceA, default)).Left().Should().BeOfType<PermissionDeniedException>();
        (await access.IsAllowedAsync(invoiceA, default)).Right().Should().BeFalse();

        // 5: t0+15m03s provider down.
        h.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        h.Provider.Down = true;
        (await access.EnsureAsync(invoiceA, default)).Left().Should().BeOfType<AccessResolutionException>();
        (await access.IsAllowedAsync(invoiceA, default)).Left().Should().BeOfType<AccessResolutionException>();

        // 6: up again with the grant restored.
        h.Time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        h.Provider.Down = false;
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        (await access.EnsureAsync(invoiceA, default)).Right();
        (await access.IsAllowedAsync(invoiceA, default)).Right().Should().BeTrue();
    }

    [Fact]
    public async Task Move_invoice_destination_check_sees_revocation_after_expiry()
    {
        using var h = new Harness();
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA, CompanyB)];
        using var frame = h.Frames.Begin(Identity(Anna));
        var access = (await h.Authorizer.For<UpdateInvoices>().GetAccessAsync(default)).Right();
        (await access.EnsureAsync(new Invoice(CompanyA, 1), default)).Right();

        h.Time.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        h.Provider.Grants = _ => [GrantFor<UpdateInvoices>(CompanyA)];
        h.Time.Advance(TimeSpan.FromSeconds(2));

        (await access.EnsureAsync(new Invoice(CompanyB, 1), default)).Left().Should().BeOfType<PermissionDeniedException>();
    }
}
