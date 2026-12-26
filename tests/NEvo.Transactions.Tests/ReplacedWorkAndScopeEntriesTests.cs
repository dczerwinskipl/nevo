namespace NEvo.Transactions.Tests;

/// <summary>A14 (audit.md §8.1, §8.2): the replaced-work matrix and the typed per-scope entries.</summary>
public sealed class ReplacedWorkAndScopeEntriesTests
{
    private sealed class Entry(string name) : IExecutionScopeEntry
    {
        public string Name { get; } = name;
        public volatile bool Open = true;
        public bool IsOpen => Open;
    }

    [Fact]
    public async Task ReplacedAttemptWork_IsDiscardedOnlyWhenItRanInNoTransactionOrInTheAttemptBoundary()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IExecutionScopeAccessor>();
        var attempt = 0;
        var seen = new List<(int Attempt, string Name, IExecutionScope Scope, Guid? Tx)>();

        var result = await scope.ServiceProvider.Executor().ExecuteAsync<IServiceProvider, Unit>(
            new TransactionPolicy(RetryMode: TransactionRetryMode.Enabled),
            async (s, token) =>
            {
                attempt++;
                var current = accessor.Current!;
                seen.Add((attempt, "joined", current, s.Transaction()!.TransactionId));
                var independent = Guid.Empty;
                (await s.Executor().ExecuteAsync<IServiceProvider, Unit>(TransactionPolicy.RequiresNew, (c, _) =>
                {
                    independent = c.Transaction()!.TransactionId;
                    seen.Add((attempt, "independent", accessor.Current!, independent));
                    return Task.FromResult(WorkExtensions.Ok);
                }, token)).Should().BeRight();
                (await s.Executor().ExecuteAsync<IServiceProvider, Unit>(TransactionPolicy.Suppress, (c, _) =>
                {
                    seen.Add((attempt, "suppressed", accessor.Current!, null));
                    return Task.FromResult(WorkExtensions.Ok);
                }, token)).Should().BeRight();
                if (attempt == 1)
                    return new TimeoutException("transient");
                return WorkExtensions.Ok;
            });

        result.Should().BeRight();
        var tree = harness.Observer.Operations.Should().ContainSingle().Subject.Tree;

        var attempts = tree.Scopes.Where(o => o.Scope.Kind == ExecutionScopeKind.Attempt && o.Scope.Parent == o.Scope.Root).ToArray();
        attempts.Select(a => a.IsReplacedAttempt).Should().Equal(true, false);
        attempts[0].IsSuperseded.Should().BeTrue();
        attempts[1].IsSuperseded.Should().BeFalse();
        tree.Scopes.Where(o => o.Scope.Parent is not null && !ReferenceEquals(o.Scope.Parent, o.Scope.Root) && o.Scope.Kind == ExecutionScopeKind.Operation)
            .Should().OnlyContain(o => !o.IsReplacedAttempt, "IsReplacedAttempt is the node itself, not inherited");

        var first = seen.Where(x => x.Attempt == 1).ToDictionary(x => x.Name);
        var second = seen.Where(x => x.Attempt == 2).ToDictionary(x => x.Name);

        // Attempt 1: the work in the attempt's boundary transaction and the work in no transaction are replaced; the
        // independently finalized RequiresNew transaction is never replaced work.
        tree.IsReplacedWork(first["joined"].Scope, first["joined"].Tx).Should().BeTrue();
        tree.IsReplacedWork(first["suppressed"].Scope, null).Should().BeTrue();
        tree.IsReplacedWork(first["independent"].Scope, first["independent"].Tx).Should().BeFalse();

        // Attempt 2 is final: nothing in it is replaced.
        tree.IsReplacedWork(second["joined"].Scope, second["joined"].Tx).Should().BeFalse();
        tree.IsReplacedWork(second["suppressed"].Scope, null).Should().BeFalse();
        tree.IsReplacedWork(second["independent"].Scope, second["independent"].Tx).Should().BeFalse();

        // A scope outside any replaced attempt: the root itself.
        tree.IsReplacedWork(tree.Scopes[0].Scope, null).Should().BeFalse();
    }

    [Fact]
    public async Task EntriesAreVisibleInnermostFirstNewestFirst_AndInnermostFindsOnlyOpenEntries()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IExecutionScopeAccessor>();
        ExecutionScopeEntries<Entry>.Attach(accessor, new Entry("none")).Should().BeFalse("no execution scope is current");

        Entry outerOld = new("outer-old"), outerNew = new("outer-new"), inner = new("inner");
        IExecutionScope? outerScope = null, innerScope = null;

        (await scope.ServiceProvider.Executor().ExecuteAsync<IServiceProvider, Unit>(TransactionPolicy.Required, async (s, token) =>
        {
            outerScope = accessor.Current;
            ExecutionScopeEntries<Entry>.Attach(accessor, outerOld).Should().BeTrue();
            ExecutionScopeEntries<Entry>.Attach(accessor, outerNew).Should().BeTrue();
            return await s.Executor().ExecuteAsync<IServiceProvider, Unit>(TransactionPolicy.Required, (_, _) =>
            {
                innerScope = accessor.Current;
                ExecutionScopeEntries<Entry>.Attach(accessor, inner);
                ExecutionScopeEntries<Entry>.Visible(accessor).Should().Equal(inner, outerNew, outerOld);
                ExecutionScopeEntries<Entry>.Innermost(accessor).Should().BeSameAs(inner);
                inner.Open = false;
                ExecutionScopeEntries<Entry>.Innermost(accessor).Should().BeSameAs(outerNew);
                outerNew.Open = false;
                ExecutionScopeEntries<Entry>.Innermost(accessor, e => e.Name == "outer-old").Should().BeSameAs(outerOld);
                ExecutionScopeEntries<Entry>.Innermost(accessor, e => e.Name == "outer-new").Should().BeNull();
                return Task.FromResult(WorkExtensions.Ok);
            }, token);
        })).Should().BeRight();

        ExecutionScopeEntries<Entry>.In(outerScope!).Should().Equal(outerOld, outerNew);
        ExecutionScopeEntries<Entry>.In(innerScope!).Should().Equal(inner);
        ExecutionScopeEntries<Entry>.Visible(accessor).Should().BeEmpty();
    }

    [Fact]
    public async Task ParallelFlowsOfOneScopeAttachConcurrently_AndEachFindsItsOwnInnermostOpenEntry()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IExecutionScopeAccessor>();
        const int Flows = 32;

        IExecutionScope? shared = null;
        (await scope.ServiceProvider.Executor().ExecuteAsync<IServiceProvider, Unit>(TransactionPolicy.Required, async (s, token) =>
        {
            shared = accessor.Current;
            await Task.WhenAll(Enumerable.Range(0, Flows).Select(i => Task.Run(() =>
            {
                var entry = new Entry($"flow-{i}");
                ExecutionScopeEntries<Entry>.Attach(accessor, entry).Should().BeTrue();
                ExecutionScopeEntries<Entry>.Visible(accessor).Should().Contain(entry);
                ExecutionScopeEntries<Entry>.Innermost(accessor, e => e == entry).Should().BeSameAs(entry);
            }, token)));
            return WorkExtensions.Ok;
        })).Should().BeRight();

        ExecutionScopeEntries<Entry>.In(shared!).Select(e => e.Name).Should().BeEquivalentTo(Enumerable.Range(0, Flows).Select(i => $"flow-{i}"));
    }
}
