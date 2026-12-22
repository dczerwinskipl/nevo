namespace NEvo.Transactions.Tests;

/// <summary>F3 (ownership and strict AbortOnly on both paths) and F4 (composition in both directions).</summary>
public sealed class OwnershipAndCompositionTests
{
    public static TheoryData<bool> BothPaths() => new() { false, true };

    // ---- F3 ------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(BothPaths))]
    public async Task JoinedLeft_MarksRollbackOnly_AndTheOwnersRightBecomesAborted(bool messaging)
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();

        var result = await Owner(scope.ServiceProvider, messaging, async (services, token) =>
        {
            services.Write("owner");
            await Participant(services, messaging, (_, _) => Task.FromResult<Outcome>(new InvalidOperationException("joined failed")), token);
            return WorkExtensions.Ok;
        });

        var aborted = result.Should().BeLeft().Which.Should().BeOfType<TransactionAbortedException>().Subject;
        aborted.InnerException.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("joined failed");
        harness.Notes().Should().BeEmpty();
        harness.Observer.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Theory]
    [MemberData(nameof(BothPaths))]
    public async Task JoinedRight_AfterASiblingMarkedRollbackOnly_DoesNotCommit(bool messaging)
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();

        var result = await Owner(scope.ServiceProvider, messaging, async (services, token) =>
        {
            await Participant(services, messaging, (_, _) => Task.FromResult<Outcome>(new InvalidOperationException("sibling")), token);
            var second = await Participant(services, messaging, (s, _) =>
            {
                s.Write("second");
                return Task.FromResult(WorkExtensions.Ok);
            }, token);
            second.Should().BeRight();
            return WorkExtensions.Ok;
        });

        result.Should().BeLeft().Which.Should().BeOfType<TransactionAbortedException>();
        harness.Notes().Should().BeEmpty();
        harness.Observer.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Theory]
    [MemberData(nameof(BothPaths))]
    public async Task OnlyTheOwnerCommits_JoinedWorkSharesItsTransaction(bool messaging)
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        Guid? joined = null;

        var result = await Owner(scope.ServiceProvider, messaging, async (services, token) =>
        {
            services.Write("owner");
            (await Participant(services, messaging, (s, _) =>
            {
                joined = s.Transaction()!.TransactionId;
                s.Write("joined");
                return Task.FromResult(WorkExtensions.Ok);
            }, token)).Should().BeRight();
            return WorkExtensions.Ok;
        });

        result.Should().BeRight();
        harness.Notes().Should().Equal("owner", "joined");
        var transaction = harness.Observer.Transactions.Should().ContainSingle().Subject;
        transaction.State.Should().Be(TransactionCompletionState.Committed);
        transaction.TransactionId.Should().Be(joined!.Value);
    }

    // ---- F4 ------------------------------------------------------------------------------------------

    [Fact]
    public async Task DirectInsideAHandler_JoinsTheMessageTransaction_AndOnlyTheMessageCommits()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        Guid? handlerTransaction = null;
        Guid? directTransaction = null;

        var result = await scope.ServiceProvider.Dispatch(new DefaultProbe(async (services, token) =>
        {
            handlerTransaction = services.Transaction()!.TransactionId;
            services.Write("handler");
            return await services.Executor().ExecuteAsync(_ =>
            {
                directTransaction = services.Transaction()!.TransactionId;
                services.Write("direct");
                return Task.FromResult(WorkExtensions.Ok);
            }, token);
        }));

        result.Should().BeRight();
        directTransaction.Should().Be(handlerTransaction!.Value);
        harness.Notes().Should().Equal("handler", "direct");
        var committed = harness.Observer.Transactions.Should().ContainSingle().Subject;
        committed.State.Should().Be(TransactionCompletionState.Committed);
        committed.Scope.Name.Should().Be(nameof(DefaultProbe));
    }

    [Fact]
    public async Task CommandInsideDirectExecution_JoinsItsTransaction_AndOnlyTheDirectOwnerCommits()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        var services = scope.ServiceProvider;
        Guid? directTransaction = null;
        Guid? commandTransaction = null;

        var result = await services.Executor().ExecuteAsync(async token =>
        {
            directTransaction = services.Transaction()!.TransactionId;
            services.Write("direct");
            return await services.Dispatch(new DefaultProbe((s, _) =>
            {
                commandTransaction = s.Transaction()!.TransactionId;
                s.Write("command");
                return Task.FromResult(WorkExtensions.Ok);
            }), token);
        });

        result.Should().BeRight();
        commandTransaction.Should().Be(directTransaction!.Value);
        harness.Notes().Should().Equal("direct", "command");
        var committed = harness.Observer.Transactions.Should().ContainSingle().Subject;
        committed.State.Should().Be(TransactionCompletionState.Committed);
        committed.Scope.Name.Should().Be(nameof(ITransactionalExecutor));
    }

    [Fact]
    public async Task CommandReturningLeft_InsideDirectExecution_AbortsTheOwnersRight_AndNothingIsCommitted()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        var services = scope.ServiceProvider;

        var result = await services.Executor().ExecuteAsync(async token =>
        {
            services.Write("direct");
            var inner = await services.Dispatch(new DefaultProbe((s, _) =>
            {
                s.Write("command");
                return Task.FromResult<Outcome>(new InvalidOperationException("handler failed"));
            }), token);
            inner.Should().BeLeft();
            return WorkExtensions.Ok;
        });

        result.Should().BeLeft().Which.Should().BeOfType<TransactionAbortedException>();
        harness.Notes().Should().BeEmpty();
        harness.Observer.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.RolledBack);
    }

    // ---- helpers -------------------------------------------------------------------------------------

    private static Task<Outcome> Owner(IServiceProvider services, bool messaging, Work body)
        => messaging
            ? services.Dispatch(new RequiredProbe(body))
            : services.Executor().ExecuteAsync<IServiceProvider, Unit>((s, token) => body(s, token));

    private static Task<Outcome> Participant(IServiceProvider services, bool messaging, Work body, CancellationToken token)
        => messaging
            ? services.Dispatch(new DefaultProbe(body), token)
            : services.Executor().ExecuteAsync(t => body(services, t), token);
}
