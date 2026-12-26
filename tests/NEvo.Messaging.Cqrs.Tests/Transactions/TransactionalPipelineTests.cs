using System.Data;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Messaging.Transactions;
using Polly;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.Cqrs.Tests.Transactions;

/// <summary>
/// End-to-end behavior of the policy-driven transaction pipeline (real DI, real dispatchers and strategies) against a
/// fake in-memory <see cref="ITransactionProvider"/>.
/// </summary>
public class TransactionalPipelineTests
{
    // ---- root boundary ------------------------------------------------------------------------------

    [Fact]
    public async Task TransientFailureDoesNotRetryByDefault()
    {
        var (provider, recorder) = Build();
        recorder.FirstFailure = new TimeoutException();

        var result = await DispatchAsync(provider, new RootCommand(Scenario.None));

        result.Should().BeLeft().Which.Should().BeSameAs(recorder.FirstFailure);
        recorder.Transactions.Should().ContainSingle();
    }

    [Fact]
    public async Task RootCommand_Required_OpensAndCommitsOneTransaction()
    {
        var (provider, recorder) = Build();

        var result = await DispatchAsync(provider, new RootCommand(Scenario.None));

        result.Should().BeRight();
        recorder.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.Committed);
        recorder.Single("root").IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task RootCommand_HandlerFails_RollsBackAndReturnsHandlerError()
    {
        var (provider, recorder) = Build();

        var result = await DispatchAsync(provider, new RootCommand(Scenario.Fail));

        result.Should().BeLeft().Which.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("root failed");
        var tx = recorder.Transactions.Should().ContainSingle().Subject;
        tx.State.Should().Be(TransactionCompletionState.RolledBack);
        tx.IsRollbackOnly.Should().BeTrue();
    }

    [Fact]
    public async Task RootCommand_HandlerThrows_MarksRollbackOnlyAndRollsBack()
    {
        var (provider, recorder) = Build();

        var result = await DispatchAsync(provider, new RootCommand(Scenario.Throw));

        result.Should().BeLeft().Which.Should().BeOfType<InvalidOperationException>();
        recorder.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Fact]
    public async Task StandaloneQuery_Supports_RunsWithoutTransaction()
    {
        var (provider, recorder) = Build();
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>().DispatchAsync(new SampleQuery(), CancellationToken.None);

        result.Should().BeRight().Which.Should().Be(42);
        recorder.Transactions.Should().BeEmpty();
        recorder.Single("query").IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task ConfigureCqrs_OverridesCategoryDefault_ThroughTheRealMiddleware()
    {
        var (provider, recorder) = Build(configure: o => o.ConfigureCqrs(c => c.DefaultQueryPropagation = TransactionPropagation.Required));
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>().DispatchAsync(new SampleQuery(), CancellationToken.None);

        result.Should().BeRight();
        recorder.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.Committed);
    }

    // ---- joining -------------------------------------------------------------------------------------

    [Fact]
    public async Task NestedCommand_JoinsOuterTransaction_WithCheckpointAndSingleCommit()
    {
        var (provider, recorder) = Build();

        var result = await DispatchAsync(provider, new RootCommand(Scenario.Nested));

        result.Should().BeRight();
        var tx = recorder.Transactions.Should().ContainSingle().Subject;
        tx.State.Should().Be(TransactionCompletionState.Committed);
        tx.Checkpoints.Should().Be(1);
        recorder.Single("nested").TransactionId.Should().Be(tx.TransactionId);
        recorder.Single("nested").ScopeId.Should().Be(recorder.Single("root").ScopeId);
    }

    [Fact]
    public async Task NestedQuery_JoinsOuterTransaction()
    {
        var (provider, recorder) = Build();

        var result = await DispatchAsync(provider, new RootCommand(Scenario.Query));

        result.Should().BeRight();
        var tx = recorder.Transactions.Should().ContainSingle().Subject;
        recorder.Single("query").TransactionId.Should().Be(tx.TransactionId);
        tx.Checkpoints.Should().Be(1);
    }

    [Fact]
    public async Task SwallowedNestedFailure_ReturnsTransactionAborted_AndRollsBack()
    {
        var (provider, recorder) = Build();

        var result = await DispatchAsync(provider, new RootCommand(Scenario.NestedFailSwallowed));

        var tx = recorder.Transactions.Should().ContainSingle().Subject;
        var aborted = result.Should().BeLeft().Which.Should().BeOfType<TransactionAbortedException>().Subject;
        aborted.TransactionId.Should().Be(tx.TransactionId);
        aborted.InnerException!.Message.Should().Be("nested failed");
        tx.State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Fact]
    public async Task FailedCheckpoint_BeforeNestedDispatch_FailsNestedAndDoomsTransaction()
    {
        var (provider, recorder) = Build();
        recorder.FailCheckpoint = true;

        var result = await DispatchAsync(provider, new RootCommand(Scenario.NestedFailSwallowed));

        result.Should().BeLeft().Which.Should().BeOfType<TransactionAbortedException>()
            .Which.InnerException!.Message.Should().Be("checkpoint failed");
        recorder.Observations.Should().NotContain(o => o.Name == "nested");
        recorder.Transactions.Single().State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Fact]
    public async Task JoinWithDifferentExplicitIsolation_FailsWithGuaranteeException_AndDoomsOuterTransaction()
    {
        var (provider, recorder) = Build(configure: o => o.ForMessage<NestedCommand>(TransactionPropagation.Required, IsolationLevel.Serializable));

        var result = await DispatchAsync(provider, new RootCommand(Scenario.Nested));

        result.Should().BeLeft().Which.Should().BeOfType<TransactionGuaranteeException>();
        recorder.Observations.Should().NotContain(o => o.Name == "nested");
        recorder.Transactions.Single().State.Should().Be(TransactionCompletionState.RolledBack);
    }

    // ---- RequiresNew / Suppress ----------------------------------------------------------------------

    [Fact]
    public async Task NestedRequiresNew_RunsInChildScopeWithIndependentTransaction_WithoutCheckpoint()
    {
        var (provider, recorder) = Build();

        var result = await DispatchAsync(provider, new RootCommand(Scenario.RequiresNew));

        result.Should().BeRight();
        recorder.Transactions.Should().HaveCount(2).And.OnlyContain(t => t.State == TransactionCompletionState.Committed);
        recorder.Transactions.Should().OnlyContain(t => t.Checkpoints == 0);
        var root = recorder.Single("root");
        var inner = recorder.Single("requires-new");
        inner.ScopeId.Should().NotBe(root.ScopeId);
        inner.TransactionId.Should().NotBe(root.TransactionId!.Value).And.NotBeNull();
        inner.Context.Should().NotBeSameAs(root.Context);
        (inner.Context.CorrelationId == root.Context.CorrelationId).Should().BeTrue();
        recorder.ActiveWhenOpening.Should().Equal(false, false);
    }

    [Fact]
    public async Task NestedRequiresNew_Failure_RollsBackOnlyInnerTransaction()
    {
        var (provider, recorder) = Build();
        recorder.FailRequiresNew = true;

        var result = await DispatchAsync(provider, new RootCommand(Scenario.RequiresNew));

        result.Should().BeRight();
        recorder.Transactions[0].State.Should().Be(TransactionCompletionState.Committed);
        recorder.Transactions[0].IsRollbackOnly.Should().BeFalse();
        recorder.Transactions[1].State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Fact]
    public async Task NestedSuppress_RunsInChildScopeWithoutTransaction_WithoutCheckpoint()
    {
        var (provider, recorder) = Build();

        var result = await DispatchAsync(provider, new RootCommand(Scenario.Suppress));

        result.Should().BeRight();
        var tx = recorder.Transactions.Should().ContainSingle().Subject;
        tx.Checkpoints.Should().Be(0);
        var inner = recorder.Single("suppress");
        inner.IsActive.Should().BeFalse();
        inner.ScopeId.Should().NotBe(recorder.Single("root").ScopeId);
        recorder.Single("root-after").IsActive.Should().BeTrue("the parent context is restored after the child scope");
    }

    [Fact]
    public async Task ChildScope_DoesNotSeeOuterTransaction_BeforeOpeningItsOwn()
    {
        var (provider, recorder) = Build(customMiddleware: true);

        await DispatchAsync(provider, new RootCommand(Scenario.RequiresNew));

        // Custom (700) middleware of the RequiresNew child pipeline runs inside the child's own new transaction,
        // while the provider saw no active transaction on the child context when opening it.
        recorder.ActiveWhenOpening.Should().Equal(false, false);
        recorder.Observations.Where(o => o.Name == "custom:RequiresNewCommand").Should().ContainSingle()
            .Which.TransactionId.Should().Be(recorder.Transactions[1].TransactionId);
    }

    // ---- sequential events ---------------------------------------------------------------------------

    [Fact]
    public async Task SequentialEvent_HandlersJoinOuterTransaction()
    {
        var (provider, recorder) = Build();

        var result = await DispatchAsync(provider, new RootCommand(Scenario.SequentialEvent));

        result.Should().BeRight();
        var tx = recorder.Transactions.Should().ContainSingle().Subject;
        recorder.Observations.Where(o => o.Name.StartsWith("seq-")).Should().HaveCount(3)
            .And.OnlyContain(o => o.TransactionId == tx.TransactionId);
        tx.Checkpoints.Should().Be(1);
    }

    [Fact]
    public async Task SequentialEvent_ShortCircuitsRemainingHandlers_OnceSharedTransactionIsRollbackOnly()
    {
        var (provider, recorder) = Build();
        recorder.FailSequentialB = true;

        var result = await DispatchAsync(provider, new RootCommand(Scenario.SequentialEvent));

        result.Should().BeLeft();
        recorder.Observations.Select(o => o.Name).Should().Contain("seq-a").And.Contain("seq-b").And.NotContain("seq-c");
        recorder.Transactions.Single().State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Fact]
    public async Task SequentialEvent_WithoutTransaction_RunsAllHandlers()
    {
        var (provider, recorder) = Build(transactional: false);
        recorder.FailSequentialB = true;
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IEventPublisher>().PublishAsync(new SequentialEvent(), CancellationToken.None);

        result.Should().BeLeft().Which.Should().BeOfType<AggregateException>();
        recorder.Observations.Select(o => o.Name).Should().Equal("seq-a", "seq-b", "seq-c");
    }

    [Fact]
    public async Task SequentialEvent_HandlerLevelRequiresNew_RunsInChildScope_WhileSiblingJoins()
    {
        var (provider, recorder) = Build(configure: o => o.ForHandler<SequentialHandlerC>(TransactionPropagation.RequiresNew));

        var result = await DispatchAsync(provider, new RootCommand(Scenario.SequentialEvent));

        result.Should().BeRight();
        recorder.Transactions.Should().HaveCount(2).And.OnlyContain(t => t.State == TransactionCompletionState.Committed);
        var outer = recorder.Transactions[0];
        recorder.Single("seq-a").TransactionId.Should().Be(outer.TransactionId);
        var isolated = recorder.Single("seq-c");
        isolated.TransactionId.Should().Be(recorder.Transactions[1].TransactionId);
        isolated.ScopeId.Should().NotBe(recorder.Single("root").ScopeId, "the handler instance is resolved from the child scope");
        recorder.ActiveWhenOpening.Should().Equal(false, false);
    }

    [Fact]
    public async Task SequentialEvent_HandlerLevelSuppress_RunsInChildScopeWithoutTransaction()
    {
        var (provider, recorder) = Build(configure: o => o.ForHandler<SequentialHandlerB>(TransactionPropagation.Suppress));

        await DispatchAsync(provider, new RootCommand(Scenario.SequentialEvent));

        var suppressed = recorder.Single("seq-b");
        suppressed.IsActive.Should().BeFalse();
        suppressed.ScopeId.Should().NotBe(recorder.Single("root").ScopeId);
        recorder.Single("seq-c").IsActive.Should().BeTrue();
    }

    // ---- isolated handler failures (R7.1) ------------------------------------------------------------

    [Theory]
    [InlineData(TransactionPropagation.RequiresNew, false)]
    [InlineData(TransactionPropagation.Suppress, false)]
    [InlineData(TransactionPropagation.RequiresNew, true)]
    [InlineData(TransactionPropagation.Suppress, true)]
    public async Task SequentialEvent_IsolatedOnlyFailure_DoesNotDoomJoinedTransaction_AndSiblingsRun(TransactionPropagation propagation, bool stopOnFirstFailure)
    {
        var (provider, recorder) = Build(
            configure: o => o.ForHandler<SequentialHandlerB>(propagation),
            configureEvents: o => o.StopOnFirstFailureWhenNonTransactional = stopOnFirstFailure);
        recorder.FailSequentialB = true;

        var result = await DispatchAsync(provider, new RootCommand(Scenario.SequentialEventTolerated));

        result.Should().BeRight();
        var aggregate = recorder.LastEventResult!.Value.Should().BeLeft().Which.Should().BeOfType<AggregateException>().Subject;
        var isolated = aggregate.InnerExceptions.Should().ContainSingle().Which.Should().BeOfType<IsolatedHandlerException>().Subject;
        isolated.Propagation.Should().Be(propagation);
        isolated.HandlerType.Should().Be(typeof(SequentialHandlerB));
        isolated.InnerException.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("seq-b failed");
        recorder.Observations.Select(o => o.Name).Should().Contain("seq-a").And.Contain("seq-b").And.Contain("seq-c");
        var outer = recorder.Transactions[0];
        outer.IsRollbackOnly.Should().BeFalse();
        outer.State.Should().Be(TransactionCompletionState.Committed);
    }

    [Fact]
    public async Task SequentialEvent_MixedIsolatedAndSharedFailure_DoomsTransaction()
    {
        var (provider, recorder) = Build(configure: o => o.ForHandler<SequentialHandlerB>(TransactionPropagation.RequiresNew));
        recorder.FailSequentialB = true;
        recorder.FailSequentialC = true;

        var result = await DispatchAsync(provider, new RootCommand(Scenario.SequentialEventTolerated));

        result.Should().BeLeft();
        recorder.LastEventResult!.Value.Should().BeLeft().Which.Should().BeOfType<AggregateException>()
            .Which.InnerExceptions.Should().HaveCount(2);
        var outer = recorder.Transactions[0];
        outer.IsRollbackOnly.Should().BeTrue();
        outer.State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Fact]
    public async Task SequentialEvent_CancellationInIsolatedHandler_IsNotWrapped_AndRollsBack()
    {
        var (provider, recorder) = Build(configure: o => o.ForHandler<SequentialHandlerB>(TransactionPropagation.RequiresNew));
        recorder.CancelSequentialB = true;

        var result = await DispatchAsync(provider, new RootCommand(Scenario.SequentialEventTolerated));

        result.Should().BeLeft();
        recorder.LastEventResult!.Value.Should().BeLeft().Which.Should().BeOfType<AggregateException>()
            .Which.InnerExceptions.Should().ContainSingle().Which.Should().BeOfType<OperationCanceledException>();
        recorder.Transactions[0].State.Should().Be(TransactionCompletionState.RolledBack);
    }

    [Fact]
    public async Task RootSequentialEvent_IsolatedOnlyFailure_RollsBackItsOwnTransaction()
    {
        var (provider, recorder) = Build(configure: o => o.ForHandler<SequentialHandlerB>(TransactionPropagation.RequiresNew));
        recorder.FailSequentialB = true;
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IEventPublisher>().PublishAsync(new SequentialEvent(), CancellationToken.None);

        result.Should().BeLeft().Which.Should().BeOfType<AggregateException>()
            .Which.InnerExceptions.Should().ContainSingle().Which.Should().BeOfType<IsolatedHandlerException>();
        recorder.Transactions[0].State.Should().Be(TransactionCompletionState.RolledBack);
    }

    // ---- parallel events -----------------------------------------------------------------------------

    [Fact]
    public async Task ParallelEvent_InsideTransaction_HandlersRunIsolatedWithoutTransaction_AndNoCheckpoint()
    {
        var (provider, recorder) = Build();

        var result = await DispatchAsync(provider, new RootCommand(Scenario.ParallelEvent));

        result.Should().BeRight();
        var tx = recorder.Transactions.Should().ContainSingle().Subject;
        tx.Checkpoints.Should().Be(0);
        var handlers = recorder.Observations.Where(o => o.Name.StartsWith("par-")).ToArray();
        handlers.Should().HaveCount(2).And.OnlyContain(o => !o.IsActive && o.IsIsolated);
        handlers.Select(o => o.ScopeId).Should().OnlyHaveUniqueItems().And.NotContain(recorder.Single("root").ScopeId);
    }

    [Fact]
    public async Task ParallelEvent_RequiresNewHandlers_OpenIndependentTransactions_WithoutDoubleScope()
    {
        var (provider, recorder) = Build(configure: o => o.DefaultParallelEventHandlerPropagation = TransactionPropagation.RequiresNew);

        var result = await DispatchAsync(provider, new RootCommand(Scenario.ParallelEvent));

        result.Should().BeRight();
        recorder.Transactions.Should().HaveCount(3).And.OnlyContain(t => t.State == TransactionCompletionState.Committed);
        recorder.ActiveWhenOpening.Should().OnlyContain(active => !active);
        var handlers = recorder.Observations.Where(o => o.Name.StartsWith("par-")).ToArray();
        handlers.Should().HaveCount(2).And.OnlyContain(o => o.IsActive);
        // The handler still runs on the parallel strategy's isolated context: no second (child) scope was created.
        handlers.Should().OnlyContain(o => o.IsIsolated);
        handlers.Select(o => o.TransactionId).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task ParallelEvent_HandlerRequiringSharedTransaction_FailsWithGuaranteeException()
    {
        var (provider, recorder) = Build(configure: o => o.ForHandler<ParallelHandler1>(TransactionPropagation.Required));

        var result = await DispatchAsync(provider, new RootCommand(Scenario.ParallelEvent));

        result.Should().BeLeft();
        recorder.LastEventResult!.Value.Should().BeLeft().Which.Should().BeOfType<AggregateException>()
            .Which.InnerExceptions.Should().ContainSingle().Which.Should().BeOfType<TransactionGuaranteeException>();
    }

    [Fact]
    public async Task ParallelEvent_EventLevelRequired_FailsWithGuaranteeException()
    {
        var (provider, _) = Build(configure: o => o.ForMessage<ParallelEvent>(TransactionPropagation.Required));
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IEventPublisher>().PublishAsync(new ParallelEvent(), CancellationToken.None);

        result.Should().BeLeft().Which.Should().BeOfType<TransactionGuaranteeException>();
    }

    // ---- Polly ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Polly_IsPassThrough_InsideActiveTransaction()
    {
        var (provider, recorder) = Build(polly: true);
        recorder.FailNested = true;

        await DispatchAsync(provider, new RootCommand(Scenario.NestedFailSwallowed));

        recorder.Observations.Count(o => o.Name == "nested").Should().Be(1);
    }

    [Fact]
    public async Task Polly_StillRetries_WithoutTransaction()
    {
        var (provider, recorder) = Build(polly: true, configure: o => o.ForMessage<NestedCommand>(TransactionPropagation.Suppress));
        recorder.FailNested = true;
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(new NestedCommand(), CancellationToken.None);

        recorder.Observations.Count(o => o.Name == "nested").Should().Be(4);
    }

    // ---- guards --------------------------------------------------------------------------------------

    [Fact]
    public async Task MissingTransactionProvider_FailsWithConfigurationException()
    {
        var (provider, _) = Build(registerProvider: false);

        var result = await DispatchAsync(provider, new RootCommand(Scenario.None));

        result.Should().BeLeft().Which.Should().BeOfType<TransactionConfigurationException>();
    }

    [Fact]
    public async Task MissingTransactionProvider_DoesNotAffectSupportsQuery()
    {
        var (provider, _) = Build(registerProvider: false);
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<IQueryDispatcher>().DispatchAsync(new SampleQuery(), CancellationToken.None);

        result.Should().BeRight();
    }

    [Fact]
    public async Task TransactionalMessage_WithoutTransactionalMessaging_FailsFast()
    {
        var (provider, recorder) = Build(transactional: false);
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(new RequiresNewCommand(), CancellationToken.None);

        result.Should().BeLeft().Which.Should().BeOfType<TransactionConfigurationException>();
        recorder.Observations.Should().BeEmpty();
    }

    [Fact]
    public async Task TransactionalHandler_WithoutTransactionalMessaging_FailsFast()
    {
        var (provider, recorder) = Build(transactional: false);
        using var scope = provider.CreateScope();

        var result = await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(new AttributedHandlerCommand(), CancellationToken.None);

        result.Should().BeLeft().Which.Should().BeOfType<TransactionConfigurationException>();
        recorder.Observations.Should().BeEmpty();
    }

    [Fact]
    public async Task WithoutTransactionalMessaging_AndWithoutAttributes_BehavesAsBefore()
    {
        var (provider, recorder) = Build(transactional: false);

        var result = await DispatchAsync(provider, new RootCommand(Scenario.Nested));

        result.Should().BeRight();
        recorder.Transactions.Should().BeEmpty();
        recorder.Observations.Select(o => o.Name).Should().Equal("root", "nested", "root-after");
    }

    [Fact]
    public async Task InboxOrderedOutsideTransaction_FailsFast_WhenRequireTransaction()
    {
        var (provider, _) = Build(misplacedInbox: true);

        var result = await DispatchAsync(provider, new RootCommand(Scenario.None));

        result.Should().BeLeft().Which.Should().BeOfType<TransactionConfigurationException>();
    }

    [Fact]
    public async Task InboxOrderedOutsideTransaction_IsAllowed_WhenRequireTransactionIsDisabled()
    {
        var (provider, _) = Build(misplacedInbox: true, inboxRequiresTransaction: false);

        var result = await DispatchAsync(provider, new RootCommand(Scenario.None));

        result.Should().BeRight();
    }

    [Fact]
    public async Task InboxAtDefaultStage_RunsInsideTransaction_RegardlessOfRegistrationOrder()
    {
        var (provider, recorder) = Build(inbox: true);

        var result = await DispatchAsync(provider, new RootCommand(Scenario.None));

        result.Should().BeRight();
        recorder.InboxSawActiveTransaction.Should().ContainSingle().Which.Should().BeTrue();
    }

    [Fact]
    public void AddTransactionalMessaging_IsIdempotent_AndAppliesConfigurationToOneOptionsInstance()
    {
        var services = new ServiceCollection();
        services.AddTransactionalMessaging(o => o.DefaultStoreKey = "a");
        services.AddTransactionalMessaging(o => o.DefaultIsolationLevel = IsolationLevel.Serializable);

        services.Count(d => d.ServiceType == typeof(TransactionalMessagingOptions)).Should().Be(1);
        var options = (TransactionalMessagingOptions)services.Single(d => d.ServiceType == typeof(TransactionalMessagingOptions)).ImplementationInstance!;
        options.DefaultStoreKey.Should().Be("a");
        options.DefaultIsolationLevel.Should().Be(IsolationLevel.Serializable);
        services.Count(d => d.ServiceType == typeof(MessageProcessingMiddlewareConfig)).Should().Be(2);
        services.Count(d => d.ServiceType == typeof(MessageProcessingHandlerMiddlewareConfig)).Should().Be(1);
    }

    [Fact]
    public async Task RetryUsesFreshScopesAndReplaysOnlyTheRoot()
    {
        var (provider, recorder) = Build(configure: EnableRetries);
        recorder.NestedTimeout = true;

        var result = await DispatchAsync(provider, new RootCommand(Scenario.Nested));

        result.Should().BeRight();
        recorder.Transactions.Select(t => t.State).Should().Equal(TransactionCompletionState.RolledBack, TransactionCompletionState.Committed);
        var roots = recorder.Observations.Where(o => o.Name == "root").ToArray();
        roots.Select(o => o.ScopeId).Should().HaveCount(2).And.OnlyHaveUniqueItems();
        roots[0].Context.Should().NotBeSameAs(roots[1].Context);
        recorder.Observations.Where(o => o.Name == "nested").Select(o => o.ScopeId).Should().Equal(roots.Select(o => o.ScopeId));
        recorder.ActiveWhenOpening.Should().Equal(false, false);
    }

    [Fact]
    public async Task BusinessFailureIsNeverRetried()
    {
        var (provider, recorder) = Build(configure: o =>
        {
            EnableRetries(o);
            o.Retry.ShouldRetry = (_, _) => true;
        });

        (await DispatchAsync(provider, new RootCommand(Scenario.Fail))).Should().BeLeft();
        recorder.Transactions.Should().ContainSingle();
    }

    [Fact]
    public async Task UncertainOutcomePreventsRetryEvenForTimeout()
    {
        var (provider, recorder) = Build(configure: EnableRetries);
        recorder.Uncertain = true;
        recorder.FirstFailure = new TimeoutException();

        (await DispatchAsync(provider, new RootCommand(Scenario.None))).Should().BeLeft().Which.Should().BeSameAs(recorder.FirstFailure);
        recorder.Transactions.Should().ContainSingle();
    }

    [Fact]
    public async Task CancellationStopsBackoff()
    {
        using var cancellation = new CancellationTokenSource();
        var (provider, recorder) = Build(configure: o =>
        {
            EnableRetries(o);
            o.Retry.BaseDelay = TimeSpan.FromSeconds(1);
            o.Retry.ShouldRetry = (_, _) =>
            {
                cancellation.Cancel();
                return true;
            };
        });
        recorder.FirstFailure = new IOException();
        using var scope = provider.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>()
            .DispatchAsync(new RootCommand(Scenario.None), cancellation.Token);

        result.Should().BeLeft().Which.Should().BeAssignableTo<OperationCanceledException>();
        recorder.Transactions.Should().ContainSingle();
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    public async Task RequiresNewHonorsProviderConcurrencyClassificationAndRetryLimit(bool retryConflicts, int attempts)
    {
        var (provider, recorder) = Build(configure: o =>
        {
            EnableRetries(o);
            o.Retry.MaxRetryAttempts = 2;
            o.Retry.RetryOnConcurrencyConflict = retryConflicts;
        });
        recorder.Conflict = true;

        (await DispatchAsync(provider, new RootCommand(Scenario.RequiresNew))).Should().BeRight();

        recorder.Single("root-after").TransactionId.Should().Be(recorder.Single("root").TransactionId);
        recorder.Transactions.First().State.Should().Be(TransactionCompletionState.Committed);
        recorder.Transactions.Skip(1).Should().HaveCount(attempts).And.OnlyContain(t => t.State == TransactionCompletionState.RolledBack);
        recorder.Observations.Where(o => o.Name == "requires-new").Select(o => o.ScopeId)
            .Should().HaveCount(attempts).And.OnlyHaveUniqueItems();
    }

    private static void EnableRetries(TransactionalMessagingOptions options)
    {
        options.DefaultRetryMode = TransactionRetryMode.Enabled;
        options.Retry.BaseDelay = TimeSpan.Zero;
        options.Retry.UseJitter = false;
    }

    // ---- harness -------------------------------------------------------------------------------------

    private static (ServiceProvider Provider, Recorder Recorder) Build(
        bool transactional = true,
        bool registerProvider = true,
        Action<TransactionalMessagingOptions>? configure = null,
        bool polly = false,
        bool customMiddleware = false,
        bool inbox = false,
        bool misplacedInbox = false,
        bool inboxRequiresTransaction = true,
        Action<EventProcessingOptions>? configureEvents = null)
    {
        var recorder = new Recorder();
        var services = new ServiceCollection();
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddSingleton(recorder);
        services.AddScoped<ScopeProbe>();
        services.AddMessages();
        services.AddCommands();
        services.AddQueries();

        if (inbox || misplacedInbox)
        {
            services.AddScoped<IMessageInbox, RecordingInbox>();
            services.AddInbox(o => o.RequireTransaction = inboxRequiresTransaction);
            if (misplacedInbox)
            {
                services.AddMessageProcessingMiddleware<InboxMessageProcessingMiddleware>(MessageProcessingStage.TransactionRetry);
            }
        }

        if (transactional)
        {
            services.AddTransactionalMessaging(configure);
        }

        services.AddEvents(o =>
        {
            o.ForEvent<ParallelEvent>(EventExecutionMode.Parallel);
            configureEvents?.Invoke(o);
        });

        if (registerProvider)
        {
            services.AddScoped<ITransactionProvider, FakeTransactionProvider>();
        }

        if (polly)
        {
            services.AddSingleton<IPollyMessageHandlingPolicyProvider, RetryThreeTimesPolicyProvider>();
            services.AddMessageProcessingHandlerMiddleware<PollyPolicyMessageProcessingMiddleware>(MessageProcessingHandlerStage.Resilience);
        }

        if (customMiddleware)
        {
            services.AddMessageProcessingMiddleware<RecordingCustomMiddleware>();
        }

        services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            foreach (var handler in new[]
            {
                typeof(RootCommandHandler), typeof(NestedCommandHandler), typeof(RequiresNewCommandHandler), typeof(SuppressCommandHandler),
                typeof(AttributedCommandHandler), typeof(SampleQueryHandler),
                typeof(SequentialHandlerA), typeof(SequentialHandlerB), typeof(SequentialHandlerC),
                typeof(ParallelHandler1), typeof(ParallelHandler2),
            })
            {
                o.Handlers.Add(handler);
            }
        });

        return (services.BuildServiceProvider(), recorder);
    }

    private static async Task<Either<Exception, Unit>> DispatchAsync(IServiceProvider provider, Command command)
    {
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, CancellationToken.None);
    }

    internal enum Scenario { None, Fail, Throw, Nested, NestedFailSwallowed, Query, RequiresNew, Suppress, SequentialEvent, SequentialEventTolerated, ParallelEvent }

    internal sealed record Observation(string Name, Guid ScopeId, bool IsActive, Guid? TransactionId, bool IsIsolated, IMessageContext Context);

    internal sealed class Recorder
    {
        private readonly object _gate = new();
        public List<Observation> Observations { get; } = [];
        public List<FakeTransaction> Transactions { get; } = [];
        public List<bool> ActiveWhenOpening { get; } = [];
        public List<bool> InboxSawActiveTransaction { get; } = [];
        public Either<Exception, Unit>? LastEventResult { get; set; }
        public bool FailNested { get; set; }
        public bool FailRequiresNew { get; set; }
        public bool FailSequentialC { get; set; }
        public bool CancelSequentialB { get; set; }
        public bool FailSequentialB { get; set; }
        public bool FailCheckpoint { get; set; }
        public Exception? FirstFailure { get; set; }
        public bool NestedTimeout { get; set; }
        public bool Uncertain { get; set; }
        public bool Conflict { get; set; }

        public void Record(string name, ScopeProbe probe, IMessageContext context)
        {
            var tx = context.GetTransactionContext();
            lock (_gate)
            {
                Observations.Add(new Observation(name, probe.Id, tx.IsActive, tx.CurrentTransaction?.TransactionId, context.IsIsolatedHandlerScope(), context));
            }
        }

        public Observation Single(string name) => Observations.Single(o => o.Name == name);

        public FakeTransaction Open(bool activeOnContext)
        {
            lock (_gate)
            {
                ActiveWhenOpening.Add(activeOnContext);
                var tx = new FakeTransaction(this);
                Transactions.Add(tx);
                return tx;
            }
        }
    }

    internal sealed class ScopeProbe
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    internal sealed class FakeTransaction(Recorder recorder) : ITransactionBoundary
    {
        public Guid TransactionId { get; } = Guid.NewGuid();
        public string? StoreKey { get; init; }
        public IsolationLevel? IsolationLevel { get; init; }
        public bool IsRollbackOnly { get; private set; }
        public Exception? RollbackReason { get; private set; }
        public TransactionCompletionState State { get; set; } = TransactionCompletionState.Active;
        public int Checkpoints { get; private set; }

        public void MarkRollbackOnly(Exception? reason = null)
        {
            if (!IsRollbackOnly)
            {
                IsRollbackOnly = true;
                RollbackReason = reason;
            }
        }

        public Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default)
        {
            Checkpoints++;
            if (recorder.FailCheckpoint)
            {
                var error = new InvalidOperationException("checkpoint failed");
                MarkRollbackOnly(error);
                return Task.FromResult(Either<Exception, Unit>.Left(error));
            }

            return Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
        }
    }

    /// <summary>Commits on <c>Right</c> and a clean transaction, otherwise rolls back; no AbortOnly translation of its own.</summary>
    internal sealed class FakeTransactionProvider(Recorder recorder, IMessageContextAccessor accessor, TransactionalMessagingOptions? settings = null) : ITransactionProvider
    {
        public async Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(
            TransactionOptions options,
            Func<ITransactionBoundary, CancellationToken, Task<Either<Exception, TResult>>> action,
            CancellationToken cancellationToken = default)
        {
            var tx = recorder.Open(accessor.MessageContext?.GetTransactionContext().IsActive ?? false);
            var result = await action(tx, cancellationToken);
            if (recorder.Uncertain)
            {
                tx.State = TransactionCompletionState.CommitOutcomeUncertain;
                return result;
            }
            tx.State = result.IsRight && !tx.IsRollbackOnly ? TransactionCompletionState.Committed : TransactionCompletionState.RolledBack;
            return result;
        }

        public bool IsTransientFailure(Exception exception, TransactionCompletionState completionState)
            => completionState == TransactionCompletionState.RolledBack && exception is DBConcurrencyException
                && settings?.Retry.RetryOnConcurrencyConflict == true;
    }

    internal sealed class RetryThreeTimesPolicyProvider : IPollyMessageHandlingPolicyProvider
    {
        public IAsyncPolicy<Either<Exception, object>> For(IMessageHandler handler, IMessage message, IMessageContext context)
            => Policy<Either<Exception, object>>.HandleResult(r => r.IsLeft).RetryAsync(3);
    }

    internal sealed class RecordingCustomMiddleware(Recorder recorder, ScopeProbe probe) : IMessageProcessingMiddleware
    {
        public Task<Either<Exception, object>> ExecuteAsync(IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
        {
            recorder.Record($"custom:{message.GetType().Name}", probe, context);
            return next();
        }
    }

    internal sealed class RecordingInbox(Recorder recorder) : IMessageInbox
    {
        public Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
        {
            recorder.InboxSawActiveTransaction.Add(context.GetTransactionContext().IsActive);
            return Task.FromResult(Either<Exception, bool>.Right(false));
        }

        public Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(Either<Exception, bool>.Right(false));

        public Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));

        public Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
    }

    // ---- messages & handlers -------------------------------------------------------------------------

    internal record RootCommand(Scenario Scenario) : Command;
    internal record NestedCommand : Command;
    [Transactional(TransactionPropagation.RequiresNew)]
    internal record RequiresNewCommand : Command;
    [Transactional(TransactionPropagation.Suppress)]
    internal record SuppressCommand : Command;
    internal record AttributedHandlerCommand : Command;
    internal record SampleQuery : Query<int>;
    internal record SequentialEvent : Event;
    internal record ParallelEvent : Event;

    internal sealed class RootCommandHandler(
        Recorder recorder, ScopeProbe probe, ICommandDispatcher commands, IQueryDispatcher queries, IEventPublisher events, IMessageContextAccessor accessor)
        : ICommandHandler<RootCommand>
    {
        public async Task<Either<Exception, Unit>> HandleAsync(RootCommand message, IMessageContext context, CancellationToken cancellationToken)
        {
            context.Headers.CorrelationId = "corr-root";
            recorder.Record("root", probe, context);
            if (recorder.Transactions.Count == 1 && recorder.FirstFailure is { } failure)
            {
                return failure;
            }

            Either<Exception, Unit> outcome = Unit.Default;
            switch (message.Scenario)
            {
                case Scenario.Fail:
                    return new InvalidOperationException("root failed");
                case Scenario.Throw:
                    throw new InvalidOperationException("root threw");
                case Scenario.Nested:
                    outcome = await commands.DispatchAsync(new NestedCommand(), cancellationToken);
                    break;
                case Scenario.NestedFailSwallowed:
                    recorder.FailNested = true;
                    await commands.DispatchAsync(new NestedCommand(), cancellationToken); // deliberately ignored
                    break;
                case Scenario.Query:
                    outcome = (await queries.DispatchAsync(new SampleQuery(), cancellationToken)).Map(_ => Unit.Default);
                    break;
                case Scenario.RequiresNew:
                    await commands.DispatchAsync(new RequiresNewCommand(), cancellationToken); // independent outcome
                    break;
                case Scenario.Suppress:
                    outcome = await commands.DispatchAsync(new SuppressCommand(), cancellationToken);
                    break;
                case Scenario.SequentialEvent:
                    outcome = await events.PublishAsync(new SequentialEvent(), cancellationToken);
                    break;
                case Scenario.SequentialEventTolerated:
                    recorder.LastEventResult = await events.PublishAsync(new SequentialEvent(), cancellationToken); // publisher tolerates the outcome
                    break;
                case Scenario.ParallelEvent:
                    outcome = await events.PublishAsync(new ParallelEvent(), cancellationToken);
                    recorder.LastEventResult = outcome;
                    break;
            }

            recorder.Record("root-after", probe, accessor.MessageContext!);
            return outcome;
        }
    }

    internal sealed class NestedCommandHandler(Recorder recorder, ScopeProbe probe) : ICommandHandler<NestedCommand>
    {
        public Task<Either<Exception, Unit>> HandleAsync(NestedCommand message, IMessageContext context, CancellationToken cancellationToken)
        {
            recorder.Record("nested", probe, context);
            if (recorder.NestedTimeout && recorder.Transactions.Count == 1)
            {
                return Task.FromResult(Either<Exception, Unit>.Left(new TimeoutException()));
            }
            return Task.FromResult(recorder.FailNested
                ? Either<Exception, Unit>.Left(new InvalidOperationException("nested failed"))
                : Either<Exception, Unit>.Right(Unit.Default));
        }
    }

    internal sealed class RequiresNewCommandHandler(Recorder recorder, ScopeProbe probe) : ICommandHandler<RequiresNewCommand>
    {
        public Task<Either<Exception, Unit>> HandleAsync(RequiresNewCommand message, IMessageContext context, CancellationToken cancellationToken)
        {
            recorder.Record("requires-new", probe, context);
            if (recorder.Conflict)
            {
                return Task.FromResult(Either<Exception, Unit>.Left(new DBConcurrencyException()));
            }
            return Task.FromResult(recorder.FailRequiresNew
                ? Either<Exception, Unit>.Left(new InvalidOperationException("requires-new failed"))
                : Either<Exception, Unit>.Right(Unit.Default));
        }
    }

    internal sealed class SuppressCommandHandler(Recorder recorder, ScopeProbe probe) : ICommandHandler<SuppressCommand>
    {
        public Task<Either<Exception, Unit>> HandleAsync(SuppressCommand message, IMessageContext context, CancellationToken cancellationToken)
        {
            recorder.Record("suppress", probe, context);
            return Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
        }
    }

    [Transactional(TransactionPropagation.Required)]
    internal sealed class AttributedCommandHandler(Recorder recorder, ScopeProbe probe) : ICommandHandler<AttributedHandlerCommand>
    {
        public Task<Either<Exception, Unit>> HandleAsync(AttributedHandlerCommand message, IMessageContext context, CancellationToken cancellationToken)
        {
            recorder.Record("attributed", probe, context);
            return Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
        }
    }

    internal sealed class SampleQueryHandler(Recorder recorder, ScopeProbe probe) : IQueryHandler<SampleQuery, int>
    {
        public Task<Either<Exception, int>> HandleAsync(SampleQuery query, IMessageContext context, CancellationToken cancellationToken)
        {
            recorder.Record("query", probe, context);
            return Task.FromResult(Either<Exception, int>.Right(42));
        }
    }

    internal sealed class SequentialHandlerA(Recorder recorder, ScopeProbe probe) : IEventHandler<SequentialEvent>
    {
        public Task<Either<Exception, Unit>> HandleAsync(SequentialEvent message, IMessageContext context, CancellationToken cancellationToken)
        {
            recorder.Record("seq-a", probe, context);
            return Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
        }
    }

    internal sealed class SequentialHandlerB(Recorder recorder, ScopeProbe probe) : IEventHandler<SequentialEvent>
    {
        public Task<Either<Exception, Unit>> HandleAsync(SequentialEvent message, IMessageContext context, CancellationToken cancellationToken)
        {
            recorder.Record("seq-b", probe, context);
            return Task.FromResult(recorder.CancelSequentialB
                ? Either<Exception, Unit>.Left(new OperationCanceledException())
                : recorder.FailSequentialB
                ? Either<Exception, Unit>.Left(new InvalidOperationException("seq-b failed"))
                : Either<Exception, Unit>.Right(Unit.Default));
        }
    }

    internal sealed class SequentialHandlerC(Recorder recorder, ScopeProbe probe) : IEventHandler<SequentialEvent>
    {
        public Task<Either<Exception, Unit>> HandleAsync(SequentialEvent message, IMessageContext context, CancellationToken cancellationToken)
        {
            recorder.Record("seq-c", probe, context);
            return Task.FromResult(recorder.FailSequentialC
                ? Either<Exception, Unit>.Left(new InvalidOperationException("seq-c failed"))
                : Either<Exception, Unit>.Right(Unit.Default));
        }
    }

    internal sealed class ParallelHandler1(Recorder recorder, ScopeProbe probe) : IEventHandler<ParallelEvent>
    {
        public async Task<Either<Exception, Unit>> HandleAsync(ParallelEvent message, IMessageContext context, CancellationToken cancellationToken)
        {
            await Task.Yield();
            recorder.Record("par-1", probe, context);
            return Unit.Default;
        }
    }

    internal sealed class ParallelHandler2(Recorder recorder, ScopeProbe probe) : IEventHandler<ParallelEvent>
    {
        public async Task<Either<Exception, Unit>> HandleAsync(ParallelEvent message, IMessageContext context, CancellationToken cancellationToken)
        {
            await Task.Yield();
            recorder.Record("par-2", probe, context);
            return Unit.Default;
        }
    }
}
