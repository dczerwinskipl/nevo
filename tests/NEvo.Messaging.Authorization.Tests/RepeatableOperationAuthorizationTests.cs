using System.Collections.Concurrent;
using System.Security.Claims;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Operations;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.Authorization.Tests;

public sealed class RepeatableOperationAuthorizationTests
{
    [RequirePermission<ApproveOrders>]
    public sealed record BoundScopedCommand(Guid HotelId, string Name, Guid OperationId) : Command<string>, IRepeatableMessage;

    [RequirePermission<ApproveOrders>]
    public sealed record UnboundScopedCommand(Guid HotelId, string Name, Guid OperationId) : Command<string>, IRepeatableMessage;

    [RequirePermission<ReadOrders>]
    public sealed record GlobalRepeatableCommand(string Name, Guid OperationId) : Command<string>, IRepeatableMessage;

    private sealed class RepeatableBindings : IScopeBindingProvider
    {
        public void Configure(ScopeBindingBuilder bindings)
            => bindings.For<BoundScopedCommand>().Dimension(Scopes.Company, c => c.HotelId);
    }

    public sealed class Probe
    {
        public int Count { get; set; }
    }

    public sealed class BoundScopedHandler(Probe probe) : ICommandHandler<BoundScopedCommand, string>
    {
        public Task<Either<Exception, string>> HandleAsync(BoundScopedCommand command, IMessageContext context, CancellationToken cancellationToken)
        {
            probe.Count++;
            return Task.FromResult<Either<Exception, string>>($"ok:{command.Name}");
        }
    }

    public sealed class UnboundScopedHandler(Probe probe) : ICommandHandler<UnboundScopedCommand, string>
    {
        public Task<Either<Exception, string>> HandleAsync(UnboundScopedCommand command, IMessageContext context, CancellationToken cancellationToken)
        {
            probe.Count++;
            return Task.FromResult<Either<Exception, string>>($"ok:{command.Name}");
        }
    }

    public sealed class GlobalRepeatableHandler(Probe probe) : ICommandHandler<GlobalRepeatableCommand, string>
    {
        public Task<Either<Exception, string>> HandleAsync(GlobalRepeatableCommand command, IMessageContext context, CancellationToken cancellationToken)
        {
            probe.Count++;
            return Task.FromResult<Either<Exception, string>>($"global:{command.Name}");
        }
    }

    private sealed class ToggleableAccessProvider : IAccessProvider
    {
        public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;
        public Guid? AllowedHotel { get; set; }
        public bool AllowGlobal { get; set; } = true;

        public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
        {
            var roles = new List<RoleDefinition>();
            var assignments = new List<RoleAssignment>();

            if (AllowedHotel is { } hotelId)
            {
                roles.Add(new RoleDefinition("hotel-manager", [ApproveOrders.Descriptor.Id]));
                assignments.Add(new RoleAssignment(
                    "a-hotel",
                    "hotel-manager",
                    new Dictionary<string, ScopeConstraint> { [Scopes.Company.Id] = new ScopeConstraint.Values(new System.Collections.Generic.HashSet<string> { hotelId.ToString() }) },
                    new Dictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>()));
            }

            if (AllowGlobal)
            {
                roles.Add(new RoleDefinition("global-manager", [ReadOrders.Descriptor.Id]));
                assignments.Add(new RoleAssignment(
                    "a-global",
                    "global-manager",
                    new Dictionary<string, ScopeConstraint>(),
                    new Dictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>()));
            }

            return Task.FromResult<Either<Exception, AccessSource>>(new AccessSource(roles, assignments, [], null));
        }
    }

    private sealed class RecordingStore : IOperationStore
    {
        public ConcurrentDictionary<OperationKey, OperationEntry> Entries { get; } = new();
        public int ClaimCalls { get; private set; }

        public Task<Either<Exception, Option<OperationEntry>>> ClaimAsync(OperationEntry entry, CancellationToken cancellationToken)
        {
            ClaimCalls++;
            if (Entries.TryGetValue(entry.Key, out var existing))
            {
                return Task.FromResult<Either<Exception, Option<OperationEntry>>>(Option<OperationEntry>.Some(existing));
            }

            Entries[entry.Key] = entry;
            return Task.FromResult<Either<Exception, Option<OperationEntry>>>(Option<OperationEntry>.None);
        }

        public Task<Either<Exception, Unit>> SetResultAsync(OperationKey key, string result, CancellationToken cancellationToken)
        {
            Entries[key] = Entries[key] with { Result = result };
            return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
        }

        public Task<Either<Exception, int>> RemoveAsync(DateTimeOffset before, int atMost, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, int>>(0);
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    private static (ServiceProvider Provider, Probe Probe, RecordingStore Store, ToggleableAccessProvider Access, SwitchableIdentitySource Identity, ManualClock Clock)
        BuildHost(Guid allowedHotel)
    {
        var probe = new Probe();
        var store = new RecordingStore();
        var access = new ToggleableAccessProvider { AllowedHotel = allowedHotel };
        var identity = new SwitchableIdentitySource
        {
            Identity = ExecutionIdentity.For(new Principal(PrincipalKind.User, "alice"), new ClaimsPrincipal(new ClaimsIdentity("test")))
        };
        var clock = new ManualClock(new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero));

        var services = new ServiceCollection();
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton(probe);
        services.AddSingleton<IOperationStore>(store);
        services.AddMessages();
        services.AddCommands();
        services.AddOperations();
        services.AddSingleton<IExecutionIdentitySource>(identity);
        services.AddSingleton<IAccessProvider>(access);
        services.AddNevoAuthorization(auth => auth
            .AddPermission<ApproveOrders>()
            .AddPermission<ReadOrders>()
            .AddScopeBindings<RepeatableBindings>()
            .AddMessageAuthorization());

        services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            o.Handlers.Add(typeof(BoundScopedHandler));
            o.Handlers.Add(typeof(UnboundScopedHandler));
            o.Handlers.Add(typeof(GlobalRepeatableHandler));
        });

        return (services.BuildServiceProvider(), probe, store, access, identity, clock);
    }

    private static async Task<Either<Exception, TResult>> DispatchInFreshScopeAsync<TResult>(ServiceProvider provider, Command<TResult> command)
    {
        provider.GetRequiredService<IMessageContextAccessor>().MessageContext = null;
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, CancellationToken.None);
    }

    [Fact]
    public async Task DispatchAsync_BoundScopedCommand_UsesPrincipalToKeyAndReplays()
    {
        // Arrange
        var hotelId = Guid.NewGuid();
        var (provider, probe, store, _, _, clock) = BuildHost(hotelId);
        await using var _ = provider;
        var opId = Guid.CreateVersion7(clock.GetUtcNow());

        // Act
        var first = await DispatchInFreshScopeAsync(provider, new BoundScopedCommand(hotelId, "101", opId));
        var second = await DispatchInFreshScopeAsync(provider, new BoundScopedCommand(hotelId, "101", opId));

        // Assert
        first.Should().BeRight().Which.Should().Be("ok:101");
        second.Should().BeRight().Which.Should().Be("ok:101");
        probe.Count.Should().Be(1);
        store.Entries.Keys.Should().ContainSingle(k => k.Caller == "user:alice" && k.OperationId == opId);
    }

    [Fact]
    public async Task DispatchAsync_UnauthorizedUserWithExpiredId_Returns403BeforeOperationLookup()
    {
        // Arrange
        var hotelA = Guid.NewGuid();
        var (provider, probe, store, access, _, clock) = BuildHost(hotelA);
        await using var _ = provider;
        access.AllowedHotel = null;
        var expiredId = Guid.CreateVersion7(clock.GetUtcNow().AddDays(-10));

        // Act
        var result = await DispatchInFreshScopeAsync(provider, new BoundScopedCommand(hotelA, "101", expiredId));

        // Assert
        result.Should().BeLeft().Which.Should().BeAssignableTo<UnauthorizedAccessException>();
        store.ClaimCalls.Should().Be(0);
        probe.Count.Should().Be(0);
    }

    [Fact]
    public async Task DispatchAsync_ReplayAfterPermissionRevoked_Returns403BeforeOperationLookup()
    {
        // Arrange
        var hotelA = Guid.NewGuid();
        var (provider, probe, store, access, _, clock) = BuildHost(hotelA);
        await using var _ = provider;
        var knownId = Guid.CreateVersion7(clock.GetUtcNow());
        await DispatchInFreshScopeAsync(provider, new BoundScopedCommand(hotelA, "101", knownId));
        var claimsAfterFirst = store.ClaimCalls;
        access.AllowedHotel = null;

        // Act
        var result = await DispatchInFreshScopeAsync(provider, new BoundScopedCommand(hotelA, "101", knownId));

        // Assert
        result.Should().BeLeft().Which.Should().BeAssignableTo<UnauthorizedAccessException>();
        store.ClaimCalls.Should().Be(claimsAfterFirst);
        probe.Count.Should().Be(1);
    }

    [Fact]
    public async Task DispatchAsync_UnauthorizedHotelWithKnownId_Returns403BeforeOperationLookup()
    {
        // Arrange
        var hotelA = Guid.NewGuid();
        var hotelB = Guid.NewGuid();
        var (provider, probe, store, _, _, clock) = BuildHost(hotelA);
        await using var _ = provider;
        var knownId = Guid.CreateVersion7(clock.GetUtcNow());
        await DispatchInFreshScopeAsync(provider, new BoundScopedCommand(hotelA, "101", knownId));
        var claimsAfterFirst = store.ClaimCalls;

        // Act
        var result = await DispatchInFreshScopeAsync(provider, new BoundScopedCommand(hotelB, "101", knownId));

        // Assert
        result.Should().BeLeft().Which.Should().BeAssignableTo<UnauthorizedAccessException>();
        store.ClaimCalls.Should().Be(claimsAfterFirst);
        probe.Count.Should().Be(1);
    }

    [Fact]
    public async Task DispatchAsync_ScopedCommandWithoutMessageBinding_FailsNamingMessageAndPermission()
    {
        // Arrange
        var hotelId = Guid.NewGuid();
        var (provider, probe, store, _, _, clock) = BuildHost(hotelId);
        await using var _ = provider;
        var opId = Guid.CreateVersion7(clock.GetUtcNow());

        // Act
        var result = await DispatchInFreshScopeAsync(provider, new UnboundScopedCommand(hotelId, "101", opId));

        // Assert
        var error = result.Should().BeLeft().Which.Should().BeOfType<InvalidOperationException>().Subject;
        error.Message.Should().Contain(nameof(UnboundScopedCommand));
        error.Message.Should().Contain(ApproveOrders.Descriptor.Id.Value);
        probe.Count.Should().Be(0);
        store.ClaimCalls.Should().Be(0);
    }

    [Fact]
    public async Task DispatchAsync_GlobalUnscopedPermissionWithoutBinding_SucceedsAndReplays()
    {
        // Arrange
        var (provider, probe, _, _, _, clock) = BuildHost(Guid.NewGuid());
        await using var _ = provider;
        var opId = Guid.CreateVersion7(clock.GetUtcNow());

        // Act
        var first = await DispatchInFreshScopeAsync(provider, new GlobalRepeatableCommand("x", opId));
        var second = await DispatchInFreshScopeAsync(provider, new GlobalRepeatableCommand("x", opId));

        // Assert
        first.Should().BeRight().Which.Should().Be("global:x");
        second.Should().BeRight().Which.Should().Be("global:x");
        probe.Count.Should().Be(1);
    }
}
