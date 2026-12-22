using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;
using AuthPermissionDenied = NEvo.Authorization.PermissionDeniedException;

namespace NEvo.Messaging.Authorization.Tests;

public class MessageAuthorizationPipelineTests
{
    // ---- requirements and lazy resolution -----------------------------------------------------------

    [Fact]
    public async Task NoRequirements_NeverContactsTheProvider_EvenWhenItIsDown()
    {
        using var harness = new PipelineHarness();
        harness.Provider.Down = true;

        var result = await harness.DispatchAsync(new NoRequirementCommand());

        result.Should().BeRight();
        harness.Provider.Calls.Should().Be(0);
        harness.Recorder.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.Committed);
    }

    [Fact]
    public async Task NoRequirements_WithoutIdentity_StillRuns_AndFeatureHoldsNone()
    {
        using var harness = new PipelineHarness();
        harness.Identity.Identity = null;

        var result = await harness.DispatchAsync(new NoRequirementCommand());

        result.Should().BeRight();
        harness.Recorder.FeatureIdentities["no-requirement"].IsNone.Should().BeTrue();
    }

    [Fact]
    public async Task Requirement_WithoutIdentity_Fails_WithIdentityUnavailable()
    {
        using var harness = new PipelineHarness();
        harness.Identity.Identity = null;

        var result = await harness.DispatchAsync(new ReadCommand());

        result.Should().BeLeft().Which.Should().BeOfType<IdentityUnavailableException>();
        harness.Recorder.Handled.Should().BeEmpty();
        harness.Provider.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Requirement_ResolvesOnFirstNeed_AndAppliesGrantById()
    {
        using var harness = new PipelineHarness();
        harness.Provider.Grants.Add(harness.Grant<ReadOrders>());

        var result = await harness.DispatchAsync(new ReadCommand());

        result.Should().BeRight();
        harness.Provider.Calls.Should().Be(1);
        harness.Recorder.Handled.Should().Equal("read");
    }

    [Fact]
    public async Task Requirement_Denied_RollsBackMessageTransaction_AndInboxRow_AndIsNotRetried()
    {
        using var harness = new PipelineHarness(retries: true);
        harness.Provider.Grants.Add(harness.Grant<ApproveOrders>(Companies.A)); // grants another permission only

        var result = await harness.DispatchAsync(new ReadCommand());

        result.Should().BeLeft().Which.Should().BeOfType<AuthPermissionDenied>().Which.Permission.Should().Be(ReadOrders.Descriptor.Id);
        harness.Recorder.Handled.Should().BeEmpty();
        harness.Recorder.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.RolledBack);
        harness.Recorder.InboxRegistered.Should().BeEmpty();
        harness.Provider.Calls.Should().Be(1);
    }

    [Fact]
    public async Task HandlerMethodRequirement_IsEnforced()
    {
        using var harness = new PipelineHarness();

        var result = await harness.DispatchAsync(new HandlerRequiredCommand());

        result.Should().BeLeft().Which.Should().BeOfType<AuthPermissionDenied>();
        harness.Recorder.Handled.Should().BeEmpty();
    }

    [Fact]
    public async Task RetryAndNestedCommand_ReuseTheMemo_WithOneResolution()
    {
        using var harness = new PipelineHarness(retries: true);
        harness.Provider.Grants.Add(harness.Grant<ReadOrders>());
        harness.Recorder.FailOnceRemaining = 1;

        // The nested ReadCommand needs the same permission as its outer command.
        var result = await harness.DispatchAsync(new OuterReadCommand());

        result.Should().BeRight();
        harness.Provider.Calls.Should().Be(1);
        harness.Recorder.Handled.Should().Contain("read");
    }

    [Fact]
    public async Task ExpiredSnapshot_IsRefreshed_AndTheOperationSucceedsWithTheNewGrants()
    {
        using var harness = new PipelineHarness();
        harness.Provider.Grants.Add(harness.Grant<ReadOrders>());

        var result = await harness.DispatchAsync(new ReadCommand(Scenario.ExpireThenConsult));

        result.Should().BeRight();
        harness.Provider.Calls.Should().Be(2);
    }

    [Fact]
    public async Task FailedRefresh_Denies_AndRollsBackTransactionAndInboxRow()
    {
        using var harness = new PipelineHarness();
        harness.Provider.Grants.Add(harness.Grant<ReadOrders>());
        harness.Provider.OnCall = calls => harness.Provider.Down = calls >= 1; // the refresh fails

        var result = await harness.DispatchAsync(new ReadCommand(Scenario.ExpireThenConsult));

        result.Should().BeLeft().Which.Should().BeOfType<AccessResolutionException>();
        harness.Recorder.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.RolledBack);
        harness.Recorder.InboxRegistered.Should().BeEmpty();
    }

    [Fact]
    public async Task ProviderDown_OnFirstNeed_FailsClosed_AndRollsBack()
    {
        using var harness = new PipelineHarness();
        harness.Provider.Down = true;

        var result = await harness.DispatchAsync(new ReadCommand());

        result.Should().BeLeft().Which.Should().BeOfType<AccessResolutionException>();
        harness.Recorder.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.RolledBack);
        harness.Recorder.Handled.Should().BeEmpty();
    }

    // ---- frame switch --------------------------------------------------------------------------------

    [Fact]
    public async Task MessageDispatchedInsideBegin_RunsUnderThatFrame_AndOuterFeatureIsRestored()
    {
        using var harness = new PipelineHarness();

        harness.Provider.Grants.Add(harness.Grant<ReadOrders>());
        var result = await harness.DispatchAsync(new ReadCommand(Scenario.NestedInFrameB));

        result.Should().BeRight();
        IdentityId(harness.Recorder.FeatureIdentities["no-requirement"]).Should().Be("ben");
        IdentityId(harness.Recorder.FeatureIdentities["after-frame-b"]).Should().Be("anna");
        IdentityId(harness.Recorder.FeatureIdentities["read"]).Should().Be("anna");
    }

    // ---- conditions on the message path --------------------------------------------------------------

    [Fact]
    public async Task Kind2Condition_False_DeniesOnTheMessagePath()
    {
        using var harness = new PipelineHarness();
        harness.Provider.Grants.Add(harness.Grant<ApproveOrders>(Companies.A));

        var result = await harness.DispatchAsync(new ApproveCommand(Companies.A, Amount: 5000));

        result.Should().BeLeft().Which.Should().BeOfType<AuthPermissionDenied>();
        harness.Recorder.Handled.Should().BeEmpty();
    }

    [Fact]
    public async Task Kind3Condition_False_DeniesOnTheMessagePath()
    {
        using var harness = new PipelineHarness();
        harness.Provider.Grants.Add(harness.Grant<ApproveOrders>(Companies.A));

        var result = await harness.DispatchAsync(new ApproveCommand(Companies.A, Locked: true));

        result.Should().BeLeft().Which.Should().BeOfType<AuthPermissionDenied>();
        harness.Recorder.Handled.Should().BeEmpty();
    }

    [Fact]
    public async Task ScopeMismatch_Denies_AndMatchingScopePasses()
    {
        using var harness = new PipelineHarness();
        harness.Provider.Grants.Add(harness.Grant<ApproveOrders>(Companies.A));

        (await harness.DispatchAsync(new ApproveCommand(Companies.B))).Should().BeLeft().Which.Should().BeOfType<AuthPermissionDenied>();
        (await harness.DispatchAsync(new ApproveCommand(Companies.A))).Should().BeRight();
    }

    // ---- scoped access guard -------------------------------------------------------------------------

    [Fact]
    public async Task Guard_UncheckedScopedFirstDelivery_RollsBack_AndIsNotInboxRegistered()
    {
        using var harness = new PipelineHarness(guard: true);
        harness.Provider.Grants.Add(harness.Grant<ShipOrders>());

        var command = new ShipCommand();
        var result = await harness.DispatchAsync(command);

        result.Should().BeLeft().Which.Should().BeOfType<ScopedAccessNotEnforcedException>().Which.Permission.Should().Be(ShipOrders.Descriptor.Id);
        harness.Recorder.Transactions.Should().ContainSingle().Which.State.Should().Be(TransactionCompletionState.RolledBack);
        harness.Recorder.InboxRegistered.Should().BeEmpty();
    }

    [Fact]
    public async Task Guard_ConsultedScopedPermission_Passes_AndDuplicateStaysRight()
    {
        using var harness = new PipelineHarness(guard: true);
        harness.Provider.Grants.Add(harness.Grant<ShipOrders>());

        var command = new ShipCommand(Scenario.ConsultShip);
        (await harness.DispatchAsync(command)).Should().BeRight();
        (await harness.DispatchAsync(command)).Should().BeRight();

        harness.Recorder.Handled.Should().Equal("ship");
    }

    [Fact]
    public async Task Guard_DuplicateOfUncheckedHandlerDelivery_IsNeverSeenByTheGuard()
    {
        using var harness = new PipelineHarness(guard: true);
        harness.Provider.Grants.Add(harness.Grant<ShipOrders>());
        var command = new ShipCommand(Scenario.ConsultShip);
        harness.Recorder.InboxRegistered.Add(FakeInbox.MessageKey(command));

        var result = await harness.DispatchAsync(command);

        result.Should().BeRight();
        harness.Recorder.Handled.Should().BeEmpty();
    }

    [Fact]
    public async Task Guard_MessageCheckedInvocation_Passes()
    {
        using var harness = new PipelineHarness(guard: true);
        harness.Provider.Grants.Add(harness.Grant<ApproveOrders>(Companies.A));

        (await harness.DispatchAsync(new ApproveCommand(Companies.A))).Should().BeRight();
    }

    [Fact]
    public async Task Guard_UncheckedSibling_FailsEvenWhenAnotherInvocationConsultedThePermission()
    {
        using var harness = new PipelineHarness(guard: true);
        harness.Provider.Grants.Add(harness.Grant<ShipOrders>());

        // The outer handler consults ShipOrders, then dispatches an unchecked nested ShipCommand.
        var result = await harness.DispatchAsync(new ShipCommand(Scenario.ConsultShipThenNestedShip));

        result.Should().BeLeft().Which.Should().BeOfType<ScopedAccessNotEnforcedException>();
        harness.Recorder.Transactions.Should().OnlyContain(t => t.State == TransactionCompletionState.RolledBack);
    }

    [Fact]
    public async Task Guard_PreviousAttemptConsultation_DoesNotCountForTheNextAttempt()
    {
        using var harness = new PipelineHarness(guard: true, retries: true);
        harness.Provider.Grants.Add(harness.Grant<ShipOrders>());
        harness.Recorder.FailOnceRemaining = 1;

        // Attempt 1 consults and then fails transiently; attempt 2 does not consult.
        var result = await harness.DispatchAsync(new ShipCommand(Scenario.ConsultThenFailOnceThenSkip));

        result.Should().BeLeft().Which.Should().BeOfType<ScopedAccessNotEnforcedException>();
    }

    [Fact]
    public async Task WithoutGuard_UncheckedScopedPermission_Passes()
    {
        using var harness = new PipelineHarness(guard: false);
        harness.Provider.Grants.Add(harness.Grant<ShipOrders>());

        (await harness.DispatchAsync(new ShipCommand())).Should().BeRight();
    }

    [Fact]
    public async Task Guard_IsolatedHandlerTransaction_StillTracksTheInvocation()
    {
        using var harness = new PipelineHarness(guard: true,
            configureTransactions: o => o.ForHandler<AllHandlers>(TransactionPropagation.RequiresNew));
        harness.Provider.Grants.Add(harness.Grant<ShipOrders>());

        var unchecked_ = await harness.DispatchAsync(new ShipCommand());
        unchecked_.Should().BeLeft().Which.Should().BeOfType<ScopedAccessNotEnforcedException>();
        harness.Recorder.InboxRegistered.Should().BeEmpty();
        harness.Recorder.Transactions.Should().OnlyContain(t => t.State == TransactionCompletionState.RolledBack);

        var checkedCommand = new ShipCommand(Scenario.ConsultShip);
        (await harness.DispatchAsync(checkedCommand)).Should().BeRight();
        harness.Recorder.InboxRegistered.Should().NotBeEmpty();

        var handled = harness.Recorder.Handled.Count;
        (await harness.DispatchAsync(checkedCommand)).Should().BeRight(); // duplicate
        harness.Recorder.Handled.Count.Should().Be(handled);
    }

    // ---- inbound header policy -----------------------------------------------------------------------

    [Fact]
    public void InboundPolicy_RejectsAnyReservedHeader_WithDelegationRejected()
    {
        using var harness = new PipelineHarness();
        var policy = harness.Root.GetRequiredService<IInboundHeaderPolicy>();
        var context = Mock.Of<IMessageContext>();

        policy.Admit(["nevo-auth-subject"], context).Should().BeLeft().Which.Should().BeOfType<DelegationRejectedException>();
        policy.Admit(["NEVO-AUTH-actor", "nevo-auth-x"], context).Should().BeLeft().Which.Should().BeOfType<DelegationRejectedException>();
        policy.Admit([], context).Should().BeRight();
    }

    [Fact]
    public void InboundPolicy_WithoutAuthorization_AdmitsEverything()
    {
        using var harness = new PipelineHarness(authorization: false);
        var policy = harness.Root.GetRequiredService<IInboundHeaderPolicy>();

        policy.Admit(["nevo-auth-subject"], Mock.Of<IMessageContext>()).Should().BeRight();
    }

    // ---- startup validation --------------------------------------------------------------------------

    [Fact]
    public void Startup_RequirementReferencingUnregisteredPermission_Fails()
    {
        using var harness = new PipelineHarness(configureServices: s => s.Configure<Handling.MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(UnregisteredHandler))));

        var act = () => harness.Root.GetRequiredService<IOptions<MessageAuthorizationOptions>>().Value;

        act.Should().Throw<AuthorizationConfigurationException>().Which.Message.Should().Contain("not.registered");
    }

    [Fact]
    public void Startup_BindingNotCoveringDeclaredDimension_Fails()
    {
        using var harness = new PipelineHarness(configureServices: s => s.Configure<Handling.MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(PartialBindingHandler))),
            configureAuthorization: b => b.AddScopeBindings<PartialBindings>());

        var act = () => harness.Root.GetRequiredService<IOptions<MessageAuthorizationOptions>>().Value;

        act.Should().Throw<AuthorizationConfigurationException>().Which.Message.Should().Contain("company");
    }

    [Fact]
    public void Startup_ValidConfiguration_Passes()
    {
        using var harness = new PipelineHarness();

        harness.Root.GetRequiredService<IOptions<MessageAuthorizationOptions>>().Value.Should().NotBeNull();
    }

    private static string IdentityId(Option<ExecutionIdentity> identity)
        => identity.Match(i => i.Actor.Id, () => "none");

    [RequirePermission<Unregistered>]
    public record UnregisteredCommand : Command;

    [RequirePermission<ApproveOrders>]
    public record PartialBindingCommand(Guid CompanyId) : Command;

    internal sealed class UnregisteredHandler : ICommandHandler<UnregisteredCommand>
    {
        public Task<Either<Exception, Unit>> HandleAsync(UnregisteredCommand message, IMessageContext context, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }

    internal sealed class PartialBindingHandler : ICommandHandler<PartialBindingCommand>
    {
        public Task<Either<Exception, Unit>> HandleAsync(PartialBindingCommand message, IMessageContext context, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }

    public sealed class PartialBindings : IScopeBindingProvider
    {
        public void Configure(ScopeBindingBuilder bindings)
            => bindings.For<PartialBindingCommand>().Condition<ApproveOrders>((c, _) => true);
    }
}
