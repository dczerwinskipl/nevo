namespace NEvo.Transactions.Tests;

/// <summary>F8: lifecycle observation on both paths.</summary>
public sealed class LifecycleObserverTests
{
    public static TheoryData<bool> BothPaths() => new() { false, true };

    [Theory]
    [MemberData(nameof(BothPaths))]
    public async Task RetriedUnit_ReportsEveryTransactionAndAttempt_AndExactlyOneRootAfterward(bool messaging)
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        var services = scope.ServiceProvider;
        var attempt = 0;
        Guid? child = null;

        Work work = async (s, token) =>
        {
            if (++attempt == 1)
            {
                // A RequiresNew child inside attempt 1 commits on its own.
                (await s.Executor().ExecuteAsync<IServiceProvider, Unit>(TransactionPolicy.RequiresNew, (c, _) =>
                {
                    child = c.Transaction()!.TransactionId;
                    c.Write("child");
                    return Task.FromResult(WorkExtensions.Ok);
                }, token)).Should().BeRight();
                return new TimeoutException("transient");
            }

            s.Write("attempt 2");
            return WorkExtensions.Ok;
        };

        var result = messaging
            ? await services.Dispatch(new RequiredRetryProbe(work))
            : await services.Executor().ExecuteAsync<IServiceProvider, Unit>(
                new TransactionPolicy(RetryMode: TransactionRetryMode.Enabled), (s, t) => work(s, t));

        result.Should().BeRight();
        harness.Notes().Should().Equal("child", "attempt 2");
        var observer = harness.Observer;

        observer.Transactions.Select(t => t.State).Should().Equal(
            TransactionCompletionState.Committed, TransactionCompletionState.RolledBack, TransactionCompletionState.Committed);
        observer.Transactions[0].TransactionId.Should().Be(child!.Value);

        // The root's own attempts (the RequiresNew child has a single attempt of its own, which never retries).
        var retried = observer.Attempts.Where(a => ReferenceEquals(a.Attempt.Parent, a.Attempt.Root)).ToArray();
        retried.Select(a => (a.Attempt.AttemptNumber, a.WillRetry, a.BoundaryTransactionState)).Should().Equal(
            (1, true, (TransactionCompletionState?)TransactionCompletionState.RolledBack),
            (2, false, (TransactionCompletionState?)TransactionCompletionState.Committed));
        observer.Attempts.Except(retried).Should().ContainSingle().Which.WillRetry.Should().BeFalse();

        var operation = observer.Operations.Should().ContainSingle().Subject;
        observer.Events.Last().Should().BeSameAs(operation);
        operation.Result.Should().BeRight();

        var tree = operation.Tree.Scopes;
        tree[0].Scope.Should().BeSameAs(operation.Root);
        var firstAttempt = tree.Single(o => o.Scope.Kind == ExecutionScopeKind.Attempt && o.Scope.Parent == operation.Root && o.Scope.AttemptNumber == 1);
        var secondAttempt = tree.Single(o => o.Scope.Kind == ExecutionScopeKind.Attempt && o.Scope.Parent == operation.Root && o.Scope.AttemptNumber == 2);
        firstAttempt.IsSuperseded.Should().BeTrue();
        firstAttempt.TransactionState.Should().Be(TransactionCompletionState.RolledBack);
        secondAttempt.IsSuperseded.Should().BeFalse();
        secondAttempt.TransactionState.Should().Be(TransactionCompletionState.Committed);

        // Everything beneath attempt 1 is superseded, the RequiresNew child reports its own committed state.
        var beneathFirst = tree.Where(o => IsBeneath(o.Scope, firstAttempt.Scope)).ToArray();
        beneathFirst.Should().NotBeEmpty().And.OnlyContain(o => o.IsSuperseded);
        beneathFirst.Should().Contain(o => o.TransactionId == child && o.TransactionState == TransactionCompletionState.Committed);
        tree.Where(o => IsBeneath(o.Scope, secondAttempt.Scope)).Should().NotContain(o => o.IsSuperseded);
    }

    [Fact]
    public async Task DirectRoot_ReportsOneOperation_AndANestedCallProducesNoRootEvent()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        var services = scope.ServiceProvider;

        var result = await services.Executor().ExecuteAsync(token =>
            services.Executor().ExecuteAsync(_ => Task.FromResult(WorkExtensions.Ok), token));

        result.Should().BeRight();
        var operation = harness.Observer.Operations.Should().ContainSingle().Subject;
        operation.Root.Parent.Should().BeNull();
        operation.Tree.Scopes.Should().HaveCount(3);   // root Operation, its Attempt, the nested (joined) Operation
        harness.Observer.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.Committed);
        harness.Observer.Attempts.Should().ContainSingle().Which.WillRetry.Should().BeFalse();
    }

    [Fact]
    public async Task ParallelEvent_ReportsExactlyOneRoot_AfterEveryHandlerTransaction()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start(messaging: o => o.DefaultParallelEventHandlerPropagation = TransactionPropagation.RequiresNew).CreateAsyncScope();
        var services = scope.ServiceProvider;
        Work write(string text) => (s, _) =>
        {
            s.Write(text);
            return Task.FromResult(WorkExtensions.Ok);
        };

        var result = await services.GetRequiredService<NEvo.Messaging.Events.IEventPublisher>()
            .PublishAsync(new Fanned(write("first"), write("second")), CancellationToken.None);

        result.Should().BeRight();
        harness.Notes().Should().BeEquivalentTo("first", "second");
        harness.Observer.Transactions.Should().HaveCount(2).And.OnlyContain(t => t.State == TransactionCompletionState.Committed);
        harness.Observer.Operations.Should().ContainSingle();
        harness.Observer.Events.Last().Should().BeOfType<OperationCompleted>();
    }

    [Fact]
    public async Task ParallelRequiresNewHandlers_EachReportOneAttempt_UnderOneRoot()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start(messaging: o => o.DefaultParallelEventHandlerPropagation = TransactionPropagation.RequiresNew).CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<NEvo.Messaging.Events.IEventPublisher>()
            .PublishAsync(new Fanned(Write("first"), Write("second")), CancellationToken.None);

        result.Should().BeRight();
        AssertHandlerAttempts(harness.Observer, nameof(FannedFirst), nameof(FannedSecond));
    }

    [Fact]
    public async Task SequentialIsolatedHandlers_EachReportOneAttempt_UnderOneRoot()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<NEvo.Messaging.Events.IEventPublisher>()
            .PublishAsync(new Sequenced(Write("first"), Write("second")), CancellationToken.None);

        result.Should().BeRight();
        harness.Notes().Should().Equal("first", "second");
        AssertHandlerAttempts(harness.Observer, nameof(SequencedFirst), nameof(SequencedSecond));
    }

    private static Work Write(string text) => (s, _) =>
    {
        s.Write(text);
        return Task.FromResult(WorkExtensions.Ok);
    };

    /// <summary>
    /// Every handler that owns a transaction reports exactly one Attempt (number 1, its transaction's final state, no retry),
    /// and all of them belong to the single reported root.
    /// </summary>
    private static void AssertHandlerAttempts(RecordingObserver observer, params string[] handlers)
    {
        var operation = observer.Operations.Should().ContainSingle().Subject;
        observer.Events.Last().Should().BeSameAs(operation);

        foreach (var handler in handlers)
        {
            var attempt = observer.Attempts.Should().ContainSingle(a => a.Attempt.Name == handler).Subject;
            attempt.Attempt.Kind.Should().Be(ExecutionScopeKind.Attempt);
            attempt.Attempt.AttemptNumber.Should().Be(1);
            attempt.WillRetry.Should().BeFalse();
            attempt.Result.Should().BeRight();
            attempt.BoundaryTransactionState.Should().Be(TransactionCompletionState.Committed);
            attempt.Attempt.Root.Should().BeSameAs(operation.Root);

            var transaction = observer.Transactions.Should().ContainSingle(t => ReferenceEquals(t.Scope, attempt.Attempt)).Subject;
            transaction.State.Should().Be(TransactionCompletionState.Committed);
            operation.Tree.Scopes.Should().ContainSingle(o => ReferenceEquals(o.Scope, attempt.Attempt))
                .Which.TransactionState.Should().Be(TransactionCompletionState.Committed);
        }
    }

    [Fact]
    public async Task AThrowingObserver_ChangesNothing()
    {
        await using var harness = new Harness();
        harness.Services.AddSingleton<IExecutionLifecycleObserver, ThrowingObserver>();
        await using var scope = harness.Start().CreateAsyncScope();
        var services = scope.ServiceProvider;

        var direct = await services.Executor().ExecuteAsync(_ =>
        {
            services.Write("direct");
            return Task.FromResult(WorkExtensions.Ok);
        });
        var message = await services.Dispatch(new DefaultProbe((s, _) =>
        {
            s.Write("message");
            return Task.FromResult(WorkExtensions.Ok);
        }));

        direct.Should().BeRight();
        message.Should().BeRight();
        harness.Notes().Should().Equal("direct", "message");
        harness.Observer.Operations.Should().HaveCount(2);
    }

    private static bool IsBeneath(IExecutionScope scope, IExecutionScope ancestor)
    {
        for (var parent = scope.Parent; parent is not null; parent = parent.Parent)
        {
            if (ReferenceEquals(parent, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class ThrowingObserver : IExecutionLifecycleObserver
    {
        public ValueTask OnTransactionCompletedAsync(TransactionCompleted completed, CancellationToken cancellationToken) => throw new InvalidOperationException("observer");
        public ValueTask OnAttemptCompletedAsync(AttemptCompleted completed, CancellationToken cancellationToken) => throw new InvalidOperationException("observer");
        public ValueTask OnOperationCompletedAsync(OperationCompleted completed, CancellationToken cancellationToken) => throw new InvalidOperationException("observer");
    }
}
