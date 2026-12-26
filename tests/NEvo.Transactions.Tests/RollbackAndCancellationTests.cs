using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace NEvo.Transactions.Tests;

/// <summary>F5: rollback and cancellation on both paths.</summary>
public sealed class RollbackAndCancellationTests
{
    public static TheoryData<bool> BothPaths() => new() { false, true };

    [Theory]
    [MemberData(nameof(BothPaths))]
    public async Task AFaultBeforeCommit_RollsBack(bool messaging)
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();

        var result = await Run(scope.ServiceProvider, messaging, (services, _) =>
        {
            services.Write("lost");
            throw new InvalidOperationException("fault");
        }, CancellationToken.None);

        result.Should().BeLeft().Which.Message.Should().Be("fault");
        harness.Notes().Should().BeEmpty();
        harness.Observer.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Theory]
    [MemberData(nameof(BothPaths))]
    public async Task CancellationBeforeCommit_RollsBack(bool messaging)
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        using var cancellation = new CancellationTokenSource();

        var result = await Run(scope.ServiceProvider, messaging, (services, _) =>
        {
            services.Write("lost");
            cancellation.Cancel();
            return Task.FromResult(WorkExtensions.Ok);
        }, cancellation.Token);

        result.Should().BeLeft().Which.Should().BeAssignableTo<OperationCanceledException>();
        harness.Notes().Should().BeEmpty();
        harness.Observer.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Theory]
    [MemberData(nameof(BothPaths))]
    public async Task AFaultDuringCommit_IsCommitOutcomeUncertain(bool messaging)
    {
        await using var harness = new Harness();
        await using var scope = harness.Start(interceptor: new FailingCommit()).CreateAsyncScope();

        var result = await Run(scope.ServiceProvider, messaging, (services, _) =>
        {
            services.Write("unknown");
            return Task.FromResult(WorkExtensions.Ok);
        }, CancellationToken.None);

        result.Should().BeLeft().Which.Should().BeOfType<TransactionCommitOutcomeUncertainException>();
        harness.Observer.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.CommitOutcomeUncertain);
    }

    private static Task<Outcome> Run(IServiceProvider services, bool messaging, Work body, CancellationToken token)
        => messaging
            ? services.Dispatch(new DefaultProbe(body), token)
            : services.Executor().ExecuteAsync(t => body(services, t), token);

    private sealed class FailingCommit : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
            => throw new TimeoutException("commit lost");
    }
}
