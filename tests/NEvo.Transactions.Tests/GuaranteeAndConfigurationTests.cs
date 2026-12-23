using System.Data;

namespace NEvo.Transactions.Tests;

/// <summary>F6: join mismatch, missing provider, the closure rules and the service-resolved retry.</summary>
public sealed class GuaranteeAndConfigurationTests
{
    public static TheoryData<TransactionPolicy> RejectedClosurePolicies() => new()
    {
        TransactionPolicy.RequiresNew,
        TransactionPolicy.Suppress,
        new TransactionPolicy(RetryMode: TransactionRetryMode.Enabled),
        new TransactionPolicy(TransactionPropagation.Supports, RetryMode: TransactionRetryMode.Enabled)
    };

    [Fact]
    public async Task DirectJoin_WithAnotherStoreOrIsolation_IsTransactionGuaranteeException()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        var services = scope.ServiceProvider;
        Outcome store = Unit.Default, isolation = Unit.Default;

        var owner = await services.Executor().ExecuteAsync(async token =>
        {
            store = await services.Executor().ExecuteAsync(new TransactionPolicy(StoreKey: "other"), _ => Task.FromResult(WorkExtensions.Ok), token);
            isolation = await services.Executor().ExecuteAsync(new TransactionPolicy(IsolationLevel: IsolationLevel.ReadUncommitted), _ => Task.FromResult(WorkExtensions.Ok), token);
            return WorkExtensions.Ok;
        });

        store.Should().BeLeft().Which.Should().BeOfType<TransactionGuaranteeException>();
        isolation.Should().BeLeft().Which.Should().BeOfType<TransactionGuaranteeException>();
        owner.Should().BeLeft().Which.Should().BeOfType<TransactionAbortedException>();
    }

    [Fact]
    public async Task MessagingJoin_WithAnotherIsolation_IsTransactionGuaranteeException()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        var services = scope.ServiceProvider;
        Outcome inner = Unit.Default;

        await services.Executor().ExecuteAsync(async token =>
        {
            inner = await services.Dispatch(new ReadUncommittedProbe((_, _) => Task.FromResult(WorkExtensions.Ok)), token);
            return WorkExtensions.Ok;
        });

        inner.Should().BeLeft().Which.Should().BeOfType<TransactionGuaranteeException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingProvider_IsTransactionConfigurationException(bool messaging)
    {
        await using var harness = new Harness();
        await using var scope = harness.Start(provider: false).CreateAsyncScope();
        var services = scope.ServiceProvider;

        var result = messaging
            ? await services.Dispatch(new DefaultProbe((_, _) => Task.FromResult(WorkExtensions.Ok)))
            : await services.Executor().ExecuteAsync(_ => Task.FromResult(WorkExtensions.Ok));

        result.Should().BeLeft().Which.Should().BeOfType<TransactionConfigurationException>();
    }

    [Theory]
    [MemberData(nameof(RejectedClosurePolicies))]
    public async Task Closure_RejectsIsolationAndRetry_AtTheCall_BeforeAnyWork_InEveryContext(TransactionPolicy policy)
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        var executor = scope.ServiceProvider.Executor();
        var ran = false;
        Task<Outcome> Work(CancellationToken _)
        {
            ran = true;
            return Task.FromResult(WorkExtensions.Ok);
        }

        Action withoutTransaction = () => executor.ExecuteAsync(policy, Work);
        withoutTransaction.Should().Throw<ArgumentException>();

        Action? withTransaction = null;
        var owner = await executor.ExecuteAsync(_ =>
        {
            withTransaction = () => executor.ExecuteAsync(policy, Work);
            withTransaction.Should().Throw<ArgumentException>();
            return Task.FromResult(WorkExtensions.Ok);
        });

        owner.Should().BeRight();
        withTransaction.Should().NotBeNull();
        ran.Should().BeFalse();
    }

    [Fact]
    public async Task Closure_IsNeverRetried_EvenWithTheGlobalRetryDefaultEnabled()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start(o => o.DefaultRetryMode = TransactionRetryMode.Enabled).CreateAsyncScope();
        var calls = 0;

        var result = await scope.ServiceProvider.Executor().ExecuteAsync(_ =>
        {
            calls++;
            return Task.FromResult<Outcome>(new TimeoutException("transient"));
        });

        calls.Should().Be(1);
        result.Should().BeLeft().Which.Should().BeOfType<TimeoutException>();
        harness.Observer.Attempts.Should().ContainSingle().Which.WillRetry.Should().BeFalse();
    }

    [Fact]
    public async Task ServiceResolved_IsRetried_WithTheGlobalRetryDefault_InFreshScopes()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start(o => o.DefaultRetryMode = TransactionRetryMode.Enabled).CreateAsyncScope();
        var scopes = new List<Guid>();

        var result = await scope.ServiceProvider.Executor().ExecuteAsync<IServiceProvider, Unit>((services, _) =>
        {
            scopes.Add(services.Marker());
            services.Write("attempt " + scopes.Count);
            return Task.FromResult(scopes.Count == 1 ? (Outcome)new TimeoutException("transient") : WorkExtensions.Ok);
        });

        result.Should().BeRight();
        scopes.Should().HaveCount(2).And.OnlyHaveUniqueItems().And.NotContain(scope.ServiceProvider.Marker());
        harness.Notes().Should().Equal("attempt 2");
    }

    [Fact]
    public async Task Closure_JoiningATransactionOwnedByAnotherScope_IsTransactionGuaranteeException()
    {
        await using var harness = new Harness();
        var root = harness.Start();
        await using var owner = root.CreateAsyncScope();
        Outcome foreign = Unit.Default;
        Outcome serviceResolved = Unit.Default;
        Guid? ownerTransaction = null;
        Guid? resolvedTransaction = null;

        await owner.ServiceProvider.Executor().ExecuteAsync(async token =>
        {
            ownerTransaction = owner.ServiceProvider.Transaction()!.TransactionId;
            await using var other = root.CreateAsyncScope();
            var ran = false;
            foreign = await other.ServiceProvider.Executor().ExecuteAsync(_ =>
            {
                ran = true;
                return Task.FromResult(WorkExtensions.Ok);
            }, token);
            ran.Should().BeFalse();

            // The service-resolved form resolves its work from the owner's scope and therefore joins correctly.
            serviceResolved = await other.ServiceProvider.Executor().ExecuteAsync<IServiceProvider, Unit>((services, _) =>
            {
                resolvedTransaction = services.Transaction()?.TransactionId;
                return Task.FromResult(WorkExtensions.Ok);
            }, token);
            return WorkExtensions.Ok;
        });

        foreign.Should().BeLeft().Which.Should().BeOfType<TransactionGuaranteeException>();
        serviceResolved.Should().BeRight();
        resolvedTransaction.Should().Be(ownerTransaction!.Value);
    }
}
