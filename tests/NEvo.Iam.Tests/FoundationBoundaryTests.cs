using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.EntityFramework.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;
using static NEvo.Iam.Tests.TestHandlers;

namespace NEvo.Iam.Tests;

/// <summary>NEvo.Iam on the transaction foundation: one classification per root, commit ownership, interactive policy.</summary>
public sealed class FoundationBoundaryTests : IAsyncLifetime
{
    private readonly IamTestHost _host = new();
    private readonly CountingObserver _observer = new();

    public Task InitializeAsync()
    {
        _host.WithMessaging();
        _host.Services.AddSingleton<IExecutionLifecycleObserver>(_observer);
        _host.WithIam().Build();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task EveryRootIsClassifiedOnceAfterItsTransactionCompleted()
    {
        var failed = await _host.Dispatch(new Work(async s =>
        {
            s.AddRole("r1");
            s.Record("P");
            var nested = await s.Dispatch(new IsolatedWork(n =>
            {
                n.AddRole("r2");
                return Fail(new InvalidOperationException("nested"));
            }));
            nested.IsLeft.Should().BeTrue();
            return Unit.Default;
        }));

        failed.IsRight.Should().BeTrue();
        _observer.Roots.Should().Be(2, "the command root and the failure-audit root, one notification each");
        _observer.TransactionsFinalAtNotification.Should().BeTrue("classification runs after every commit or rollback");
        _host.Failures().Should().ContainSingle(f => f.Operation == "test.isolated-work").Which.Outcome.Should().Be(AuditOutcome.Failed);
        _host.Roles().Select(r => r.Id).Should().Equal("r1");
    }

    [Fact]
    public async Task ObserverFailureNeverChangesTheOperationsResult()
    {
        _observer.Throw = true;
        await using var scope = _host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, int>(
            "test.observed", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), (inner, _) =>
            {
                inner.GetRequiredService<IamDbContext>().Add(new TestRole { Id = "kept", Name = "x" });
                inner.GetRequiredService<IAuditLog>().Record(new AuditEvent("test.observed"));
                return Task.FromResult<Either<Exception, int>>(7);
            });

        result.Match(value => value, e => throw e).Should().Be(7);
        _host.Roles().Select(r => r.Id).Should().Equal("kept");
    }

    [Fact]
    public async Task CommitNotIssuedByTheEngineIsRejectedEvenOutsideAnIamOperation()
    {
        await using var scope = _host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();

        var result = await executor.ExecuteAsync<IServiceProvider, Unit>(
            new TransactionPolicy(StoreKey: IamPersistence.StoreKey),
            async (services, token) =>
            {
                var db = services.GetRequiredService<IamDbContext>();
                await db.Database.CurrentTransaction!.CommitAsync(token);
                return Unit.Default;
            });

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeAssignableTo<TransactionGuaranteeException>());
        _host.Audits().Should().BeEmpty();
    }

    [Fact]
    public async Task InteractiveOperationWithRequiresNewCommitsIndependentlyOfTheCaller()
    {
        await using var scope = _host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        var operations = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        Guid? innerTransaction = null;
        Guid? outerTransaction = null;

        var outer = await executor.ExecuteAsync<IServiceProvider, Unit>(
            new TransactionPolicy(StoreKey: IamPersistence.StoreKey),
            async (services, token) =>
            {
                outerTransaction = services.GetRequiredService<ITransactionContext>().CurrentTransaction!.TransactionId;
                var inner = await operations.ExecuteAsync<IServiceProvider, Unit>(
                    "test.interactive", TransactionPolicy.RequiresNew with { StoreKey = IamPersistence.StoreKey }, (op, _) =>
                    {
                        innerTransaction = op.GetRequiredService<ITransactionContext>().CurrentTransaction!.TransactionId;
                        op.GetRequiredService<IamDbContext>().Add(new TestRole { Id = "inner", Name = "x" });
                        op.GetRequiredService<IAuditLog>().Record(new AuditEvent("test.interactive"));
                        return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
                    }, token);
                inner.IsRight.Should().BeTrue();
                return (Either<Exception, Unit>)new InvalidOperationException("outer fails");
            });

        outer.IsLeft.Should().BeTrue();
        innerTransaction.Should().NotBeNull();
        (innerTransaction == outerTransaction).Should().BeFalse();
        _host.Roles().Select(r => r.Id).Should().Equal(["inner"], "the RequiresNew operation committed on its own");
    }

    [Fact]
    public async Task OperationOnAStoreWithoutAnAuditLogDoesNotRun()
    {
        var ran = false;
        await using var scope = _host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            "test.other-store", new TransactionPolicy(StoreKey: "business"), (_, _) =>
            {
                ran = true;
                return Ok();
            });

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeOfType<AuditConfigurationException>());
        ran.Should().BeFalse();
        _host.Audits().Should().BeEmpty("nothing was entered, so no record is written");
    }

    [Fact]
    public async Task CancelledIndependentChildUnderASuccessfulRootIsNotAFailure()
    {
        var result = await _host.Dispatch(new Work(async s =>
        {
            s.AddRole("parent");
            s.Record("P");
            var child = await s.Dispatch(new IsolatedWork(_ => Fail(new OperationCanceledException())));
            child.IsLeft.Should().BeTrue();
            return Unit.Default;
        }));

        result.IsRight.Should().BeTrue();
        _host.Roles().Select(r => r.Id).Should().Equal(["parent"]);
        _host.Failures().Should().BeEmpty("rule 5 judges the child's own rolled-back transaction, not the root's successful result");
    }

    [Fact]
    public async Task RefusedNestedCallIsAuditedAfterTheRootCompleted()
    {
        var result = await _host.Dispatch(new Work(async s =>
        {
            s.AddRole("parent");
            s.Record("P");
            await s.Db.SaveChangesAsync(s.Token); // the enclosing transaction now holds the SQLite write lock

            _host.Begins.FailNthBegin(1); // the nested RequiresNew transaction cannot be opened: the executor refuses before the work runs
            var refused = await s.Services.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
                "test.nested-refused", TransactionPolicy.RequiresNew with { StoreKey = IamPersistence.StoreKey }, (_, _) => Ok(), s.Token);
            refused.IsLeft.Should().BeTrue();
            return Unit.Default;
        }));

        result.IsRight.Should().BeTrue();
        _host.Roles().Select(r => r.Id).Should().Equal(["parent"]);
        var failure = _host.Failures().Should().ContainSingle(f => f.Operation == "test.nested-refused").Subject;
        failure.Outcome.Should().Be(AuditOutcome.Failed);
        _host.Failures().Should().HaveCount(1);
    }

    [Fact]
    public async Task FinalAttemptRefusedBeforeItsCallbackIsAuditedAfterAnEarlierAttemptRan()
    {
        var calls = 0;
        _host.Begins.FailNthBegin(2);
        await using var scope = _host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            "test.retry-refusal",
            new TransactionPolicy(StoreKey: IamPersistence.StoreKey, RetryMode: TransactionRetryMode.Enabled),
            (op, _) =>
            {
                Interlocked.Increment(ref calls);
                op.GetRequiredService<IamDbContext>().Add(new TestRole { Id = "attempt-1", Name = "x" });
                op.GetRequiredService<IAuditLog>().Record(new AuditEvent("test.retry-refusal"));
                return Fail(new TimeoutException("transient"));
            });

        result.IsLeft.Should().BeTrue();
        calls.Should().Be(1, "the second attempt failed while opening its transaction, before the callback");
        _host.Roles().Should().BeEmpty();
        var failure = _host.Failures().Should().ContainSingle().Subject;
        failure.Operation.Should().Be("test.retry-refusal");
        failure.Outcome.Should().Be(AuditOutcome.Failed);
    }

    [Fact]
    public async Task SupersededNestedRefusalIsNotRebuiltFromTheCallersFinalAttemptError()
    {
        await using var scope = _host.Scope();
        var calls = 0;
        var result = await scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            new TransactionPolicy(StoreKey: IamPersistence.StoreKey, RetryMode: TransactionRetryMode.Enabled),
            async (services, token) =>
            {
                Interlocked.Increment(ref calls);
                _host.Begins.FailNthBegin(1); // refuses the nested RequiresNew call...
                var refused = await services.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
                    "test.nested-refused", TransactionPolicy.RequiresNew with { StoreKey = IamPersistence.StoreKey }, (_, _) => Ok(), token);
                refused.IsLeft.Should().BeTrue();
                _host.Begins.FailNthBegin(1); // ...and the retry's own BEGIN
                return new TimeoutException("transient");
            });

        result.IsLeft.Should().BeTrue();
        calls.Should().Be(1, "the second attempt failed while opening its transaction");
        _host.Failures().Should().BeEmpty("the nested refusal ran in the superseded attempt and must not be re-created with the final attempt's error");
    }

    [Fact]
    public void NEvoIamHasNoTransactionLoopOrOutcomeTreeOfItsOwn()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src", "NEvo.Iam")))
            root = root.Parent;
        root.Should().NotBeNull();

        var forbidden = new[] { "ExecuteInTransactionAsync", "BeginTransaction", "CommitAsync", "RollbackAsync", "IamOutcomeCollector", "AsyncLocal<IamExecutionScope" };
        var removed = new[]
        {
            "IIamOperations", "IamOperationContext", "IIamAuditWriter", "IamAuditRecord", "IamAuditOutcome", "IamFailureAuditEntry",
            "IIamFailureAuditWriter", "IamOutcomeObserver", "IamOutcomeClassifier", "IamRuntime", "IamOperationEntry", "IamScopes",
            "IamOperationEntryMiddleware", "IamOperationExecutionMiddleware", "IamAuditRecordEntity", "IamTransactionGuard",
            "IamCommandGuard", "IamTransactionOwnershipGuard", "IamAuditHealth", "nevo.iam.audit.failure_write_errors", "nevo-iam-audit",
            "IamTransactionRequiredException", "IamTransactionGuaranteeException", "IamAuditMissingException"
        };
        var interceptors = new[] { "SaveChangesInterceptor", "ISaveChangesInterceptor", "DbCommandInterceptor", "IDbCommandInterceptor", "DbTransactionInterceptor", "IDbTransactionInterceptor", "IQueryExpressionInterceptor", "AddInterceptors" };
        var sources = Directory.EnumerateFiles(Path.Combine(root!.FullName, "src", "NEvo.Iam"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
        foreach (var file in sources)
        {
            var text = File.ReadAllText(file);
            foreach (var word in forbidden)
                text.Should().NotContain(word, $"{Path.GetFileName(file)} must not carry its own transaction mechanics");
            foreach (var word in removed)
                text.Should().NotContain(word, $"{Path.GetFileName(file)} must not use a type that moved to NEvo.Audit (audit.md §9)");
            foreach (var word in interceptors)
                text.Should().NotContain(word, $"{Path.GetFileName(file)}: one admission decision covers IamDbContext, no second interceptor");
        }

        typeof(IamDbContext).Assembly.GetTypes().Select(t => t.Name)
            .Should().NotContain(["IamOperationOutcomeMiddleware", "IamAttemptMiddleware", "IamAttemptTransactionMiddleware", "IamOutcomeCollector"]);
    }

    private sealed class CountingObserver : IExecutionLifecycleObserver
    {
        private int _roots;

        public bool Throw { get; set; }

        public int Roots => Volatile.Read(ref _roots);

        public bool TransactionsFinalAtNotification { get; private set; } = true;

        public ValueTask OnOperationCompletedAsync(OperationCompleted completed, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _roots);
            if (completed.Tree.Scopes.Any(s => s.TransactionState == TransactionCompletionState.Active))
                TransactionsFinalAtNotification = false;
            return Throw ? throw new InvalidOperationException("observer failure") : default;
        }
    }
}
