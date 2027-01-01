using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FluentAssertions;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Strategies;
using NEvo.Messaging.Operations;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.Tests.Operations;

public sealed class RepeatableOperationsTests
{
    public sealed record SampleResult(string Value, int Number);

    [Transactional(TransactionPropagation.Required)]
    public sealed record RepeatableWithResult(Guid OperationId, string Name, int Count) : Message<SampleResult>, IRepeatableMessage;
    [Transactional(TransactionPropagation.Required)]
    public sealed record RepeatableVoid(Guid OperationId, string Name) : Message, IRepeatableMessage;
    [Transactional(TransactionPropagation.Required)]
    public sealed record OrdinaryMessage(string Name) : Message<string>;
    [Transactional(TransactionPropagation.Required)]
    public sealed record OuterRepeatable(Guid OperationId, RepeatableVoid Inner) : Message<string>, IRepeatableMessage;
    public sealed record RepeatableEvent(Guid OperationId, string Name) : Event, IRepeatableMessage;

    public abstract record ShapePayload;
    public sealed record CirclePayload(int Radius) : ShapePayload;
    public sealed record SquarePayload(int Side) : ShapePayload;

    [Transactional(TransactionPropagation.Required)]
    public sealed record PolymorphicRepeatable(Guid OperationId, ShapePayload Shape) : Message<string>, IRepeatableMessage;

    [Transactional(TransactionPropagation.Required)]
    public sealed record TupleRepeatable(Guid OperationId, (int Count, string Label) Pair) : Message<string>, IRepeatableMessage;

    [Transactional(TransactionPropagation.Suppress)]
    public sealed record SuppressedOuterMessage(RepeatableWithResult Inner) : Message<string>;

    [JsonConverter(typeof(OpaqueCodeConverter))]
    public sealed class OpaqueCode(string raw)
    {
        private readonly string _raw = raw;
        internal string Raw => _raw;
    }

    private sealed class OpaqueCodeConverter : JsonConverter<OpaqueCode>
    {
        public override OpaqueCode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => new(reader.GetString()!);

        public override void Write(Utf8JsonWriter writer, OpaqueCode value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.Raw);
    }

    public sealed class UnserializableOpaque(string hidden)
    {
        private readonly string _hidden = hidden;
        public override string ToString() => _hidden;
    }

    public sealed record JsonElementRepeatable(Guid OperationId, JsonElement Payload) : Message<string>, IRepeatableMessage;
    public sealed record JsonObjectRepeatable(Guid OperationId, JsonObject Payload) : Message<string>, IRepeatableMessage;
    public sealed record ConverterRepeatable(Guid OperationId, OpaqueCode Code) : Message<string>, IRepeatableMessage;
    public sealed record ScalarsRepeatable(Guid OperationId, Int128 Large, Half Small, ReadOnlyMemory<byte> Bytes, BigInteger Big) : Message<string>, IRepeatableMessage;
    public sealed record UnserializableRepeatable(Guid OperationId, UnserializableOpaque Secret) : Message<string>, IRepeatableMessage;

    // Non-sealed types for F9 verification
    public interface INamedPayload { string Name { get; } }
    public record UnsealedPayload(string Name) : INamedPayload;
    public record UnsealedRepeatableMessage(Guid OperationId, string Name) : Message<string>, IRepeatableMessage;
    public sealed record UnsealedMembersRepeatable(
        Guid OperationId,
        UnsealedPayload Direct,
        INamedPayload ViaInterface,
        List<UnsealedPayload> InList,
        Tuple<int, string> ClassicTuple,
        Uri Endpoint) : Message<string>, IRepeatableMessage;

    public class UnsealedOpaque(string hidden)
    {
        private readonly string _hidden = hidden;
        public override string ToString() => _hidden;
    }

    public sealed record UnsealedOpaqueRepeatable(Guid OperationId, UnsealedOpaque Secret) : Message<string>, IRepeatableMessage;

    public sealed record JsonIgnoredPropertyRepeatable(Guid OperationId, string Name, [property: JsonIgnore] Guid HotelId)
        : Message<string>, IRepeatableMessage;

    private sealed class ManualTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    private sealed class StubCaller(Func<string> getCaller) : IOperationCaller
    {
        public Either<Exception, string> Identify(IMessageHandler handler, IMessage message, IMessageContext context)
            => getCaller();
    }

    private sealed class InMemoryOperationStore : IOperationStore
    {
        public ConcurrentDictionary<OperationKey, OperationEntry> Entries { get; } = new();
        public Func<OperationEntry, Either<Exception, Option<OperationEntry>>?>? OnClaim { get; set; }
        public int ClaimCalls { get; private set; }

        public Task<Either<Exception, Option<OperationEntry>>> ClaimAsync(OperationEntry entry, CancellationToken cancellationToken)
        {
            ClaimCalls++;
            if (OnClaim?.Invoke(entry) is { } custom)
            {
                return Task.FromResult(custom);
            }

            if (Entries.TryGetValue(entry.Key, out var existing))
            {
                return Task.FromResult<Either<Exception, Option<OperationEntry>>>(Option<OperationEntry>.Some(existing));
            }

            if (!Entries.TryAdd(entry.Key, entry))
            {
                return Task.FromResult<Either<Exception, Option<OperationEntry>>>(Option<OperationEntry>.Some(Entries[entry.Key]));
            }

            return Task.FromResult<Either<Exception, Option<OperationEntry>>>(Option<OperationEntry>.None);
        }

        public Task<Either<Exception, Unit>> SetResultAsync(OperationKey key, string result, CancellationToken cancellationToken)
        {
            Entries.AddOrUpdate(
                key,
                _ => throw new InvalidOperationException("Missing claimed entry."),
                (_, existing) => existing with { Result = result });
            return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
        }

        public Task<Either<Exception, int>> RemoveAsync(DateTimeOffset before, int atMost, CancellationToken cancellationToken)
        {
            var keys = Entries.Values.Where(e => e.ExpiresAt < before).Take(atMost).Select(e => e.Key).ToList();
            var removed = keys.Count(k => Entries.TryRemove(k, out _));
            return Task.FromResult<Either<Exception, int>>(removed);
        }
    }

    private sealed class Probe
    {
        public int Invocations { get; set; }
        public Func<RepeatableWithResult, Either<Exception, SampleResult>> OnResult { get; set; }
            = msg => new SampleResult(msg.Name, msg.Count);
        public Func<RepeatableVoid, Either<Exception, Unit>> OnVoid { get; set; }
            = _ => Unit.Default;
        public Func<OrdinaryMessage, Either<Exception, string>> OnOrdinary { get; set; }
            = msg => msg.Name;
    }

    private sealed class DelegateHandler<TMessage>(
        Func<TMessage, IMessageContext, CancellationToken, Task<Either<Exception, object>>> handle) : IMessageHandler
        where TMessage : IMessage
    {
        public MessageHandlerDescription HandlerDescription { get; } = new(
            typeof(DelegateHandler<TMessage>).FullName!,
            typeof(DelegateHandler<TMessage>),
            typeof(TMessage),
            null,
            null,
            null);

        public Task<Either<Exception, object>> HandleAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken)
            => handle((TMessage)message, context, cancellationToken);
    }

    private sealed class StaticHandlerProvider(params IMessageHandler[] handlers) : IMessageHandlerProvider
    {
        public IDictionary<Type, IEnumerable<IMessageHandler>> GetMessageHandlers() =>
            handlers.GroupBy(h => h.HandlerDescription.MessageType)
                .ToDictionary(g => g.Key, g => g.AsEnumerable());
    }

    private sealed class TestProcessingStrategy(
        IMessageHandlerRegistry registry,
        IEnumerable<MessageProcessingHandlerMiddlewareConfig> handlerMiddlewares)
        : IMessageProcessingStrategy, IMessageProcessingStrategyWithResult
    {
        private readonly MiddlewareHandler<(IMessageHandler MessageHandler, IMessage Message, IMessageContext Context), Either<Exception, object>> _pipeline = new(handlerMiddlewares);

        public bool ShouldApply(IMessage message, IMessageContext context) => true;
        public bool ShouldApply<TResult>(IMessage<TResult> message, IMessageContext context) => true;

        public Task<Either<Exception, Unit>> ProcessMessageAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken) =>
            registry.GetMessageHandler(message)
                .BindAsync(handler => _pipeline.ExecuteAsync(
                    (input, ct) => input.MessageHandler.HandleAsync(input.Message, input.Context, ct),
                    (handler, message, context),
                    cancellationToken))
                .MapAsync(_ => Unit.Default);

        public Task<Either<Exception, TResult>> ProcessMessageWithResultAsync<TResult>(IMessage<TResult> message, IMessageContext context, CancellationToken cancellationToken) =>
            registry.GetMessageHandler(message)
                .BindAsync(handler => _pipeline.ExecuteAsync(
                    (input, ct) => input.MessageHandler.HandleAsync(input.Message, input.Context, ct),
                    (handler, message, context),
                    cancellationToken))
                .MapAsync(o => (TResult)o);
    }

    private static T RightValue<T>(Either<Exception, T> either)
    {
        either.IsRight.Should().BeTrue(either.Match(Right: _ => "", Left: e => $"expected Right but got Left({e.GetType().Name}: {e.Message})"));
        return either.Match(Right: v => v, Left: _ => throw new InvalidOperationException());
    }

    private static Exception LeftError<T>(Either<Exception, T> either)
    {
        either.IsLeft.Should().BeTrue("expected Left");
        return either.Match(Right: _ => throw new InvalidOperationException(), Left: e => e);
    }

    /// <summary>Minimal in-memory transaction provider so rollback removes uncommitted claims from InMemoryOperationStore.</summary>
    private sealed class RecordingTransactionProvider(InMemoryOperationStore store) : ITransactionProvider
    {
        public async Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(
            TransactionOptions options,
            Func<ITransactionBoundary, CancellationToken, Task<Either<Exception, TResult>>> action,
            CancellationToken cancellationToken = default)
        {
            var snapshot = new Dictionary<OperationKey, OperationEntry>(store.Entries);
            var boundary = new FakeBoundary(options.StoreKey);
            var result = await action(boundary, cancellationToken);
            if (result.IsLeft || boundary.IsRollbackOnly)
            {
                store.Entries.Clear();
                foreach (var kv in snapshot)
                {
                    store.Entries[kv.Key] = kv.Value;
                }

                boundary.State = TransactionCompletionState.RolledBack;
                return result.IsLeft ? result : (boundary.RollbackReason ?? new InvalidOperationException("Rolled back."));
            }

            boundary.State = TransactionCompletionState.Committed;
            return result;
        }

        public bool IsTransientFailure(Exception exception, TransactionCompletionState completionState)
            => completionState == TransactionCompletionState.RolledBack
               && exception is ConcurrencyConflictException && exception.GetType() == typeof(ConcurrencyConflictException);

        public Exception TranslateConflict(Exception exception) => exception;

        private sealed class FakeBoundary(string? storeKey) : ITransactionBoundary
        {
            public Guid TransactionId { get; } = Guid.NewGuid();
            public string? StoreKey { get; } = storeKey;
            public System.Data.IsolationLevel? IsolationLevel => null;
            public bool IsRollbackOnly { get; private set; }
            public Exception? RollbackReason { get; private set; }
            public TransactionCompletionState State { get; set; } = TransactionCompletionState.Active;
            public void MarkRollbackOnly(Exception? reason = null) { IsRollbackOnly = true; RollbackReason ??= reason; }
            public Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default)
                => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
        }
    }

    private sealed class TestRig : IAsyncDisposable
    {
        public ManualTimeProvider Clock { get; } = new(new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero));
        public InMemoryOperationStore Store { get; } = new();
        public Probe Probe { get; } = new();
        public string CurrentCaller { get; set; } = "user:alice";
        public ServiceProvider Provider { get; }

        public TestRig(
            bool registerOperations = true,
            bool registerStore = true,
            bool registerCaller = true,
            TimeSpan? retention = null,
            bool enableRetry = false)
        {
            var services = new ServiceCollection();
            services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton(Probe);
            services.AddMessages();
            services.AddScoped<IMessageProcessingStrategy, TestProcessingStrategy>();
            services.AddScoped<IMessageProcessingStrategyWithResult, TestProcessingStrategy>();
            services.AddTransactionalExecution();
            services.AddScoped<ITransactionProvider>(_ => new RecordingTransactionProvider(Store));
            services.AddTransactionalMessaging(o =>
            {
                if (enableRetry)
                {
                    o.DefaultRetryMode = TransactionRetryMode.Enabled;
                    o.Retry.MaxRetryAttempts = 2;
                    o.Retry.BaseDelay = TimeSpan.FromMilliseconds(1);
                    o.Retry.MaxDelay = TimeSpan.FromMilliseconds(2);
                    o.Retry.UseJitter = false;
                }
            });

            if (registerOperations)
            {
                services.AddOperations(o =>
                {
                    if (retention is { } r)
                    {
                        o.Retention = r;
                    }
                });
            }

            if (registerStore)
            {
                services.AddSingleton<IOperationStore>(Store);
            }

            if (registerCaller)
            {
                services.AddSingleton<IOperationCaller>(new StubCaller(() => CurrentCaller));
            }

            services.AddSingleton<IMessageHandlerProvider>(sp => new StaticHandlerProvider(
                new DelegateHandler<RepeatableWithResult>((msg, _, _) =>
                {
                    Probe.Invocations++;
                    return Task.FromResult(Probe.OnResult(msg).Map(v => (object)v));
                }),
                new DelegateHandler<RepeatableVoid>((msg, _, _) =>
                {
                    Probe.Invocations++;
                    return Task.FromResult(Probe.OnVoid(msg).Map(v => (object)v));
                }),
                new DelegateHandler<OrdinaryMessage>((msg, _, _) =>
                {
                    Probe.Invocations++;
                    return Task.FromResult(Probe.OnOrdinary(msg).Map(v => (object)v));
                }),
                new DelegateHandler<OuterRepeatable>(async (msg, ctx, ct) =>
                {
                    Probe.Invocations++;
                    var processor = ctx.ServiceProvider.GetRequiredService<IMessageProcessor>();
                    var inner = await processor.ProcessMessageAsync(msg.Inner, ctx, ct);
                    return inner.Map(_ => (object)"outer-done");
                }),
                new DelegateHandler<SuppressedOuterMessage>(async (msg, ctx, ct) =>
                {
                    var executor = ctx.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
                    var processor = ctx.ServiceProvider.GetRequiredService<IMessageProcessor>();
                    var inner = await executor.ExecuteAsync(
                        txCt => processor.ProcessMessageAsync(msg.Inner, ctx, txCt),
                        ct);
                    return inner.Map(v => (object)v.Value);
                })));

            Provider = services.BuildServiceProvider();
        }

        public async Task<Either<Exception, T>> ProcessAsync<T>(IMessage<T> message)
        {
            await using var scope = Provider.CreateAsyncScope();
            var processor = scope.ServiceProvider.GetRequiredService<IMessageProcessor>();
            var context = scope.ServiceProvider.GetRequiredService<IMessageContextProvider>().CreateContext();
            return await processor.ProcessMessageAsync(message, context, CancellationToken.None);
        }

        public async Task<Either<Exception, Unit>> ProcessAsync(IMessage message)
        {
            await using var scope = Provider.CreateAsyncScope();
            var processor = scope.ServiceProvider.GetRequiredService<IMessageProcessor>();
            var context = scope.ServiceProvider.GetRequiredService<IMessageContextProvider>().CreateContext();
            return await processor.ProcessMessageAsync(message, context, CancellationToken.None);
        }

        public ValueTask DisposeAsync() => Provider.DisposeAsync();
    }

    [Fact]
    public void StageConstants_OperationStages_AreBoth350()
    {
        MessageProcessingStage.Operation.Should().Be(350);
        MessageProcessingHandlerStage.Operation.Should().Be(350);
    }

    [Fact]
    public void StartupValidation_RepeatableHandlerWithoutAddOperations_ThrowsInvalidOperationException()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddSingleton(new Probe());
        services.AddMessages();
        services.AddSingleton<IMessageHandlerProvider>(new StaticHandlerProvider(
            new DelegateHandler<RepeatableVoid>((_, _, _) => Task.FromResult<Either<Exception, object>>(Unit.Default))));
        using var provider = services.BuildServiceProvider();
        var validator = provider.GetServices<IValidateOptions<RepeatableMessageRegistrationValidation>>().Single();

        // Act
        var act = () => validator.Validate(null, new RepeatableMessageRegistrationValidation());

        // Assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*AddOperations()*")
            .WithMessage($"*{nameof(RepeatableVoid)}*");
    }

    [Fact]
    public async Task ProcessMessageAsync_RepeatableWithoutAddOperations_ReturnsInvalidOperationException()
    {
        // Arrange
        await using var rig = new TestRig(registerOperations: false);
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());

        // Act
        var result = await rig.ProcessAsync(new RepeatableVoid(id, "test"));

        // Assert
        LeftError(result).Should().BeOfType<InvalidOperationException>()
            .Which.Message.Should().Contain("AddOperations()");
        rig.Probe.Invocations.Should().Be(0);
    }

    [Fact]
    public async Task ProcessMessageAsync_MissingOperationStore_ReturnsInvalidOperationException()
    {
        // Arrange
        await using var rig = new TestRig(registerStore: false);
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());

        // Act
        var result = await rig.ProcessAsync(new RepeatableVoid(id, "test"));

        // Assert
        LeftError(result).Should().BeOfType<InvalidOperationException>()
            .Which.Message.Should().Contain("IOperationStore");
        rig.Probe.Invocations.Should().Be(0);
    }

    [Fact]
    public async Task ProcessMessageAsync_MissingOperationCaller_ReturnsInvalidOperationException()
    {
        // Arrange
        await using var rig = new TestRig(registerCaller: false);
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());

        // Act
        var result = await rig.ProcessAsync(new RepeatableVoid(id, "test"));

        // Assert
        LeftError(result).Should().BeOfType<InvalidOperationException>()
            .Which.Message.Should().Contain("IOperationCaller");
        rig.Probe.Invocations.Should().Be(0);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("v4")]
    [InlineData("future")]
    public async Task ProcessMessageAsync_MalformedOrFutureOperationId_ReturnsMalformedMessageExceptionWithoutTouchingStore(string kind)
    {
        // Arrange
        await using var rig = new TestRig();
        var id = kind switch
        {
            "empty" => Guid.Empty,
            "v4" => Guid.NewGuid(),
            "future" => Guid.CreateVersion7(rig.Clock.GetUtcNow().AddDays(1).AddSeconds(1)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        // Act
        var result = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 2));

        // Assert
        var error = LeftError(result).Should().BeOfType<MalformedMessageException>().Subject;
        error.Code.Should().Be("operation.malformed");
        rig.Probe.Invocations.Should().Be(0);
        rig.Store.ClaimCalls.Should().Be(0);
    }

    [Fact]
    public async Task ProcessMessageAsync_SlightlyFutureUuidV7WithinOneDay_SucceedsAndComputesExpiresAtFromIdTimestamp()
    {
        // Arrange
        await using var rig = new TestRig(retention: TimeSpan.FromDays(7));
        var futureTs = rig.Clock.GetUtcNow().AddHours(12);
        var id = Guid.CreateVersion7(futureTs);

        // Act
        var result = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 2));

        // Assert
        RightValue(result).Should().Be(new SampleResult("oak", 2));
        var stored = rig.Store.Entries.Values.Single();
        stored.ExpiresAt.Should().BeCloseTo(futureTs.AddDays(7), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task ProcessMessageAsync_SameOperationSentTwice_ExecutesOnceReturnsSameResultAndTagsActivity()
    {
        // Arrange
        await using var rig = new TestRig();
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());
        var first = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 3));

        using var source = new ActivitySource("NEvo.Messaging.Tests.Operations");
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == source.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData
        };
        ActivitySource.AddActivityListener(listener);
        using var activity = source.StartActivity("replay");

        // Act
        var second = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 3));

        // Assert
        RightValue(first).Should().Be(new SampleResult("oak", 3));
        RightValue(second).Should().Be(new SampleResult("oak", 3));
        rig.Probe.Invocations.Should().Be(1);
        activity?.GetTagItem("nevo.operation.replayed").Should().Be(true);
    }

    [Fact]
    public async Task ProcessMessageAsync_VoidRepeatableSentTwice_ExecutesOnceAndReplaysUnit()
    {
        // Arrange
        await using var rig = new TestRig();
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());
        await rig.ProcessAsync(new RepeatableVoid(id, "delete-1"));

        // Act
        var second = await rig.ProcessAsync(new RepeatableVoid(id, "delete-1"));

        // Assert
        RightValue(second).Should().Be(Unit.Default);
        rig.Probe.Invocations.Should().Be(1);
    }

    [Fact]
    public async Task ProcessMessageAsync_SameIdWithDifferentContentsOrMessageType_RefusesAsReusedAndKeepsOriginalOutcome()
    {
        // Arrange
        await using var rig = new TestRig();
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());
        await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 2));

        // Act
        var differentContent = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 9));
        var differentType = await rig.ProcessAsync(new RepeatableVoid(id, "oak"));
        var replayOriginal = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 2));

        // Assert
        LeftError(differentContent).Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("operation.reused");
        LeftError(differentType).Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("operation.reused");
        RightValue(replayOriginal).Should().Be(new SampleResult("oak", 2));
        rig.Probe.Invocations.Should().Be(1);
    }

    [Fact]
    public async Task ProcessMessageAsync_ExpiredOperationId_RefusesAsExpiredEvenWhenStored()
    {
        // Arrange
        await using var rig = new TestRig(retention: TimeSpan.FromDays(7));
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());
        await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 2));
        rig.Clock.Advance(TimeSpan.FromDays(7).Add(TimeSpan.FromSeconds(1)));

        // Act
        var expiredReplay = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 2));
        var expiredNew = await rig.ProcessAsync(new RepeatableWithResult(
            Guid.CreateVersion7(rig.Clock.GetUtcNow().AddDays(-8)), "pine", 1));

        // Assert
        LeftError(expiredReplay).Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("operation.expired");
        LeftError(expiredNew).Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("operation.expired");
        rig.Probe.Invocations.Should().Be(1);
    }

    [Fact]
    public async Task ProcessMessageAsync_CrossUserSameOperationId_IsCompletelyIndependent()
    {
        // Arrange
        await using var rig = new TestRig();
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());
        rig.CurrentCaller = "user:alice";
        var alice = await rig.ProcessAsync(new RepeatableWithResult(id, "alice-room", 1));

        // Act
        rig.CurrentCaller = "user:bob";
        var bob = await rig.ProcessAsync(new RepeatableWithResult(id, "bob-room", 2));

        // Assert
        RightValue(alice).Should().Be(new SampleResult("alice-room", 1));
        RightValue(bob).Should().Be(new SampleResult("bob-room", 2));
        rig.Probe.Invocations.Should().Be(2);
    }

    [Fact]
    public async Task ProcessMessageAsync_FinalBusinessRefusal_IsRecordedAfterRollbackAndReplayedWithoutRunningHandler()
    {
        // Arrange
        await using var rig = new TestRig();
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());
        rig.Probe.OnResult = _ => new MessageRefusedException("room.not-available", "Taken");
        var first = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 2));

        // Handler would now succeed if called
        rig.Probe.OnResult = msg => new SampleResult(msg.Name, msg.Count);

        // Act
        var second = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 2));

        // Assert
        LeftError(first).Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("room.not-available");
        var replayed = LeftError(second).Should().BeOfType<MessageRefusedException>().Subject;
        replayed.Code.Should().Be("room.not-available");
        replayed.Message.Should().Be("Taken");
        rig.Probe.Invocations.Should().Be(1);
    }

    [Fact]
    public async Task ProcessMessageAsync_OutdatedVersionRefusal_IsRecordedAfterRollbackAndReplayedAsOutdatedVersion()
    {
        // Arrange
        await using var rig = new TestRig();
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());
        rig.Probe.OnResult = _ => new OutdatedVersionException("Stale version");
        var first = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 2));
        rig.Probe.OnResult = msg => new SampleResult(msg.Name, msg.Count);

        // Act
        var second = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 2));

        // Assert
        LeftError(first).Should().BeOfType<OutdatedVersionException>();
        LeftError(second).Should().BeOfType<OutdatedVersionException>()
            .Which.Message.Should().Be("Stale version");
        rig.Probe.Invocations.Should().Be(1);
    }

    [Fact]
    public async Task ProcessMessageAsync_NonFinalFailureNotFoundOrUnexpected_LeavesNoRecordAndAllowsRetryWithOtherContents()
    {
        // Arrange
        await using var rig = new TestRig();
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());
        rig.Probe.OnResult = _ => new ResourceNotFoundException("Not found");
        var first = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 2));

        rig.Probe.OnResult = msg => new SampleResult(msg.Name, msg.Count);

        // Act
        var second = await rig.ProcessAsync(new RepeatableWithResult(id, "pine", 5));

        // Assert
        LeftError(first).Should().BeOfType<ResourceNotFoundException>();
        RightValue(second).Should().Be(new SampleResult("pine", 5));
        rig.Probe.Invocations.Should().Be(2);
    }

    [Fact]
    public async Task ProcessMessageAsync_FailedRefusalRecording_StillReturnsOriginalRefusalAndJudgesNextTryAnew()
    {
        // Arrange
        await using var rig = new TestRig();
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());
        rig.Probe.OnResult = _ => new MessageRefusedException("rule.broken", "No");
        rig.Store.OnClaim = entry => entry.Code is not null
            ? Either<Exception, Option<OperationEntry>>.Left(new TimeoutException("Refusal write failed"))
            : (Either<Exception, Option<OperationEntry>>?)null;

        // Act
        var first = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 2));
        rig.Store.OnClaim = null;
        rig.Probe.OnResult = msg => new SampleResult(msg.Name, msg.Count);
        var second = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 2));

        // Assert
        LeftError(first).Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("rule.broken");
        RightValue(second).Should().Be(new SampleResult("oak", 2));
        rig.Probe.Invocations.Should().Be(2);
    }

    [Fact]
    public void StartupValidation_RepeatableEvent_ThrowsInvalidOperationException()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddMessages();
        services.AddOperations();
        services.AddSingleton<IMessageHandlerProvider>(new StaticHandlerProvider(
            new DelegateHandler<RepeatableEvent>((_, _, _) => Task.FromResult<Either<Exception, object>>(Unit.Default))));
        using var provider = services.BuildServiceProvider();
        var validator = provider.GetServices<IValidateOptions<RepeatableMessageRegistrationValidation>>().Single();

        // Act
        var act = () => validator.Validate(null, new RepeatableMessageRegistrationValidation());

        // Assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{nameof(RepeatableEvent)}*")
            .WithMessage("*Event*");
    }

    [Fact]
    public void StartupValidation_RepeatableWithMultipleHandlers_ThrowsInvalidOperationException()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddMessages();
        services.AddOperations();
        services.AddSingleton<IMessageHandlerProvider>(new StaticHandlerProvider(
            new DelegateHandler<RepeatableVoid>((_, _, _) => Task.FromResult<Either<Exception, object>>(Unit.Default)),
            new DelegateHandler<RepeatableVoid>((_, _, _) => Task.FromResult<Either<Exception, object>>(Unit.Default))));
        using var provider = services.BuildServiceProvider();
        var validator = provider.GetServices<IValidateOptions<RepeatableMessageRegistrationValidation>>().Single();

        // Act
        var act = () => validator.Validate(null, new RepeatableMessageRegistrationValidation());

        // Assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{nameof(RepeatableVoid)}*")
            .WithMessage("*exactly one handler*");
    }

    [Fact]
    public void Fingerprint_AbstractPropertyWithDifferentDerivedValues_ProducesDistinctFingerprints()
    {
        // Arrange
        var id = Guid.CreateVersion7();
        var circle = new PolymorphicRepeatable(id, new CirclePayload(5));
        var otherCircle = new PolymorphicRepeatable(id, new CirclePayload(9));
        var square = new PolymorphicRepeatable(id, new SquarePayload(5));

        // Act
        var fpCircle = OperationFingerprint.Compute(circle);
        var fpOtherCircle = OperationFingerprint.Compute(otherCircle);
        var fpSquare = OperationFingerprint.Compute(square);

        // Assert
        fpCircle.Should().NotBe(fpOtherCircle);
        fpCircle.Should().NotBe(fpSquare);
        fpOtherCircle.Should().NotBe(fpSquare);
        OperationFingerprint.Compute(new PolymorphicRepeatable(id, new CirclePayload(5))).Should().Be(fpCircle);
    }

    [Fact]
    public void Fingerprint_ValueTuplePropertyWithDifferentValues_ProducesDistinctFingerprints()
    {
        // Arrange
        var id = Guid.CreateVersion7();
        var first = new TupleRepeatable(id, (1, "alpha"));
        var second = new TupleRepeatable(id, (2, "beta"));
        var same = new TupleRepeatable(id, (1, "alpha"));

        // Act
        var fpFirst = OperationFingerprint.Compute(first);
        var fpSecond = OperationFingerprint.Compute(second);
        var fpSame = OperationFingerprint.Compute(same);

        // Assert
        fpFirst.Should().NotBe(fpSecond);
        fpFirst.Should().Be(fpSame);
    }

    [Fact]
    public void Fingerprint_JsonElementProperty_DistinguishesDifferentJsonAndMatchesEqualJson()
    {
        // Arrange
        var id = Guid.CreateVersion7();
        using var doc1 = JsonDocument.Parse("""{"amount":1}""");
        using var doc2 = JsonDocument.Parse("""{"amount":2}""");
        using var docSame = JsonDocument.Parse("""{"amount":1}""");

        // Act
        var fp1 = OperationFingerprint.Compute(new JsonElementRepeatable(id, doc1.RootElement.Clone()));
        var fp2 = OperationFingerprint.Compute(new JsonElementRepeatable(id, doc2.RootElement.Clone()));
        var fpSame = OperationFingerprint.Compute(new JsonElementRepeatable(id, docSame.RootElement.Clone()));

        // Assert
        fp1.Should().NotBe(fp2);
        fp1.Should().Be(fpSame);
    }

    [Fact]
    public void Fingerprint_JsonObjectProperty_DistinguishesDifferentJsonAndMatchesEqualJson()
    {
        // Arrange
        var id = Guid.CreateVersion7();
        var obj1 = new JsonObject { ["amount"] = 1 };
        var obj2 = new JsonObject { ["amount"] = 2 };
        var objSame = new JsonObject { ["amount"] = 1 };

        // Act
        var fp1 = OperationFingerprint.Compute(new JsonObjectRepeatable(id, obj1));
        var fp2 = OperationFingerprint.Compute(new JsonObjectRepeatable(id, obj2));
        var fpSame = OperationFingerprint.Compute(new JsonObjectRepeatable(id, objSame));

        // Assert
        fp1.Should().NotBe(fp2);
        fp1.Should().Be(fpSame);
    }

    [Fact]
    public void Fingerprint_CustomJsonConverterValueObject_DistinguishesDifferentValuesAndMatchesEqualValues()
    {
        // Arrange
        var id = Guid.CreateVersion7();

        // Act
        var fp1 = OperationFingerprint.Compute(new ConverterRepeatable(id, new OpaqueCode("A-1")));
        var fp2 = OperationFingerprint.Compute(new ConverterRepeatable(id, new OpaqueCode("B-2")));
        var fpSame = OperationFingerprint.Compute(new ConverterRepeatable(id, new OpaqueCode("A-1")));

        // Assert
        fp1.Should().NotBe(fp2);
        fp1.Should().Be(fpSame);
    }

    [Fact]
    public void Fingerprint_BuiltInScalarsInt128HalfReadOnlyMemoryBigInteger_DistinguishesDifferentValuesAndMatchesEqualValues()
    {
        // Arrange
        var id = Guid.CreateVersion7();
        var first = new ScalarsRepeatable(id, (Int128)10, (Half)1.5f, new byte[] { 1, 2 }, new BigInteger(10));
        var diff = new ScalarsRepeatable(id, (Int128)20, (Half)2.5f, new byte[] { 3, 4 }, new BigInteger(20));
        var same = new ScalarsRepeatable(id, (Int128)10, (Half)1.5f, new byte[] { 1, 2 }, new BigInteger(10));

        // Act
        var fp1 = OperationFingerprint.Compute(first);
        var fpDiff = OperationFingerprint.Compute(diff);
        var fpSame = OperationFingerprint.Compute(same);

        // Assert
        fp1.Should().NotBe(fpDiff);
        fp1.Should().Be(fpSame);
    }

    [Fact]
    public void Fingerprint_OpaqueTypeWithPrivateStateAndNoConverter_ReturnsNotSupportedException()
    {
        // Arrange
        var id = Guid.CreateVersion7();
        var msg = new UnserializableRepeatable(id, new UnserializableOpaque("hidden"));

        // Act
        var result = OperationFingerprint.TryCompute(msg);

        // Assert
        LeftError(result).Should().BeOfType<NotSupportedException>();
    }

    [Fact]
    public void Fingerprint_UnsealedMessageType_DistinguishesDifferentContentsAndMatchesEqualContents()
    {
        // Arrange
        var id = Guid.CreateVersion7();

        // Act
        var fp1 = OperationFingerprint.Compute(new UnsealedRepeatableMessage(id, "oak"));
        var fp2 = OperationFingerprint.Compute(new UnsealedRepeatableMessage(id, "pine"));
        var fpSame = OperationFingerprint.Compute(new UnsealedRepeatableMessage(id, "oak"));

        // Assert
        fp1.Should().NotBe(fp2);
        fp1.Should().Be(fpSame);
    }

    [Fact]
    public void Fingerprint_UnsealedPropertyInterfaceListTupleAndUri_DistinguishesEveryDifference()
    {
        // Arrange
        var id = Guid.CreateVersion7();
        var baseline = new UnsealedMembersRepeatable(
            id,
            new UnsealedPayload("a"),
            new UnsealedPayload("b"),
            [new UnsealedPayload("c")],
            Tuple.Create(1, "d"),
            new Uri("https://example.test/one"));

        // Act
        var fpBase = OperationFingerprint.Compute(baseline);
        var fpSame = OperationFingerprint.Compute(baseline with { });
        var fpDirect = OperationFingerprint.Compute(baseline with { Direct = new UnsealedPayload("x") });
        var fpInterface = OperationFingerprint.Compute(baseline with { ViaInterface = new UnsealedPayload("x") });
        var fpList = OperationFingerprint.Compute(baseline with { InList = [new UnsealedPayload("x")] });
        var fpTuple = OperationFingerprint.Compute(baseline with { ClassicTuple = Tuple.Create(2, "d") });
        var fpUri = OperationFingerprint.Compute(baseline with { Endpoint = new Uri("https://example.test/two") });

        // Assert
        fpBase.Should().Be(fpSame);
        fpBase.Should().NotBe(fpDirect);
        fpBase.Should().NotBe(fpInterface);
        fpBase.Should().NotBe(fpList);
        fpBase.Should().NotBe(fpTuple);
        fpBase.Should().NotBe(fpUri);
    }

    [Fact]
    public void Fingerprint_UnsealedClassWithOnlyPrivateState_ReturnsNotSupportedException()
    {
        // Arrange
        var id = Guid.CreateVersion7();
        var msg = new UnsealedOpaqueRepeatable(id, new UnsealedOpaque("secret"));

        // Act
        var result = OperationFingerprint.TryCompute(msg);

        // Assert
        LeftError(result).Should().BeOfType<NotSupportedException>();
    }

    [Fact]
    public void Fingerprint_MessagePropertyWithJsonIgnore_CountsTowardFingerprint()
    {
        // Arrange
        var id = Guid.CreateVersion7();
        var hotelA = Guid.NewGuid();
        var hotelB = Guid.NewGuid();

        // Act
        var fpA = OperationFingerprint.Compute(new JsonIgnoredPropertyRepeatable(id, "oak", hotelA));
        var fpB = OperationFingerprint.Compute(new JsonIgnoredPropertyRepeatable(id, "oak", hotelB));
        var fpSame = OperationFingerprint.Compute(new JsonIgnoredPropertyRepeatable(id, "oak", hotelA));

        // Assert
        fpA.Should().NotBe(fpB);
        fpA.Should().Be(fpSame);
    }

    [Fact]
    public async Task ProcessMessageAsync_SuppressedHandlerOpeningTransactionalExecutorForRepeatable_ReturnsTransactionGuaranteeException()
    {
        // Arrange
        await using var rig = new TestRig();
        var inner = new RepeatableWithResult(Guid.NewGuid(), "invalid-v4-inside-suppress-exec", 1);

        // Act
        var result = await rig.ProcessAsync(new SuppressedOuterMessage(inner));

        // Assert
        LeftError(result).Should().BeOfType<TransactionGuaranteeException>();
        rig.Probe.Invocations.Should().Be(0);
    }

    [Fact]
    public async Task ProcessMessageAsync_RepeatableInsideExternalTransactionalExecutor_ReturnsTransactionGuaranteeException()
    {
        // Arrange
        await using var rig = new TestRig();
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());

        // Act
        Either<Exception, SampleResult> result;
        await using (var scope = rig.Provider.CreateAsyncScope())
        {
            var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
            var processor = scope.ServiceProvider.GetRequiredService<IMessageProcessor>();
            var context = scope.ServiceProvider.GetRequiredService<IMessageContextProvider>().CreateContext();
            result = await executor.ExecuteAsync(
                ct => processor.ProcessMessageAsync(new RepeatableWithResult(id, "oak", 2), context, ct),
                CancellationToken.None);
        }

        // Assert
        LeftError(result).Should().BeOfType<TransactionGuaranteeException>();
        rig.Probe.Invocations.Should().Be(0);
    }

    [Fact]
    public async Task ProcessMessageAsync_CompetingOutcomeDuringRefusalRecordingWithSameFingerprint_ReturnsCompetingOutcome()
    {
        // Arrange
        await using var rig = new TestRig();
        var sameId = Guid.CreateVersion7(rig.Clock.GetUtcNow());
        var sameMsg = new RepeatableWithResult(sameId, "oak", 2);
        var sameFp = OperationFingerprint.Compute(sameMsg);

        rig.Probe.OnResult = _ => new MessageRefusedException("rule.broken", "No");
        rig.Store.OnClaim = entry => entry.Code is not null
            ? Option<OperationEntry>.Some(new OperationEntry(entry.Key, sameFp, entry.ExpiresAt, Result: """{"value":"won","number":7}"""))
            : (Either<Exception, Option<OperationEntry>>?)null;

        // Act
        var outcome = await rig.ProcessAsync(sameMsg);

        // Assert
        RightValue(outcome).Should().Be(new SampleResult("won", 7));
    }

    [Fact]
    public async Task ProcessMessageAsync_CompetingOutcomeDuringRefusalRecordingWithDifferentFingerprint_ReturnsOriginalRefusal()
    {
        // Arrange
        await using var rig = new TestRig();
        var diffId = Guid.CreateVersion7(rig.Clock.GetUtcNow());
        var diffMsg = new RepeatableWithResult(diffId, "oak", 2);

        rig.Probe.OnResult = _ => new MessageRefusedException("rule.broken", "No");
        rig.Store.OnClaim = entry => entry.Code is not null
            ? Option<OperationEntry>.Some(new OperationEntry(entry.Key, "different-fingerprint", entry.ExpiresAt, Result: """{"value":"other","number":9}"""))
            : (Either<Exception, Option<OperationEntry>>?)null;

        // Act
        var outcome = await rig.ProcessAsync(diffMsg);

        // Assert
        LeftError(outcome).Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("rule.broken");
    }

    [Fact]
    public async Task ProcessMessageAsync_NestedRepeatableInsideOuterTransaction_RunsAsOrdinaryMessageWithoutClaiming()
    {
        // Arrange
        await using var rig = new TestRig();
        var outerId = Guid.CreateVersion7(rig.Clock.GetUtcNow());
        var inner = new RepeatableVoid(Guid.NewGuid(), "nested");

        // Act
        var result = await rig.ProcessAsync(new OuterRepeatable(outerId, inner));

        // Assert
        RightValue(result).Should().Be("outer-done");
        rig.Store.Entries.Keys.Should().ContainSingle(k => k.OperationId == outerId);
    }

    [Fact]
    public async Task ProcessMessageAsync_OrdinaryMessage_IsUnaffectedByOperationsRegistration()
    {
        // Arrange
        await using var rig = new TestRig();

        // Act
        var first = await rig.ProcessAsync(new OrdinaryMessage("hello"));
        var second = await rig.ProcessAsync(new OrdinaryMessage("hello"));

        // Assert
        RightValue(first).Should().Be("hello");
        RightValue(second).Should().Be("hello");
        rig.Probe.Invocations.Should().Be(2);
        rig.Store.ClaimCalls.Should().Be(0);
    }

    [Fact]
    public async Task ProcessMessageAsync_ExhaustedConcurrencyRace_WrapsRepeatableMessageAsTryAgain()
    {
        // Arrange
        await using var rig = new TestRig(enableRetry: true);
        rig.Probe.OnResult = _ => new ConcurrencyConflictException("race");
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());

        // Act
        var result = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 1));

        // Assert
        LeftError(result).Should().BeOfType<OperationTryAgainException>();
    }

    [Fact]
    public async Task ProcessMessageAsync_ExhaustedConcurrencyRace_KeepsOrdinaryMessageAsConcurrencyConflict()
    {
        // Arrange
        await using var rig = new TestRig(enableRetry: true);
        rig.Probe.OnOrdinary = _ => new ConcurrencyConflictException("race");

        // Act
        var result = await rig.ProcessAsync(new OrdinaryMessage("oak"));

        // Assert
        LeftError(result).Should().BeOfType<ConcurrencyConflictException>();
    }

    [Fact]
    public async Task ProcessMessageAsync_DatabaseTimeout_WrapsRepeatableMessageAsTryAgain()
    {
        // Arrange
        await using var rig = new TestRig(enableRetry: true);
        rig.Probe.OnResult = _ => new TimeoutException("db timeout");
        var id = Guid.CreateVersion7(rig.Clock.GetUtcNow());

        // Act
        var result = await rig.ProcessAsync(new RepeatableWithResult(id, "oak", 1));

        // Assert
        LeftError(result).Should().BeOfType<OperationTryAgainException>();
    }

    [Fact]
    public async Task ProcessMessageAsync_DatabaseTimeout_KeepsOrdinaryMessageAsTimeoutException()
    {
        // Arrange
        await using var rig = new TestRig(enableRetry: true);
        rig.Probe.OnOrdinary = _ => new TimeoutException("db timeout");

        // Act
        var result = await rig.ProcessAsync(new OrdinaryMessage("oak"));

        // Assert
        LeftError(result).Should().BeOfType<TimeoutException>();
    }
}
