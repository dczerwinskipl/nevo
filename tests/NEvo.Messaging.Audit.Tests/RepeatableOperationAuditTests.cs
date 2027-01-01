using System.Collections.Concurrent;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Messaging.Operations;
using NEvo.Transactions;

namespace NEvo.Messaging.Audit.Tests;

public sealed class RepeatableOperationAuditTests
{
    public sealed record AuditedRepeatable(Guid OperationId, string Value) : Command<string>, IRepeatableMessage;

    public sealed class HandlerBehavior
    {
        public Func<AuditedRepeatable, ConfigDbContext, Either<Exception, string>> Execute { get; set; }
            = (cmd, db) =>
            {
                db.Settings.Add(new Setting { Name = cmd.Value, Value = cmd.Value });
                return cmd.Value;
            };
        public bool DenyPermission { get; set; }
    }

    [Audited("settings.repeatable")]
    public sealed class AuditedRepeatableHandler(ConfigDbContext db, HandlerBehavior behavior) : ICommandHandler<AuditedRepeatable, string>
    {
        public Task<Either<Exception, string>> HandleAsync(AuditedRepeatable command, IMessageContext context, CancellationToken cancellationToken)
            => Task.FromResult(behavior.Execute(command, db));
    }

    /// <summary>Simulates PermissionEnforcementMiddleware at handler stage 200 without pulling in NEvo.Messaging.Authorization.</summary>
    private sealed class StubAuthMiddleware(HandlerBehavior behavior) : IMessageProcessingHandlerMiddleware
    {
        public Task<Either<Exception, object>> ExecuteAsync(
            IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
            => behavior.DenyPermission
                ? Task.FromResult<Either<Exception, object>>(new UnauthorizedAccessException("Denied"))
                : next();
    }

    private sealed class StubCaller : IOperationCaller
    {
        public Either<Exception, string> Identify(IMessageHandler handler, IMessage message, IMessageContext context)
            => "user:auditor";
    }

    private sealed class InMemoryStore : IOperationStore
    {
        private readonly ConcurrentDictionary<OperationKey, OperationEntry> _entries = new();

        public Task<Either<Exception, Option<OperationEntry>>> ClaimAsync(OperationEntry entry, CancellationToken cancellationToken)
        {
            if (_entries.TryGetValue(entry.Key, out var existing))
            {
                return Task.FromResult<Either<Exception, Option<OperationEntry>>>(Option<OperationEntry>.Some(existing));
            }

            _entries[entry.Key] = entry;
            return Task.FromResult<Either<Exception, Option<OperationEntry>>>(Option<OperationEntry>.None);
        }

        public Task<Either<Exception, Unit>> SetResultAsync(OperationKey key, string result, CancellationToken cancellationToken)
        {
            _entries[key] = _entries[key] with { Result = result };
            return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
        }

        public Task<Either<Exception, int>> RemoveAsync(DateTimeOffset before, int atMost, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, int>>(0);

        public void ClearUncommitted(OperationKey key) => _entries.TryRemove(key, out _);
    }

    private sealed class ManualClock(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    private static (ConfigHost Host, HandlerBehavior Behavior, InMemoryStore Store, ManualClock Clock) CreateHost()
    {
        var behavior = new HandlerBehavior();
        var store = new InMemoryStore();
        var clock = new ManualClock(new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero));

        var host = new ConfigHost()
            .WithMessagingAudit(auditAllCommands: false, extraHandlers: typeof(AuditedRepeatableHandler));

        host.Services.AddSingleton<TimeProvider>(clock);
        host.Services.AddSingleton(behavior);
        host.Services.AddSingleton<IOperationStore>(store);
        host.Services.AddSingleton<IOperationCaller, StubCaller>();
        host.Services.AddOperations();
        host.Services.AddMessageProcessingHandlerMiddleware<StubAuthMiddleware>(MessageProcessingHandlerStage.Authorization);
        host.Build();

        return (host, behavior, store, clock);
    }

    private static async Task<Either<Exception, string>> DispatchAsync(ConfigHost host, AuditedRepeatable command)
    {
        await using var scope = host.Scope();
        scope.ServiceProvider.GetRequiredService<IMessageContextAccessor>().MessageContext = null;
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, CancellationToken.None);
    }

    [Fact]
    public async Task AuditedRepeatable_DoneAndReplayed_WritesOneSucceededAndZeroForReplay()
    {
        // Arrange
        var (host, _, _, clock) = CreateHost();
        await using var _ = host;
        var opId = Guid.CreateVersion7(clock.GetUtcNow());

        // Act
        var first = await DispatchAsync(host, new AuditedRepeatable(opId, "v1"));
        var second = await DispatchAsync(host, new AuditedRepeatable(opId, "v1"));

        // Assert
        first.Should().BeRight().Which.Should().Be("v1");
        second.Should().BeRight().Which.Should().Be("v1");
        host.Audits().Should().ContainSingle(a => a.Operation == "settings.repeatable" && a.Outcome == AuditOutcome.Succeeded);
    }

    [Fact]
    public async Task AuditedRepeatable_RefusedAndReplayed_WritesOneFailedAndZeroForReplay()
    {
        // Arrange
        var (host, behavior, store, clock) = CreateHost();
        await using var _ = host;
        var opId = Guid.CreateVersion7(clock.GetUtcNow());
        var key = new OperationKey("user:auditor", opId);
        behavior.Execute = (_, _) =>
        {
            // Simulate rollback clearing uncommitted in-memory claim before post-rollback refusal write
            store.ClearUncommitted(key);
            return new MessageRefusedException("setting.invalid", "Invalid");
        };

        // Act
        var first = await DispatchAsync(host, new AuditedRepeatable(opId, "bad"));
        var second = await DispatchAsync(host, new AuditedRepeatable(opId, "bad"));

        // Assert
        first.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>();
        second.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>();
        host.Audits().Should().ContainSingle(a => a.Operation == "settings.repeatable" && a.Outcome == AuditOutcome.Failed);
    }

    [Fact]
    public async Task AuditedRepeatable_ReusedId_WritesOneFailedRecord()
    {
        // Arrange
        var (host, _, _, clock) = CreateHost();
        await using var _ = host;
        var opId = Guid.CreateVersion7(clock.GetUtcNow());
        await DispatchAsync(host, new AuditedRepeatable(opId, "original"));

        // Act
        var reused = await DispatchAsync(host, new AuditedRepeatable(opId, "changed"));

        // Assert
        reused.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("operation.reused");
        var audits = host.Audits().Where(a => a.Operation == "settings.repeatable").ToList();
        audits.Should().HaveCount(2);
        audits.Count(a => a.Outcome == AuditOutcome.Succeeded).Should().Be(1);
        audits.Count(a => a.Outcome == AuditOutcome.Failed).Should().Be(1);
    }

    [Fact]
    public async Task AuditedRepeatable_ExpiredId_WritesOneFailedRecord()
    {
        // Arrange
        var (host, _, _, clock) = CreateHost();
        await using var _ = host;
        var expiredId = Guid.CreateVersion7(clock.GetUtcNow().AddDays(-10));

        // Act
        var expired = await DispatchAsync(host, new AuditedRepeatable(expiredId, "old"));

        // Assert
        expired.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("operation.expired");
        host.Audits().Should().ContainSingle(a => a.Operation == "settings.repeatable" && a.Outcome == AuditOutcome.Failed);
    }

    [Fact]
    public async Task AuditedRepeatable_MalformedId_WritesNoAuditRecord()
    {
        // Arrange
        var (host, _, _, _) = CreateHost();
        await using var _ = host;

        // Act
        var malformed = await DispatchAsync(host, new AuditedRepeatable(Guid.NewGuid(), "v1"));

        // Assert
        malformed.Should().BeLeft().Which.Should().BeOfType<MalformedMessageException>();
        host.Audits().Should().BeEmpty();
    }

    [Fact]
    public async Task AuditedRepeatable_ReplayWithoutPermission_WritesOneDeniedRecord()
    {
        // Arrange
        var (host, behavior, _, clock) = CreateHost();
        await using var _ = host;
        var opId = Guid.CreateVersion7(clock.GetUtcNow());
        await DispatchAsync(host, new AuditedRepeatable(opId, "v1"));
        behavior.DenyPermission = true;

        // Act
        var denied = await DispatchAsync(host, new AuditedRepeatable(opId, "v1"));

        // Assert
        denied.Should().BeLeft().Which.Should().BeOfType<UnauthorizedAccessException>();
        var audits = host.Audits().Where(a => a.Operation == "settings.repeatable").ToList();
        audits.Should().HaveCount(2);
        audits.Count(a => a.Outcome == AuditOutcome.Succeeded).Should().Be(1);
        audits.Count(a => a.Outcome == AuditOutcome.Denied).Should().Be(1);
    }
}
