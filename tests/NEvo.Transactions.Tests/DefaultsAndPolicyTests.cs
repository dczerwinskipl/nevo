using System.Data;
using System.Reflection;
using NEvo.Transactions.Engine;

namespace NEvo.Transactions.Tests;

/// <summary>F7: one set of defaults for both paths, and <c>[Transactional]</c> equals the same <see cref="TransactionPolicy"/>.</summary>
public sealed class DefaultsAndPolicyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoreAndIsolationDefaults_ApplyToBothPaths(bool messaging)
    {
        await using var harness = new Harness();
        await using var scope = harness.Start(o =>
        {
            o.DefaultStoreKey = "main";
            o.DefaultIsolationLevel = IsolationLevel.Serializable;
        }, storeKey: "main").CreateAsyncScope();
        var services = scope.ServiceProvider;
        ITransactionBoundary? seen = null;
        Work work = (s, _) =>
        {
            seen = s.Transaction();
            return Task.FromResult(WorkExtensions.Ok);
        };

        var result = messaging
            ? await services.Dispatch(new DefaultProbe(work))
            : await services.Executor().ExecuteAsync(t => work(services, t));

        result.Should().BeRight();
        seen!.StoreKey.Should().Be("main");
        seen.IsolationLevel.Should().Be(IsolationLevel.Serializable);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetryDefault_AppliesToBothPathsReExecutableUnits(bool messaging)
    {
        await using var harness = new Harness();
        await using var scope = harness.Start(o => o.DefaultRetryMode = TransactionRetryMode.Enabled).CreateAsyncScope();
        var services = scope.ServiceProvider;
        var calls = 0;
        Work work = (_, _) => Task.FromResult(++calls == 1 ? (Outcome)new TimeoutException("transient") : WorkExtensions.Ok);

        var result = messaging
            ? await services.Dispatch(new DefaultProbe(work))
            : await services.Executor().ExecuteAsync<IServiceProvider, Unit>((s, t) => work(s, t));

        result.Should().BeRight();
        calls.Should().Be(2);
    }

    [Fact]
    public async Task TransactionalAttribute_AndAnEqualPolicy_BehaveIdentically()
    {
        var attribute = typeof(AttributedProbe).GetCustomAttribute<TransactionalAttribute>()!;
        attribute.ToPolicy().Should().Be(new TransactionPolicy(
            TransactionPropagation.RequiresNew, IsolationLevel.Serializable, null, TransactionRetryMode.Enabled));

        var viaAttribute = await RunAsync(attribute.ToPolicy(), messaging: true);
        var viaPolicy = await RunAsync(attribute.ToPolicy(), messaging: false);

        viaPolicy.Should().BeEquivalentTo(viaAttribute, o => o.WithStrictOrdering());
        viaPolicy.Should().BeEquivalentTo(new[] { "fresh/Serializable", "fresh/Serializable" }, o => o.WithStrictOrdering());
    }

    [Fact]
    public void AttributeWithUnspecifiedIsolation_ProducesANullIsolationPolicy()
        => new TransactionalAttribute(TransactionPropagation.Supports) { StoreKey = "s" }.ToPolicy()
            .Should().Be(new TransactionPolicy(TransactionPropagation.Supports, StoreKey: "s"));

    [Fact]
    public void BothRegistrations_ShareOneOptionsInstance_AndOneEngine()
    {
        var services = new ServiceCollection();
        services.AddTransactionalMessaging(o => o.DefaultStoreKey = "a");
        services.AddTransactionalExecution(o => o.DefaultRetryMode = TransactionRetryMode.Enabled);
        services.AddTransactionalMessaging(o => o.DefaultIsolationLevel = IsolationLevel.Serializable);
        services.AddTransactionalExecution();

        services.Count(d => d.ServiceType == typeof(TransactionalOptions)).Should().Be(1);
        services.Count(d => d.ServiceType == typeof(TransactionEngine)).Should().Be(1);
        using var provider = services.BuildServiceProvider();
        var shared = provider.GetRequiredService<TransactionalOptions>();
        var messaging = provider.GetRequiredService<TransactionalMessagingOptions>();
        (shared.DefaultStoreKey, shared.DefaultIsolationLevel, shared.DefaultRetryMode)
            .Should().Be(("a", IsolationLevel.Serializable, TransactionRetryMode.Enabled));
        (messaging.DefaultStoreKey, messaging.DefaultIsolationLevel, messaging.DefaultRetryMode)
            .Should().Be(("a", IsolationLevel.Serializable, TransactionRetryMode.Enabled));
        messaging.Retry.Should().BeSameAs(shared.Retry);
        provider.GetRequiredService<TransactionEngine>().Options.Should().BeSameAs(shared);
    }

    [Fact]
    public void PolicyShortcuts_AreTheDefaultsOfEachPropagation()
    {
        TransactionPolicy.Required.Should().Be(new TransactionPolicy());
        TransactionPolicy.RequiresNew.Should().Be(new TransactionPolicy(TransactionPropagation.RequiresNew));
        TransactionPolicy.Supports.Should().Be(new TransactionPolicy(TransactionPropagation.Supports));
        TransactionPolicy.Suppress.Should().Be(new TransactionPolicy(TransactionPropagation.Suppress));
        new TransactionalOptions().DefaultRetryMode.Should().Be(TransactionRetryMode.Disabled);
    }

    private static async Task<List<string>> RunAsync(TransactionPolicy policy, bool messaging)
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        var services = scope.ServiceProvider;
        var caller = services.Marker();
        var trace = new List<string>();
        Work work = (s, _) =>
        {
            trace.Add((s.Marker() == caller ? "caller" : "fresh") + "/" + s.Transaction()!.IsolationLevel);
            return Task.FromResult(trace.Count == 1 ? (Outcome)new TimeoutException("transient") : WorkExtensions.Ok);
        };

        var result = messaging
            ? await services.Dispatch(new AttributedProbe(work))
            : await services.Executor().ExecuteAsync<IServiceProvider, Unit>(policy, (s, t) => work(s, t));

        result.Should().BeRight();
        return trace;
    }
}
