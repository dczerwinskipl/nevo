using System.Data;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Events;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.Cqrs.Tests.Transactions;

public class CqrsTransactionPolicyTests
{
    public record SampleCommand : Command;
    public record SampleQuery : Query<int>;
    public record PlainMessage : Message;
    public record SampleEvent : Event;

    [Transactional(TransactionPropagation.RequiresNew)]
    public record AttributedQuery : Query<int>;

    // ---- registration -------------------------------------------------------------------------------

    [Fact]
    public void AddCommands_And_AddQueries_RegisterOneContributorEach_WhenCalledRepeatedly()
    {
        var services = new ServiceCollection();
        services.AddCommands();
        services.AddQueries();
        services.AddCommands();
        services.AddQueries();

        services.Count(d => d.ServiceType == typeof(IMessageTransactionPolicyContributor)
                && d.ImplementationType == typeof(CommandTransactionPolicyContributor))
            .Should().Be(1);
        services.Count(d => d.ServiceType == typeof(IMessageTransactionPolicyContributor)
                && d.ImplementationType == typeof(QueryTransactionPolicyContributor))
            .Should().Be(1);
        services.Where(d => d.ServiceType == typeof(IMessageTransactionPolicyContributor))
            .Should().OnlyContain(d => d.Lifetime == ServiceLifetime.Singleton);
    }

    [Fact]
    public void Contributors_AreResolvable_WithoutTransactionalMessaging()
    {
        var services = new ServiceCollection();
        services.AddCommands();
        services.AddQueries();
        using var provider = services.BuildServiceProvider();

        var contributors = provider.GetServices<IMessageTransactionPolicyContributor>().ToArray();

        contributors.Should().HaveCount(2);
        Resolve(contributors, new SampleCommand()).Should().Be(TransactionPropagation.Required);
        Resolve(contributors, new SampleQuery()).Should().Be(TransactionPropagation.Supports);
    }

    [Fact]
    public void Contributors_ReadConfigureCqrs_FromRegisteredTransactionalMessagingOptions()
    {
        var options = new TransactionalMessagingOptions().ConfigureCqrs(c =>
        {
            c.DefaultCommandPropagation = TransactionPropagation.RequiresNew;
            c.DefaultQueryPropagation = TransactionPropagation.Suppress;
        });
        var services = new ServiceCollection();
        services.AddSingleton(options);
        services.AddCommands();
        services.AddQueries();
        using var provider = services.BuildServiceProvider();

        var contributors = provider.GetServices<IMessageTransactionPolicyContributor>().ToArray();

        Resolve(contributors, new SampleCommand()).Should().Be(TransactionPropagation.RequiresNew);
        Resolve(contributors, new SampleQuery()).Should().Be(TransactionPropagation.Suppress);
    }

    // ---- contributors -------------------------------------------------------------------------------

    [Fact]
    public void Query_ImplementsIQueryMarker()
    {
        new SampleQuery().Should().BeAssignableTo<IQuery>();
        typeof(IQuery).Should().Implement<IMessage>();
    }

    [Fact]
    public void Contributors_IgnoreNonCqrsMessages()
    {
        IMessageTransactionPolicyContributor[] contributors = [new CommandTransactionPolicyContributor(), new QueryTransactionPolicyContributor()];

        foreach (var message in new IMessage[] { new PlainMessage(), new SampleEvent() })
        {
            foreach (var contributor in contributors)
            {
                contributor.TryGetDefaultPolicy(message, null, out _).Should().BeFalse();
            }
        }

        contributors[0].TryGetDefaultPolicy(new SampleQuery(), null, out _).Should().BeFalse();
        contributors[1].TryGetDefaultPolicy(new SampleCommand(), null, out _).Should().BeFalse();
    }

    [Fact]
    public void Contributors_OnlySupplyPropagation_SoGlobalDefaultsStillApply()
    {
        new CommandTransactionPolicyContributor().TryGetDefaultPolicy(new SampleCommand(), null, out var policy).Should().BeTrue();

        policy.Should().Be(new TransactionPolicy(TransactionPropagation.Required)); // RetryMode stays Default (unspecified)
    }

    [Fact]
    public void ConfigureCqrs_AppliesAfterContributorCreation()
    {
        var options = new TransactionalMessagingOptions();
        var contributor = new QueryTransactionPolicyContributor(options);

        options.ConfigureCqrs(c => c.DefaultQueryPropagation = TransactionPropagation.Required);

        contributor.TryGetDefaultPolicy(new SampleQuery(), null, out var policy).Should().BeTrue();
        policy.Propagation.Should().Be(TransactionPropagation.Required);
    }

    [Fact]
    public void ConfigureCqrs_MutatesTheSameAttachedExtension()
    {
        var options = new TransactionalMessagingOptions();

        var returned = options
            .ConfigureCqrs(c => c.DefaultCommandPropagation = TransactionPropagation.Suppress)
            .ConfigureCqrs(c => c.DefaultQueryPropagation = TransactionPropagation.Required);

        returned.Should().BeSameAs(options);
        options.TryGetExtension<CqrsTransactionPolicyOptions>(out var cqrs).Should().BeTrue();
        cqrs!.DefaultCommandPropagation.Should().Be(TransactionPropagation.Suppress);
        cqrs.DefaultQueryPropagation.Should().Be(TransactionPropagation.Required);
        options.GetOrAddExtension<CqrsTransactionPolicyOptions>().Should().BeSameAs(cqrs);
    }

    [Fact]
    public void ConfigureCqrs_NullArguments_Throw()
    {
        var nullOptions = () => TransactionalMessagingOptionsCqrsExtensions.ConfigureCqrs(null!, _ => { });
        var nullConfigure = () => new TransactionalMessagingOptions().ConfigureCqrs(null!);

        nullOptions.Should().Throw<ArgumentNullException>();
        nullConfigure.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void CqrsTransactionPolicyOptions_Defaults_AreRequiredAndSupports()
    {
        var cqrs = new CqrsTransactionPolicyOptions();

        cqrs.DefaultCommandPropagation.Should().Be(TransactionPropagation.Required);
        cqrs.DefaultQueryPropagation.Should().Be(TransactionPropagation.Supports);
    }

    // ---- resolver integration -----------------------------------------------------------------------

    [Fact]
    public void Resolver_Command_DefaultsToRequired_WithGlobalDefaults()
    {
        var options = new TransactionalMessagingOptions { DefaultIsolationLevel = IsolationLevel.ReadCommitted, DefaultStoreKey = "main" };

        var policy = CreateResolver(options).ResolveMessagePolicy(new SampleCommand(), null);

        policy.Should().BeRight().Which.Should().Be(
            new TransactionPolicy(TransactionPropagation.Required, IsolationLevel.ReadCommitted, "main", TransactionRetryMode.Disabled));
    }

    [Fact]
    public void Resolver_Query_DefaultsToSupports()
    {
        var policy = CreateResolver(new TransactionalMessagingOptions()).ResolveMessagePolicy(new SampleQuery(), null);

        policy.Should().BeRight().Which.Propagation.Should().Be(TransactionPropagation.Supports);
    }

    [Fact]
    public void Resolver_QueryNestedInActiveTransaction_JoinsIt()
    {
        var active = new FakeBoundary(IsolationLevel.Serializable, "ledger");

        var policy = CreateResolver(new TransactionalMessagingOptions()).ResolveMessagePolicy(new SampleQuery(), null, activeTransaction: active);

        policy.Should().BeRight().Which.Should().Be(
            new TransactionPolicy(TransactionPropagation.Supports, IsolationLevel.Serializable, "ledger", TransactionRetryMode.Disabled));
    }

    [Fact]
    public void Resolver_ConfigureCqrs_OverridesCategoryDefaults()
    {
        var options = new TransactionalMessagingOptions().ConfigureCqrs(c =>
        {
            c.DefaultCommandPropagation = TransactionPropagation.Supports;
            c.DefaultQueryPropagation = TransactionPropagation.Required;
        });
        var resolver = CreateResolver(options);

        resolver.ResolveMessagePolicy(new SampleCommand(), null).Should().BeRight().Which.Propagation.Should().Be(TransactionPropagation.Supports);
        resolver.ResolveMessagePolicy(new SampleQuery(), null).Should().BeRight().Which.Propagation.Should().Be(TransactionPropagation.Required);
    }

    [Fact]
    public void Resolver_ExplicitRulesAndAttributes_StillOverrideCqrsDefaults()
    {
        var options = new TransactionalMessagingOptions().ForMessage<SampleCommand>(TransactionPropagation.Suppress);
        var resolver = CreateResolver(options);

        resolver.ResolveMessagePolicy(new SampleCommand(), null).Should().BeRight().Which.Propagation.Should().Be(TransactionPropagation.Suppress);
        resolver.ResolveMessagePolicy(new AttributedQuery(), null).Should().BeRight().Which.Propagation.Should().Be(TransactionPropagation.RequiresNew);
    }

    [Fact]
    public void Resolver_NonCqrsMessage_FallsBackToGlobalMessageDefault()
    {
        var options = new TransactionalMessagingOptions { DefaultMessagePropagation = TransactionPropagation.Suppress };

        CreateResolver(options).ResolveMessagePolicy(new PlainMessage(), null)
            .Should().BeRight().Which.Propagation.Should().Be(TransactionPropagation.Suppress);
    }

    // ---- fake provider: propagation outcome ---------------------------------------------------------

    [Fact]
    public async Task StandaloneQuery_CreatesNoTransaction()
    {
        var harness = new Harness(new TransactionalMessagingOptions());

        var result = await harness.ExecuteAsync(new SampleQuery(), _ => Task.FromResult(Either<Exception, Unit>.Right(Unit.Default)));

        result.Should().BeRight();
        harness.Provider.OpenedTransactions.Should().Be(0);
    }

    [Fact]
    public async Task StandaloneCommand_OpensOneTransaction()
    {
        var harness = new Harness(new TransactionalMessagingOptions());
        ITransactionBoundary? seen = null;

        var result = await harness.ExecuteAsync(new SampleCommand(), tx => { seen = tx; return Task.FromResult(Either<Exception, Unit>.Right(Unit.Default)); });

        result.Should().BeRight();
        harness.Provider.OpenedTransactions.Should().Be(1);
        seen.Should().NotBeNull();
    }

    [Fact]
    public async Task QueryNestedInCommand_JoinsTheCommandTransaction()
    {
        var harness = new Harness(new TransactionalMessagingOptions());
        ITransactionBoundary? commandTx = null;
        ITransactionBoundary? queryTx = null;

        var result = await harness.ExecuteAsync(new SampleCommand(), async tx =>
        {
            commandTx = tx;
            return await harness.ExecuteAsync(new SampleQuery(), inner => { queryTx = inner; return Task.FromResult(Either<Exception, Unit>.Right(Unit.Default)); }, tx);
        });

        result.Should().BeRight();
        harness.Provider.OpenedTransactions.Should().Be(1);
        queryTx.Should().NotBeNull().And.BeSameAs(commandTx);
    }

    [Fact]
    public async Task ConfigureCqrs_QueryRequired_StandaloneQueryOpensTransaction()
    {
        var harness = new Harness(new TransactionalMessagingOptions().ConfigureCqrs(c => c.DefaultQueryPropagation = TransactionPropagation.Required));

        await harness.ExecuteAsync(new SampleQuery(), _ => Task.FromResult(Either<Exception, Unit>.Right(Unit.Default)));

        harness.Provider.OpenedTransactions.Should().Be(1);
    }

    // ---- package boundary ---------------------------------------------------------------------------

    [Fact]
    public void CqrsAssembly_HasNoEntityFrameworkReferences()
    {
        var referenced = typeof(CqrsTransactionPolicyOptions).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty);

        referenced.Should().NotContain(n => n.Contains("EntityFramework", StringComparison.OrdinalIgnoreCase));
    }

    // ---- helpers ------------------------------------------------------------------------------------

    private static TransactionPropagation? Resolve(IEnumerable<IMessageTransactionPolicyContributor> contributors, IMessage message)
    {
        foreach (var contributor in contributors)
        {
            if (contributor.TryGetDefaultPolicy(message, null, out var policy))
            {
                return policy.Propagation;
            }
        }

        return null;
    }

    private static TransactionPolicyResolver CreateResolver(TransactionalMessagingOptions options)
    {
        var services = new ServiceCollection();
        services.AddSingleton(options);
        services.AddCommands();
        services.AddQueries();
        var provider = services.BuildServiceProvider();
        return new TransactionPolicyResolver(options, provider.GetServices<IMessageTransactionPolicyContributor>());
    }

    /// <summary>
    /// Minimal test-only stand-in for the message transaction stage covering only Required/Supports outcomes
    /// (join when active, open when Required, run without a transaction when Supports). The production middleware
    /// is delivered by the transactional pipeline Task.
    /// </summary>
    private sealed class Harness(TransactionalMessagingOptions options)
    {
        private readonly TransactionPolicyResolver _resolver = CreateResolver(options);

        public FakeTransactionProvider Provider { get; } = new();

        public async Task<Either<Exception, Unit>> ExecuteAsync(
            IMessage message,
            Func<ITransactionBoundary?, Task<Either<Exception, Unit>>> body,
            ITransactionBoundary? active = null)
        {
            var policy = _resolver.ResolveMessagePolicy(message, null, activeTransaction: active)
                .Match(p => p, e => throw e);

            return policy.Propagation switch
            {
                TransactionPropagation.Required or TransactionPropagation.Supports when active is not null => await body(active),
                TransactionPropagation.Required => await Provider.ExecuteInTransactionAsync(
                    new TransactionOptions(policy.IsolationLevel, policy.StoreKey), (tx, _) => body(tx)),
                TransactionPropagation.Supports => await body(null),
                _ => throw new NotSupportedException($"Harness does not model {policy.Propagation}."),
            };
        }
    }

    private sealed class FakeTransactionProvider : ITransactionProvider
    {
        public int OpenedTransactions { get; private set; }

        public async Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(
            TransactionOptions options,
            Func<ITransactionBoundary, CancellationToken, Task<Either<Exception, TResult>>> action,
            CancellationToken cancellationToken = default)
        {
            OpenedTransactions++;
            return await action(new FakeBoundary(options.IsolationLevel, options.StoreKey), cancellationToken);
        }

        public bool IsTransientFailure(Exception exception, TransactionCompletionState completionState) => false;
    }

    private sealed class FakeBoundary(IsolationLevel? isolation = null, string? storeKey = null) : ITransactionBoundary
    {
        public Guid TransactionId { get; } = Guid.NewGuid();
        public string? StoreKey { get; } = storeKey;
        public IsolationLevel? IsolationLevel { get; } = isolation;
        public bool IsRollbackOnly => RollbackReason is not null;
        public Exception? RollbackReason { get; private set; }
        public TransactionCompletionState State => TransactionCompletionState.Active;

        public void MarkRollbackOnly(Exception? reason = null) => RollbackReason = reason ?? new InvalidOperationException("rollback-only");

        public Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
    }
}
