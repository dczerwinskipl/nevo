using System.Data;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Authorization;
using NEvo.Messaging.Authorization;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transactions;
using AuthPermissionDenied = NEvo.Authorization.PermissionDeniedException;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;
using NEvo.Authorization.Extensibility;

namespace NEvo.Messaging.Authorization.Tests;

public static class Scopes
{
    public static readonly ScopeDimension<Guid> Company = new("company");
}

public sealed class ReadOrders : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("orders.read", "Read orders");
}

public sealed class ApproveOrders : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("orders.approve", "Approve orders").ScopedBy(Scopes.Company);
}

public sealed class ShipOrders : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("orders.ship", "Ship orders").ScopedBy(Scopes.Company);
}

public sealed class Unregistered : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("not.registered", "Not registered");
}

public static class Companies
{
    public static readonly Guid A = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    public static readonly Guid B = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
}

public enum Scenario { None, Fail, FailOnce, Nested, NestedInFrameB, ConsultApprove, ExpireThenConsult, ConsultShip, ConsultShipThenNestedShip, ConsultThenFailOnceThenSkip }

public record NoRequirementCommand(Scenario Scenario = Scenario.None) : Command;

[RequirePermission<ReadOrders>]
public record ReadCommand(Scenario Scenario = Scenario.None) : Command;

[RequirePermission<ApproveOrders>]
public record ApproveCommand(Guid CompanyId, decimal Amount = 10, bool Locked = false, Scenario Scenario = Scenario.None) : Command;

/// <summary>Scoped requirement without any binding: only presence can be checked, so the handler has to consult it.</summary>
[RequirePermission<ShipOrders>]
public record ShipCommand(Scenario Scenario = Scenario.None) : Command;

public record HandlerRequiredCommand : Command;

/// <summary>Fails transiently once, then dispatches a nested command that needs the same permission.</summary>
[RequirePermission<ReadOrders>]
public record OuterReadCommand : Command;

public sealed class OrderBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder bindings)
        => bindings.For<ApproveCommand>()
            .Dimension(Scopes.Company, c => c.CompanyId)
            .Condition<ApproveOrders>((c, _) => c.Amount < 1000)
            .PointOnlyCondition<ApproveOrders, NotLockedCondition>();
}

public sealed class NotLockedCondition : IPointCondition<ApproveCommand>
{
    public Task<Either<Exception, bool>> EvaluateAsync(ApproveCommand resource, ConditionContext context, CancellationToken cancellationToken)
        => Task.FromResult<Either<Exception, bool>>(!resource.Locked);
}

internal sealed class FakeTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class SwitchableIdentitySource : IExecutionIdentitySource
{
    public ExecutionIdentity? Identity { get; set; }

    public int Priority => 0;

    public Option<ExecutionIdentity> TryGetIdentity() => Identity is null ? Option<ExecutionIdentity>.None : Option<ExecutionIdentity>.Some(Identity);
}

internal sealed class CountingProvider : IAccessProvider
{
    private int _calls;

    public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

    public int Calls => Volatile.Read(ref _calls);

    public bool Down { get; set; }

    /// <summary>Runs after each call has been counted (and before its outcome is decided by <see cref="Down"/> of the NEXT call).</summary>
    public Action<int>? OnCall { get; set; }

    public List<Grant> Grants { get; } = [];

    public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
    {
        var calls = Interlocked.Increment(ref _calls);
        if (Down)
        {
            return Task.FromResult<Either<Exception, AccessSource>>(new Exception("provider down"));
        }

        var source = new AccessSource([], [], Grants.ToList(), "r" + calls);
        OnCall?.Invoke(calls);
        return Task.FromResult<Either<Exception, AccessSource>>(source);
    }
}

internal sealed class Recorder
{
    private readonly object _gate = new();

    public List<string> Handled { get; } = [];

    public List<TransactionState> Transactions { get; } = [];

    public System.Collections.Generic.HashSet<string> InboxRegistered { get; } = [];

    public List<string> InboxPending { get; } = [];

    public Dictionary<string, Option<ExecutionIdentity>> FeatureIdentities { get; } = [];

    public int FailOnceRemaining { get; set; }

    public void Handle(string name)
    {
        lock (_gate)
            Handled.Add(name);
    }
}

internal sealed class TransactionState
{
    public TransactionCompletionState State { get; set; } = TransactionCompletionState.Active;
}

internal sealed class FakeBoundary(TransactionState state) : ITransactionBoundary
{
    public Guid TransactionId { get; } = Guid.NewGuid();

    public string? StoreKey => null;

    public IsolationLevel? IsolationLevel => null;

    public bool IsRollbackOnly { get; private set; }

    public Exception? RollbackReason { get; private set; }

    public TransactionCompletionState State => state.State;

    public void MarkRollbackOnly(Exception? reason = null)
    {
        IsRollbackOnly = true;
        RollbackReason ??= reason;
    }

    public Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
}

internal sealed class FakeTransactionProvider(Recorder recorder) : ITransactionProvider
{
    public async Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(
        TransactionOptions options,
        Func<ITransactionBoundary, CancellationToken, Task<Either<Exception, TResult>>> action,
        CancellationToken cancellationToken = default)
    {
        var state = new TransactionState();
        recorder.Transactions.Add(state);
        var boundary = new FakeBoundary(state);
        var result = await action(boundary, cancellationToken);
        var committed = result.IsRight && !boundary.IsRollbackOnly;
        state.State = committed ? TransactionCompletionState.Committed : TransactionCompletionState.RolledBack;
        if (committed)
        {
            foreach (var key in recorder.InboxPending)
                recorder.InboxRegistered.Add(key);
        }

        recorder.InboxPending.Clear();
        return result;
    }

    public bool IsTransientFailure(Exception exception, TransactionCompletionState completionState)
        => completionState == TransactionCompletionState.RolledBack && exception is TimeoutException;
}

/// <summary>Registration is staged and only becomes durable when the transaction commits.</summary>
internal sealed class FakeInbox(Recorder recorder) : IMessageInbox
{
    public Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
        => Task.FromResult<Either<Exception, bool>>(recorder.InboxRegistered.Contains(MessageKey(message)));

    public Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
        => Task.FromResult<Either<Exception, bool>>(recorder.InboxRegistered.Contains(HandlerKey(handler, message)));

    public Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
    {
        recorder.InboxPending.Add(MessageKey(message));
        return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }

    public Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
    {
        recorder.InboxPending.Add(HandlerKey(handler, message));
        return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }

    public static string MessageKey(IMessage message) => "m:" + message.Id;

    public static string HandlerKey(IMessageHandler handler, IMessage message) => "h:" + message.Id;
}

internal sealed class AllHandlers :
    ICommandHandler<NoRequirementCommand>,
    ICommandHandler<ReadCommand>,
    ICommandHandler<ApproveCommand>,
    ICommandHandler<ShipCommand>,
    ICommandHandler<HandlerRequiredCommand>,
    ICommandHandler<OuterReadCommand>
{
    private readonly Recorder _recorder;
    private readonly ICommandDispatcher _commands;
    private readonly IAuthorizer _authorizer;
    private readonly IExecutionIdentityScope _frames;
    private readonly TimeProvider _time;

    public AllHandlers(Recorder recorder, ICommandDispatcher commands, IAuthorizer authorizer, IExecutionIdentityScope frames, TimeProvider time)
    {
        _recorder = recorder;
        _commands = commands;
        _authorizer = authorizer;
        _frames = frames;
        _time = time;
    }

    public Task<Either<Exception, Unit>> HandleAsync(NoRequirementCommand message, IMessageContext context, CancellationToken cancellationToken)
        => RunAsync("no-requirement", message.Scenario, context, cancellationToken);

    public Task<Either<Exception, Unit>> HandleAsync(ReadCommand message, IMessageContext context, CancellationToken cancellationToken)
        => RunAsync("read", message.Scenario, context, cancellationToken);

    public Task<Either<Exception, Unit>> HandleAsync(ApproveCommand message, IMessageContext context, CancellationToken cancellationToken)
        => RunAsync("approve", message.Scenario, context, cancellationToken);

    public Task<Either<Exception, Unit>> HandleAsync(ShipCommand message, IMessageContext context, CancellationToken cancellationToken)
        => RunAsync("ship", message.Scenario, context, cancellationToken);

    [RequirePermission<ReadOrders>]
    public Task<Either<Exception, Unit>> HandleAsync(HandlerRequiredCommand message, IMessageContext context, CancellationToken cancellationToken)
        => RunAsync("handler-required", Scenario.None, context, cancellationToken);

    public async Task<Either<Exception, Unit>> HandleAsync(OuterReadCommand message, IMessageContext context, CancellationToken cancellationToken)
    {
        _recorder.Handle("outer-read");
        if (_recorder.FailOnceRemaining > 0)
        {
            _recorder.FailOnceRemaining--;
            return new TimeoutException("transient");
        }

        return await _commands.DispatchAsync(new ReadCommand(), cancellationToken);
    }

    private async Task<Either<Exception, Unit>> RunAsync(string name, Scenario scenario, IMessageContext context, CancellationToken cancellationToken)
    {
        _recorder.Handle(name);
        _recorder.FeatureIdentities[name] = context.GetFeature<AuthorizationFeature>().Identity;

        switch (scenario)
        {
            case Scenario.Fail:
                return new InvalidOperationException("handler failed");
            case Scenario.FailOnce when _recorder.FailOnceRemaining > 0:
                _recorder.FailOnceRemaining--;
                return new TimeoutException("transient");
            case Scenario.Nested:
                return await _commands.DispatchAsync(new ReadCommand(), cancellationToken);
            case Scenario.NestedInFrameB:
            {
                using (_frames.Begin(ExecutionIdentity.For(new Principal(PrincipalKind.User, "ben"))))
                {
                    var inner = await _commands.DispatchAsync(new NoRequirementCommand(), cancellationToken);
                    if (inner.IsLeft)
                    {
                        return inner;
                    }
                }

                _recorder.FeatureIdentities["after-frame-b"] = context.GetFeature<AuthorizationFeature>().Identity;
                return Unit.Default;
            }
            case Scenario.ConsultApprove:
            {
                var access = await _authorizer.For<ApproveOrders>().GetAccessAsync(cancellationToken);
                return access.Map(_ => Unit.Default);
            }
            case Scenario.ConsultShip:
            {
                var access = await _authorizer.For<ShipOrders>().GetAccessAsync(cancellationToken);
                return access.Map(_ => Unit.Default);
            }
            case Scenario.ConsultShipThenNestedShip:
            {
                var access = await _authorizer.For<ShipOrders>().GetAccessAsync(cancellationToken);
                if (access.IsLeft)
                {
                    return access.Map(_ => Unit.Default);
                }

                return await _commands.DispatchAsync(new ShipCommand(), cancellationToken);
            }
            case Scenario.ConsultThenFailOnceThenSkip when _recorder.FailOnceRemaining > 0:
            {
                _recorder.FailOnceRemaining--;
                await _authorizer.For<ShipOrders>().GetAccessAsync(cancellationToken);
                return new TimeoutException("transient");
            }
            case Scenario.ExpireThenConsult:
            {
                var first = await _authorizer.For<ReadOrders>().EnsureGrantedAsync(cancellationToken);
                if (first.IsLeft)
                {
                    return first;
                }

                ((FakeTime)_time).Advance(TimeSpan.FromMinutes(10));
                return await _authorizer.For<ReadOrders>().EnsureGrantedAsync(cancellationToken);
            }
        }

        return Unit.Default;
    }
}

internal sealed class PipelineHarness : IDisposable
{
    public static readonly Principal Anna = new(PrincipalKind.User, "anna");

    public PipelineHarness(
        bool guard = false,
        bool inbox = true,
        bool retries = false,
        bool authorization = true,
        Action<TransactionalMessagingOptions>? configureTransactions = null,
        Action<IServiceCollection>? configureServices = null,
        Action<NevoAuthorizationBuilder>? configureAuthorization = null)
    {
        Time = new FakeTime();
        Recorder = new Recorder();
        Provider = new CountingProvider();
        Identity = new SwitchableIdentitySource { Identity = ExecutionIdentity.For(Anna) };

        var services = new ServiceCollection();
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddSingleton<TimeProvider>(Time);
        services.AddSingleton(Recorder);
        services.AddSingleton<IExecutionIdentitySource>(Identity);
        services.AddSingleton<IAccessProvider>(Provider);
        services.AddMessages();
        services.AddCommands();
        if (inbox)
        {
            services.AddScoped<IMessageInbox, FakeInbox>();
            services.AddInbox(o => o.EnableHandlerLevel = true);
        }

        services.AddTransactionalMessaging(o =>
        {
            configureTransactions?.Invoke(o);
            if (retries)
            {
                o.DefaultRetryMode = TransactionRetryMode.Enabled;
                o.Retry.BaseDelay = TimeSpan.Zero;
                o.Retry.UseJitter = false;
            }
        });
        services.AddScoped<ITransactionProvider, FakeTransactionProvider>();
        services.AddScoped<AllHandlers>();
        services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(AllHandlers)));

        if (authorization)
        {
            services.AddNevoAuthorization(b =>
            {
                b.AddPermission<ReadOrders>().AddPermission<ApproveOrders>().AddPermission<ShipOrders>()
                    .AddScopeBindings<OrderBindings>()
                    .AddMessageAuthorization(o => o.EnableScopedAccessGuard = guard);
                configureAuthorization?.Invoke(b);
            });
        }

        configureServices?.Invoke(services);
        Root = services.BuildServiceProvider();
    }

    public FakeTime Time { get; }

    public Recorder Recorder { get; }

    public CountingProvider Provider { get; }

    public SwitchableIdentitySource Identity { get; }

    public ServiceProvider Root { get; }

    public Grant Grant<T>(params Guid[] companies) where T : IPermissionDefinition
        => new(T.Descriptor.Id, T.Descriptor.IsScoped
            ? new Dictionary<string, ScopeConstraint>
            {
                [Scopes.Company.Id] = companies.Length == 0
                    ? new ScopeConstraint.Unrestricted()
                    : new ScopeConstraint.Values(companies.Select(c => c.ToString()).ToHashSet())
            }
            : new Dictionary<string, ScopeConstraint>());

    public async Task<Either<Exception, Unit>> DispatchAsync(Command command)
    {
        using var scope = Root.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, CancellationToken.None);
    }

    public void Dispose() => Root.Dispose();
}
