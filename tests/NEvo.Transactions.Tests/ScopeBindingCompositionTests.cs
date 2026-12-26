using NEvo.Messaging.Context;

namespace NEvo.Transactions.Tests;

/// <summary>
/// F2/F4: a message dispatched from service-resolved work that runs in a fresh DI scope (<c>RequiresNew</c>, retry attempts)
/// is bound to that scope: its handler is activated there and joins the work's transaction, never the caller's.
/// </summary>
public sealed class ScopeBindingCompositionTests
{
    private sealed record Seen(Guid? Transaction, Guid Marker);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommandCallsRequiresNew_WhichDispatchesRequired_TheNestedCommandJoinsTheRequiresNewTransaction(bool innerFails)
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        Guid? outerTransaction = null;
        Seen? inner = null;
        Seen? nested = null;
        Outcome? innerResult = null;
        Outcome? nestedResult = null;

        var result = await scope.ServiceProvider.Dispatch(new RequiredProbe(async (outer, token) =>
        {
            outerTransaction = outer.Transaction()!.TransactionId;
            innerResult = await outer.Executor().ExecuteAsync<IServiceProvider, Unit>(TransactionPolicy.RequiresNew, async (s, t) =>
            {
                inner = new Seen(s.Transaction()?.TransactionId, s.Marker());
                s.Write("inner");
                nestedResult = await s.Dispatch(new RequiredProbe((n, _) =>
                {
                    nested = new Seen(n.Transaction()?.TransactionId, n.Marker());
                    n.Write("nested");
                    return Task.FromResult(WorkExtensions.Ok);
                }), t);
                return innerFails ? new InvalidOperationException("inner rejected") : WorkExtensions.Ok;
            }, token);

            outer.Write("outer");
            return WorkExtensions.Ok;
        }));

        result.Should().BeRight();
        nestedResult.Should().NotBeNull();
        nestedResult!.Value.Should().BeRight();
        nested.Should().NotBeNull();
        nested!.Transaction.Should().NotBeNull();
        nested.Transaction.Should().Be(inner!.Transaction);
        nested.Transaction!.Value.Should().NotBe(outerTransaction!.Value);
        nested.Marker.Should().Be(inner.Marker, "the nested handler is activated in the RequiresNew scope");

        if (innerFails)
        {
            innerResult!.Value.Should().BeLeft().Which.Message.Should().Be("inner rejected");
            harness.Notes().Should().Equal("outer");
        }
        else
        {
            innerResult!.Value.Should().BeRight();
            harness.Notes().Should().Equal("inner", "nested", "outer");
        }

        var states = harness.Observer.Transactions.Select(c => (c.TransactionId, c.State)).ToArray();
        states.Should().Equal(
            (inner.Transaction!.Value, innerFails ? TransactionCompletionState.RolledBack : TransactionCompletionState.Committed),
            (outerTransaction!.Value, TransactionCompletionState.Committed));
    }

    [Fact]
    public async Task RetriedWorkUnderANonTransactionalContext_DispatchesIntoEachFreshAttempt()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        var attempts = new List<Seen>();
        var nested = new List<Seen>();

        // A Supports command without an active transaction: its message context is non-transactional.
        var result = await scope.ServiceProvider.Dispatch(new SupportsProbe(async (caller, token) =>
        {
            caller.Transaction().Should().BeNull();
            return await caller.Executor().ExecuteAsync<IServiceProvider, Unit>(
                new TransactionPolicy(RetryMode: TransactionRetryMode.Enabled), async (s, t) =>
                {
                    attempts.Add(new Seen(s.Transaction()?.TransactionId, s.Marker()));
                    var number = attempts.Count;
                    (await s.Dispatch(new RequiredProbe((n, _) =>
                    {
                        nested.Add(new Seen(n.Transaction()?.TransactionId, n.Marker()));
                        n.Write($"nested {number}");
                        return Task.FromResult(WorkExtensions.Ok);
                    }), t)).Should().BeRight();
                    return number == 1 ? new TimeoutException("transient") : WorkExtensions.Ok;
                }, token);
        }));

        result.Should().BeRight();
        attempts.Should().HaveCount(2);
        attempts.Select(a => a.Marker).Should().OnlyHaveUniqueItems().And.NotContain(scope.ServiceProvider.Marker());
        attempts.Should().OnlyContain(a => a.Transaction != null);
        nested.Should().Equal(attempts, "each nested command runs in its attempt's scope and joins its transaction");
        harness.Notes().Should().Equal("nested 2");
        harness.Observer.Transactions.Select(c => (c.TransactionId, c.State)).Should().Equal(
            (attempts[0].Transaction!.Value, TransactionCompletionState.RolledBack),
            (attempts[1].Transaction!.Value, TransactionCompletionState.Committed));
    }

    [Fact]
    public async Task FailedWorkUnderANonTransactionalContext_RollsBackWhatItDispatched()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        Guid? work = null;
        Guid? dispatched = null;

        var result = await scope.ServiceProvider.Dispatch(new SupportsProbe((caller, token) =>
            caller.Executor().ExecuteAsync<IServiceProvider, Unit>(
                new TransactionPolicy(RetryMode: TransactionRetryMode.Enabled), async (s, t) =>
                {
                    work = s.Transaction()?.TransactionId;
                    (await s.Dispatch(new RequiredProbe((n, _) =>
                    {
                        dispatched = n.Transaction()?.TransactionId;
                        n.Write("dispatched");
                        return Task.FromResult(WorkExtensions.Ok);
                    }), t)).Should().BeRight();
                    return new InvalidOperationException("rejected");
                }, token)));

        result.Should().BeLeft().Which.Message.Should().Be("rejected");
        dispatched.Should().NotBeNull();
        dispatched.Should().Be(work);
        harness.Notes().Should().BeEmpty("the dispatched command took part in the work's transaction, which rolled back");
        harness.Observer.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Fact]
    public async Task TheParentMessageContext_IsRestoredAfterTheWork()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IMessageContextAccessor>();
        IMessageContext? before = null;
        IMessageContext? during = null;
        IMessageContext? after = null;

        (await scope.ServiceProvider.Dispatch(new SupportsProbe(async (caller, token) =>
        {
            before = accessor.MessageContext;
            before!.Headers["tenant"] = "a";
            var outcome = await caller.Executor().ExecuteAsync<IServiceProvider, Unit>(
                new TransactionPolicy(RetryMode: TransactionRetryMode.Enabled), (s, _) =>
                {
                    during = accessor.MessageContext;
                    return Task.FromResult(WorkExtensions.Ok);
                }, token);
            after = accessor.MessageContext;
            return outcome;
        }))).Should().BeRight();

        during.Should().NotBeNull().And.NotBeSameAs(before);
        during!.ServiceProvider.Should().NotBeSameAs(before!.ServiceProvider);
        during.Headers.Should().Contain("tenant", "a");
        after.Should().BeSameAs(before);
    }
}
