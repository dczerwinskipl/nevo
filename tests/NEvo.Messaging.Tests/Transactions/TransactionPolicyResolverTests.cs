using LanguageExt;
using System.Data;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.Tests.Transactions;

public class TransactionPolicyResolverTests
{
    public record PlainMessage : Message;
    public record CommandLikeMessage : Message;
    public record SeqEvent : Event;
    public record ParEvent : Event;

    [Transactional(TransactionPropagation.RequiresNew, IsolationLevel = IsolationLevel.Serializable, StoreKey = "A")]
    public record AttributedMessage : Message;

    [Transactional(TransactionPropagation.Required)]
    public record RequiredAttrMessage : Message;

    [Transactional(TransactionPropagation.Supports)]
    public record SupportsAttrMessage : Message;

    [Transactional(TransactionPropagation.Required)]
    public record ParRequiredEvent : Event;

    [Transactional(TransactionPropagation.RequiresNew)]
    public record ParRequiresNewEvent : Event;

    [Transactional(TransactionPropagation.Suppress)]
    public class SuppressHandler { }

    [Transactional(TransactionPropagation.Supports)]
    public class SupportsHandler { }

    [Transactional(TransactionPropagation.Required, Retry = TransactionRetryMode.Enabled)]
    public class RetryCommandHandler { }

    [Transactional(TransactionPropagation.Required, Retry = TransactionRetryMode.Enabled)]
    public class RetryEventHandler : IEventHandler<SeqEvent>
    {
        public Task<Either<Exception, Unit>> HandleAsync(SeqEvent message, IMessageContext messageContext, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    [Transactional(TransactionPropagation.RequiresNew)]
    public class RequiresNewHandler { }

    [Transactional(TransactionPropagation.Required)]
    public class RequiredHandler { }

    [Transactional(TransactionPropagation.Required, IsolationLevel = IsolationLevel.Serializable)]
    public class SerializableHandler { }

    [Transactional(TransactionPropagation.Required, StoreKey = "B")]
    public class StoreBHandler { }

    public class PlainHandler { }

    [Transactional(TransactionPropagation.Required, IsolationLevel = IsolationLevel.ReadCommitted)]
    public class ReadCommittedHandler { }

    [Transactional(TransactionPropagation.Required, StoreKey = "C")]
    public class StoreCHandler { }

    [Transactional(TransactionPropagation.Required, Retry = TransactionRetryMode.Disabled)]
    public class RetryDisabledCommandHandler { }

    [Transactional(TransactionPropagation.Required, IsolationLevel = IsolationLevel.Serializable, StoreKey = "A", Retry = TransactionRetryMode.Enabled)]
    public record FullyExplicitAttrMessage : Message;

    [Transactional(TransactionPropagation.Required, Retry = TransactionRetryMode.Disabled)]
    public record RetryDisabledAttrMessage : Message;

    [Transactional(TransactionPropagation.Required, Retry = TransactionRetryMode.Enabled)]
    public record RetryEnabledAttrMessage : Message;

    private sealed class RetryContributor(TransactionRetryMode mode) : IMessageTransactionPolicyContributor
    {
        public bool TryGetDefaultPolicy(IMessage message, EventExecutionMode? m, out TransactionPolicy policy)
        {
            policy = new TransactionPolicy(TransactionPropagation.Required, RetryMode: mode);
            return message is CommandLikeMessage or RetryEnabledAttrMessage;
        }
    }

    public class PlainEventHandler : IEventHandler<SeqEvent>
    {
        public Task<Either<Exception, Unit>> HandleAsync(SeqEvent message, IMessageContext messageContext, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class CommandContributor : IMessageTransactionPolicyContributor
    {
        public bool TryGetDefaultPolicy(IMessage message, EventExecutionMode? mode, out TransactionPolicy policy)
        {
            policy = new TransactionPolicy(TransactionPropagation.Required);
            return message is CommandLikeMessage;
        }
    }

    private sealed class Boundary(IsolationLevel? isolation = null, string? storeKey = null) : ITransactionBoundary
    {
        public Guid TransactionId { get; } = Guid.NewGuid();
        public string? StoreKey { get; } = storeKey;
        public IsolationLevel? IsolationLevel { get; } = isolation;
        public bool IsRollbackOnly => false;
        public Exception? RollbackReason => null;
        public TransactionCompletionState State => TransactionCompletionState.Active;
        public void MarkRollbackOnly(Exception? reason = null) { }
        public Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }

    private static TransactionPolicyResolver Create(Action<TransactionalMessagingOptions>? configure = null, IMessageTransactionPolicyContributor? contributor = null)
    {
        var options = new TransactionalMessagingOptions();
        configure?.Invoke(options);
        return new TransactionPolicyResolver(options, [contributor ?? new CommandContributor()]);
    }

    private static TransactionPolicy Right(Either<Exception, TransactionPolicy> result)
        => result.Match(r => r, e => throw new Xunit.Sdk.XunitException($"Unexpected Left: {e}"));

    private static Exception Left(Either<Exception, TransactionPolicy> result)
        => result.Match(r => throw new Xunit.Sdk.XunitException($"Unexpected Right: {r}"), e => e);

    [Fact]
    public void Message_Command_ViaContributor_IsRequired()
        => Right(Create().ResolveMessagePolicy(new CommandLikeMessage(), null)).Propagation.Should().Be(TransactionPropagation.Required);

    [Fact]
    public void Message_Other_UsesDefaultMessagePropagation()
        => Right(Create().ResolveMessagePolicy(new PlainMessage(), null)).Propagation.Should().Be(TransactionPropagation.Supports);

    [Fact]
    public void Message_SequentialEvent_IsRequired()
        => Right(Create().ResolveMessagePolicy(new SeqEvent(), EventExecutionMode.Sequential)).Propagation.Should().Be(TransactionPropagation.Required);

    [Fact]
    public void Message_ParallelEvent_IsSuppress()
        => Right(Create().ResolveMessagePolicy(new ParEvent(), EventExecutionMode.Parallel)).Propagation.Should().Be(TransactionPropagation.Suppress);

    [Fact]
    public void Message_DiRule_OverridesCategoryDefault()
    {
        var policy = Right(Create(o => o.ForMessage<CommandLikeMessage>(TransactionPropagation.Suppress)).ResolveMessagePolicy(new CommandLikeMessage(), null));
        policy.Propagation.Should().Be(TransactionPropagation.Suppress);
    }

    [Fact]
    public void Message_Attribute_OverridesDiRule()
    {
        var policy = Right(Create(o => o.ForMessage<AttributedMessage>(TransactionPropagation.Required)).ResolveMessagePolicy(new AttributedMessage(), null));
        policy.Should().Be(new TransactionPolicy(TransactionPropagation.RequiresNew, IsolationLevel.Serializable, "A", TransactionRetryMode.Disabled));
    }

    [Fact]
    public void Message_Defaults_FlowIntoPolicy()
    {
        var policy = Right(Create(o => { o.DefaultIsolationLevel = IsolationLevel.ReadCommitted; o.DefaultStoreKey = "D"; o.DefaultRetryMode = TransactionRetryMode.Enabled; })
            .ResolveMessagePolicy(new CommandLikeMessage(), null));
        policy.Should().Be(new TransactionPolicy(TransactionPropagation.Required, IsolationLevel.ReadCommitted, "D", TransactionRetryMode.Enabled));
    }

    [Fact]
    public void SingleHandler_Attribute_OverridesMessageDefault()
    {
        var policy = Right(Create().ResolveMessagePolicy(new CommandLikeMessage(), null, typeof(SuppressHandler)));
        policy.Propagation.Should().Be(TransactionPropagation.Suppress);
    }

    [Fact]
    public void SingleHandler_DiRule_Applies()
    {
        var policy = Right(Create(o => o.ForHandler<PlainHandler>(TransactionPropagation.RequiresNew)).ResolveMessagePolicy(new CommandLikeMessage(), null, typeof(PlainHandler)));
        policy.Propagation.Should().Be(TransactionPropagation.RequiresNew);
    }

    [Fact]
    public void SingleHandler_RetryEnabledOnCommandHandler_IsAllowed()
    {
        var policy = Right(Create().ResolveMessagePolicy(new CommandLikeMessage(), null, typeof(RetryCommandHandler)));
        policy.RetryMode.Should().Be(TransactionRetryMode.Enabled);
    }

    [Fact]
    public void Conflict_MessageAndHandlerAttributes_Propagation_FailsConfiguration()
        => Left(Create().ResolveMessagePolicy(new RequiredAttrMessage(), null, typeof(SupportsHandler))).Should().BeOfType<TransactionConfigurationException>();

    [Fact]
    public void Conflict_MessageAndHandlerAttributes_IsolationLevel_BothExplicitDifferent_NamesProperty()
        => Left(Create().ResolveMessagePolicy(new FullyExplicitAttrMessage(), null, typeof(ReadCommittedHandler)))
            .Should().BeOfType<TransactionConfigurationException>().Which.Message.Should().Contain("IsolationLevel");

    [Fact]
    public void Conflict_MessageAndHandlerAttributes_StoreKey_BothExplicitDifferent_NamesProperty()
        => Left(Create().ResolveMessagePolicy(new FullyExplicitAttrMessage(), null, typeof(StoreCHandler)))
            .Should().BeOfType<TransactionConfigurationException>().Which.Message.Should().Contain("StoreKey");

    [Fact]
    public void Conflict_MessageAndHandlerAttributes_Retry_BothExplicitDifferent_NamesProperty()
        => Left(Create().ResolveMessagePolicy(new FullyExplicitAttrMessage(), null, typeof(RetryDisabledCommandHandler)))
            .Should().BeOfType<TransactionConfigurationException>().Which.Message.Should().Contain("Retry");

    [Fact]
    public void Merge_UnspecifiedIsolation_TakesExplicitSide()
        => Right(Create().ResolveMessagePolicy(new RequiredAttrMessage(), null, typeof(SerializableHandler))).IsolationLevel.Should().Be(IsolationLevel.Serializable);

    [Fact]
    public void Merge_NullStoreKey_TakesExplicitSide()
        => Right(Create().ResolveMessagePolicy(new RequiredAttrMessage(), null, typeof(StoreBHandler))).StoreKey.Should().Be("B");

    [Fact]
    public void Merge_DefaultRetry_TakesExplicitSide()
        => Right(Create().ResolveMessagePolicy(new RequiredAttrMessage(), null, typeof(RetryCommandHandler))).RetryMode.Should().Be(TransactionRetryMode.Enabled);

    [Fact]
    public void Merge_MessageExplicit_HandlerUnspecified_KeepsMessageValues()
    {
        var policy = Right(Create().ResolveMessagePolicy(new FullyExplicitAttrMessage(), null, typeof(RequiredHandler)));
        policy.Should().Be(new TransactionPolicy(TransactionPropagation.Required, IsolationLevel.Serializable, "A", TransactionRetryMode.Enabled));
    }

    [Fact]
    public void Retry_ContributorExplicitDisabled_OverridesDefaultRetryModeEnabled()
        => Right(Create(o => o.DefaultRetryMode = TransactionRetryMode.Enabled, new RetryContributor(TransactionRetryMode.Disabled))
            .ResolveMessagePolicy(new CommandLikeMessage(), null)).RetryMode.Should().Be(TransactionRetryMode.Disabled);

    [Fact]
    public void Retry_AttributeEnabled_OverridesContributorDisabled()
        => Right(Create(null, new RetryContributor(TransactionRetryMode.Disabled)).ResolveMessagePolicy(new RetryEnabledAttrMessage(), null))
            .RetryMode.Should().Be(TransactionRetryMode.Enabled);

    [Fact]
    public void Retry_AttributeDisabled_OverridesDefaultRetryModeEnabled()
        => Right(Create(o => o.DefaultRetryMode = TransactionRetryMode.Enabled).ResolveMessagePolicy(new RetryDisabledAttrMessage(), null))
            .RetryMode.Should().Be(TransactionRetryMode.Disabled);

    [Fact]
    public void Retry_AllUnspecified_FallsBackToDefaultRetryMode()
    {
        Right(Create(o => o.DefaultRetryMode = TransactionRetryMode.Enabled, new RetryContributor(TransactionRetryMode.Default))
            .ResolveMessagePolicy(new CommandLikeMessage(), null)).RetryMode.Should().Be(TransactionRetryMode.Enabled);
        Right(Create().ResolveMessagePolicy(new CommandLikeMessage(), null)).RetryMode.Should().Be(TransactionRetryMode.Disabled);
    }

    [Fact]
    public void ResolvedPolicy_NeverCarriesDefaultRetry()
    {
        Right(Create().ResolveMessagePolicy(new PlainMessage(), null)).RetryMode.Should().NotBe(TransactionRetryMode.Default);
        Right(Create().ResolveHandlerPolicy(typeof(PlainHandler), EventExecutionMode.Sequential)).RetryMode.Should().NotBe(TransactionRetryMode.Default);
    }

    [Fact]
    public void TransactionExecutionContext_IsRemoved_TheEngineScopeTreeIsTheOnlyHolder()
        => typeof(TransactionalAttribute).Assembly.GetType("NEvo.Messaging.Transactions.TransactionExecutionContext").Should().BeNull();

    [Fact]
    public void SequentialHandler_Baseline_IsSupports_EvenWhenDefaultSequentialEventPropagationIsRequired()
        => Right(Create(o => o.DefaultSequentialEventPropagation = TransactionPropagation.Required).ResolveHandlerPolicy(typeof(PlainHandler), EventExecutionMode.Sequential))
            .Propagation.Should().Be(TransactionPropagation.Supports);

    [Fact]
    public void SequentialHandler_Baseline_JoinsActiveEventTransaction()
        => Right(Create().ResolveHandlerPolicy(typeof(PlainHandler), EventExecutionMode.Sequential, activeTransaction: new Boundary()))
            .Propagation.Should().Be(TransactionPropagation.Supports);

    [Fact]
    public void SequentialHandler_DiRuleSuppress_OverridesBaseline()
        => Right(Create(o => o.ForHandler<PlainHandler>(TransactionPropagation.Suppress)).ResolveHandlerPolicy(typeof(PlainHandler), EventExecutionMode.Sequential))
            .Propagation.Should().Be(TransactionPropagation.Suppress);

    [Fact]
    public void NoConflict_WhenAttributesIdentical()
        => Right(Create().ResolveMessagePolicy(new RequiredAttrMessage(), null, typeof(RequiredHandler))).Propagation.Should().Be(TransactionPropagation.Required);

    [Fact]
    public void EventHandler_RetryEnabled_FailsConfiguration_AtHandlerBoundary()
        => Left(Create().ResolveHandlerPolicy(typeof(RetryEventHandler), EventExecutionMode.Sequential)).Should().BeOfType<TransactionConfigurationException>();

    [Fact]
    public void EventHandler_RetryEnabled_FailsConfiguration_Parallel()
        => Left(Create().ResolveHandlerPolicy(typeof(RetryEventHandler), EventExecutionMode.Parallel)).Should().BeOfType<TransactionConfigurationException>();

    [Fact]
    public void ParallelEvent_MessageLevelRequired_FailsGuarantee()
        => Left(Create().ResolveMessagePolicy(new ParRequiredEvent(), EventExecutionMode.Parallel)).Should().BeOfType<TransactionGuaranteeException>();

    [Fact]
    public void ParallelEvent_MessageLevelSupportsDiRule_FailsGuarantee()
        => Left(Create(o => o.ForMessage<ParEvent>(TransactionPropagation.Supports)).ResolveMessagePolicy(new ParEvent(), EventExecutionMode.Parallel))
            .Should().BeOfType<TransactionGuaranteeException>();

    [Fact]
    public void ParallelEvent_RequiresNew_IsValid()
        => Right(Create().ResolveMessagePolicy(new ParRequiresNewEvent(), EventExecutionMode.Parallel)).Propagation.Should().Be(TransactionPropagation.RequiresNew);

    [Fact]
    public void ParallelHandler_Default_IsSuppress()
        => Right(Create().ResolveHandlerPolicy(typeof(PlainHandler), EventExecutionMode.Parallel)).Propagation.Should().Be(TransactionPropagation.Suppress);

    [Fact]
    public void ParallelHandler_ConfiguredDefaultRequiresNew_IsApplied()
        => Right(Create(o => o.DefaultParallelEventHandlerPropagation = TransactionPropagation.RequiresNew).ResolveHandlerPolicy(typeof(PlainHandler), EventExecutionMode.Parallel))
            .Propagation.Should().Be(TransactionPropagation.RequiresNew);

    [Fact]
    public void ParallelHandler_AttributeRequired_FailsGuarantee()
        => Left(Create().ResolveHandlerPolicy(typeof(RequiredHandler), EventExecutionMode.Parallel)).Should().BeOfType<TransactionGuaranteeException>();

    [Fact]
    public void ParallelHandler_DiRuleSupports_FailsGuarantee()
        => Left(Create(o => o.ForHandler<PlainHandler>(TransactionPropagation.Supports)).ResolveHandlerPolicy(typeof(PlainHandler), EventExecutionMode.Parallel))
            .Should().BeOfType<TransactionGuaranteeException>();

    [Fact]
    public void SequentialHandler_Default_IsSupports()
        => Right(Create().ResolveHandlerPolicy(typeof(PlainHandler), EventExecutionMode.Sequential)).Propagation.Should().Be(TransactionPropagation.Supports);

    [Fact]
    public void SequentialHandler_RequiresNewAttribute_IsValid()
        => Right(Create().ResolveHandlerPolicy(typeof(RequiresNewHandler), EventExecutionMode.Sequential)).Propagation.Should().Be(TransactionPropagation.RequiresNew);

    [Fact]
    public void SequentialHandler_SuppressAttribute_IsValid()
        => Right(Create().ResolveHandlerPolicy(typeof(SuppressHandler), EventExecutionMode.Sequential)).Propagation.Should().Be(TransactionPropagation.Suppress);

    [Fact]
    public void Join_ExplicitIsolationMismatch_FailsGuarantee()
        => Left(Create().ResolveMessagePolicy(new CommandLikeMessage(), null, typeof(SerializableHandler), activeTransaction: new Boundary(IsolationLevel.ReadCommitted)))
            .Should().BeOfType<TransactionGuaranteeException>();

    [Fact]
    public void Join_ExplicitIsolationMatch_Succeeds()
        => Right(Create().ResolveMessagePolicy(new CommandLikeMessage(), null, typeof(SerializableHandler), activeTransaction: new Boundary(IsolationLevel.Serializable)))
            .IsolationLevel.Should().Be(IsolationLevel.Serializable);

    [Fact]
    public void Join_UnspecifiedIsolation_InheritsActive()
    {
        var policy = Right(Create(o => o.DefaultIsolationLevel = IsolationLevel.ReadUncommitted)
            .ResolveMessagePolicy(new CommandLikeMessage(), null, activeTransaction: new Boundary(IsolationLevel.Snapshot, "S")));
        policy.IsolationLevel.Should().Be(IsolationLevel.Snapshot);
        policy.StoreKey.Should().Be("S");
    }

    [Fact]
    public void Join_ExplicitIsolation_ActiveProviderDefault_FailsGuarantee()
        => Left(Create().ResolveMessagePolicy(new CommandLikeMessage(), null, typeof(SerializableHandler), activeTransaction: new Boundary(isolation: null)))
            .Should().BeOfType<TransactionGuaranteeException>();

    [Fact]
    public void EventHandler_RetryEnabledViaDiRule_FailsConfiguration()
        => Left(Create(o => o.ForHandler<PlainEventHandler>(TransactionPropagation.Required, retryMode: TransactionRetryMode.Enabled))
            .ResolveHandlerPolicy(typeof(PlainEventHandler), EventExecutionMode.Sequential)).Should().BeOfType<TransactionConfigurationException>();

    [Fact]
    public void SingleEventHandler_RetryEnabledViaDiRule_FailsConfiguration()
        => Left(Create(o => o.ForHandler<PlainEventHandler>(TransactionPropagation.Required, retryMode: TransactionRetryMode.Enabled))
            .ResolveMessagePolicy(new SeqEvent(), EventExecutionMode.Sequential, typeof(PlainEventHandler))).Should().BeOfType<TransactionConfigurationException>();

    [Fact]
    public void HandlerBoundary_RetryAlwaysDisabled()
        => Right(Create(o => o.DefaultRetryMode = TransactionRetryMode.Enabled).ResolveHandlerPolicy(typeof(PlainHandler), EventExecutionMode.Sequential))
            .RetryMode.Should().Be(TransactionRetryMode.Disabled);

    [Fact]
    public void Join_StoreKeyMismatch_FailsGuarantee()
        => Left(Create().ResolveMessagePolicy(new CommandLikeMessage(), null, typeof(StoreBHandler), activeTransaction: new Boundary(storeKey: "A")))
            .Should().BeOfType<TransactionGuaranteeException>();

    [Fact]
    public void RequiresNew_DoesNotJoin_NoMismatchFailure()
        => Right(Create().ResolveMessagePolicy(new AttributedMessage(), null, activeTransaction: new Boundary(IsolationLevel.ReadCommitted, "other")))
            .Propagation.Should().Be(TransactionPropagation.RequiresNew);

    [Fact]
    public void Handler_Join_IsolationMismatch_FailsGuarantee()
        => Left(Create().ResolveHandlerPolicy(typeof(SerializableHandler), EventExecutionMode.Sequential, activeTransaction: new Boundary(IsolationLevel.ReadCommitted)))
            .Should().BeOfType<TransactionGuaranteeException>();

    [Fact]
    public void Metadata_IsCachedPerType()
        => TransactionalMetadata.Get(typeof(RequiredHandler)).Should().BeSameAs(TransactionalMetadata.Get(typeof(RequiredHandler)));
}

public class TransactionContextTests
{
    [Fact]
    public void GetTransactionContext_WithoutTransaction_IsNonNullAndInactive()
    {
        var context = new MessageContext(new Dictionary<string, string>(), new Mock<IServiceProvider>().Object);
        var tx = context.GetTransactionContext();
        tx.Should().NotBeNull();
        tx.IsActive.Should().BeFalse();
        tx.IsRollbackOnly.Should().BeFalse();
        tx.MarkRollbackOnly(new Exception());
    }

    [Fact]
    public void ChildContext_DoesNotInheritTransaction()
    {
        var context = new MessageContext(new Dictionary<string, string>(), new Mock<IServiceProvider>().Object);
        var boundary = new Mock<ITransactionBoundary>();
        using var ambient = AmbientTransactionTestSupport.Attach(context, boundary.Object);
        context.GetTransactionContext().IsActive.Should().BeTrue();

        var child = context.CreateChildContext(new Mock<IServiceProvider>().Object);
        child.GetTransactionContext().IsActive.Should().BeFalse();
    }

    [Fact]
    public void Extensions_GetOrAdd_ReturnsSameInstance_AndTryGetFinds()
    {
        var options = new TransactionalMessagingOptions();
        options.TryGetExtension<List<int>>(out _).Should().BeFalse();
        var a = options.GetOrAddExtension<List<int>>();
        options.GetOrAddExtension<List<int>>().Should().BeSameAs(a);
        options.TryGetExtension<List<int>>(out var found).Should().BeTrue();
        found.Should().BeSameAs(a);
    }

    [Fact]
    public void Attribute_EffectiveIsolation_NullWhenUnspecified()
    {
        new TransactionalAttribute().GetEffectiveIsolationLevel().Should().BeNull();
        new TransactionalAttribute { IsolationLevel = IsolationLevel.Snapshot }.GetEffectiveIsolationLevel().Should().Be(IsolationLevel.Snapshot);
    }
}
