namespace NEvo.Transactions.Tests;

/// <summary>
/// F2: direct <see cref="ITransactionalExecutor"/> and Messaging make the same decision for each propagation × an active
/// transaction or none × retry disabled or enabled: the same open, join, isolate or run-without decision, the same attempts
/// and the same holder visibility (an isolated scope sees no parent).
/// </summary>
public sealed class EquivalenceMatrixTests
{
    public static TheoryData<TransactionPropagation, bool, bool> Matrix()
    {
        var data = new TheoryData<TransactionPropagation, bool, bool>();
        foreach (var propagation in Enum.GetValues<TransactionPropagation>())
        foreach (var active in new[] { false, true })
        foreach (var retry in new[] { false, true })
        {
            data.Add(propagation, active, retry);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task DirectAndMessaging_MakeTheSameDecision(TransactionPropagation propagation, bool active, bool retry)
    {
        var direct = await RunAsync(propagation, active, retry, messaging: false);
        var message = await RunAsync(propagation, active, retry, messaging: true);

        message.Should().BeEquivalentTo(direct, o => o.WithStrictOrdering());
        direct.Should().BeEquivalentTo(Expected(propagation, active, retry), o => o.WithStrictOrdering());
    }

    private static Trace Expected(TransactionPropagation propagation, bool active, bool retry)
    {
        var joins = active && propagation is TransactionPropagation.Required or TransactionPropagation.Supports;
        var opens = !joins && propagation is TransactionPropagation.Required or TransactionPropagation.RequiresNew;
        var isolates = active && propagation is TransactionPropagation.RequiresNew or TransactionPropagation.Suppress;

        if (joins)
        {
            // A joined Left marks the owner's transaction rollback-only: the owner's Right becomes TransactionAbortedException.
            return new Trace(["caller/outer"], nameof(TimeoutException), nameof(TransactionAbortedException));
        }

        if (opens && retry)
        {
            // Every attempt runs in a fresh scope with its own transaction; the transient failure of attempt 1 is retried.
            return new Trace(["fresh/new", "fresh/new"], null, active ? "Right" : null);
        }

        var invocation = (isolates ? "fresh" : "caller") + "/" + (opens ? "new" : "none");
        return new Trace([invocation], nameof(TimeoutException), active ? "Right" : null);
    }

    private static async Task<Trace> RunAsync(TransactionPropagation propagation, bool active, bool retry, bool messaging)
    {
        await using var harness = new Harness();
        var root = harness.Start(observe: false);
        await using var scope = root.CreateAsyncScope();
        var caller = scope.ServiceProvider.Marker();
        Guid? outer = null;
        var invocations = new List<string>();
        var failed = false;

        Work work = (services, _) =>
        {
            var transaction = services.Transaction()?.TransactionId;
            invocations.Add((services.Marker() == caller ? "caller" : "fresh") + "/"
                            + (transaction is null ? "none" : transaction == outer ? "outer" : "new"));
            if (!failed)
            {
                failed = true;
                return Task.FromResult<Outcome>(new TimeoutException("transient"));
            }

            return Task.FromResult(WorkExtensions.Ok);
        };

        Task<Outcome> Inner(CancellationToken token) => messaging
            ? scope.ServiceProvider.Dispatch(Probes.For(propagation, retry, work), token)
            : scope.ServiceProvider.Executor().ExecuteAsync<IServiceProvider, Unit>(
                new TransactionPolicy(propagation, RetryMode: retry ? TransactionRetryMode.Enabled : TransactionRetryMode.Disabled),
                (services, token2) => work(services, token2), token);

        Outcome inner = Unit.Default;
        string? owner = null;
        if (active)
        {
            var result = await scope.ServiceProvider.Executor().ExecuteAsync(async token =>
            {
                outer = scope.ServiceProvider.Transaction()!.TransactionId;
                inner = await Inner(token);
                return WorkExtensions.Ok;   // the owner tolerates the inner outcome
            });
            owner = result.Match(Right: _ => "Right", Left: e => e.GetType().Name);
        }
        else
        {
            inner = await Inner(CancellationToken.None);
        }

        return new Trace(invocations, inner.MatchUnsafe(Right: _ => (string?)null, Left: e => e.GetType().Name), owner);
    }

    private sealed record Trace(IReadOnlyList<string> Invocations, string? InnerError, string? Owner);
}
