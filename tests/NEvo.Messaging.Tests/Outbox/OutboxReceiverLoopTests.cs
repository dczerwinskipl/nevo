using System.Collections.Concurrent;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Messaging.Context;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.Tests.Outbox;

/// <summary>What one delivery loop asks of the store, with a store that is scripted and records the calls.</summary>
public sealed class OutboxReceiverLoopTests
{
    private const string Receiver = "availability";

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(8, 256)]
    [InlineData(9, 300)]
    [InlineData(1000, 300)]
    public void PausesStartAtOneSecond_AndDoubleUpToTheMaximum(int earlierPauses, int seconds) =>
        OutboxBackoff.Pause(earlierPauses, TimeSpan.FromMinutes(5)).Should().Be(TimeSpan.FromSeconds(seconds));

    [Fact]
    public async Task TheReceiverIsPaused_AfterThreeDifferentEventsThatWereNotReached_AndTheOthersAreReleased()
    {
        var rig = new Rig("notReached", "notReached", "notReached", "ok", "ok");

        await rig.RunAsync();

        rig.Store.Calls.Should().Equal("Defer 0", "Defer 1", "Defer 2", "Release 3", "Release 4");
    }

    [Theory]
    [InlineData("notReached", "notReached", "ok", "notReached", "notReached")]
    [InlineData("unavailable", "unavailable", "unavailable", "unavailable", "ok")]
    [InlineData("notReached", "notReached", "refused", "unavailable", "ok")]
    public async Task TheReceiverIsNotPaused_Otherwise(params string[] answers)
    {
        var rig = new Rig(answers);

        await rig.RunAsync();

        rig.Sent.Should().HaveCount(5);
        rig.Store.Calls.Should().NotContain(c => c.StartsWith("Release"));
    }

    [Fact]
    public async Task TheSameEventThatIsNotReachedAgain_DoesNotPauseTheReceiver()
    {
        var rig = new Rig("notReached", "ok");
        rig.Store.Batches.Enqueue([rig.Deliveries[0]]);
        rig.Store.Batches.Enqueue([rig.Deliveries[0]]);
        rig.Store.Batches.Enqueue([rig.Deliveries[0], rig.Deliveries[1]]);
        rig.Store.Batches.TryDequeue(out _);

        await rig.RunAsync();

        rig.Store.Calls.Should().Equal("Defer 0", "Defer 0", "Defer 0", "Complete 1");
    }

    [Fact]
    public async Task ASuccessThatCannotBeRecordedAtFirst_IsRecordedAgain_AndNotSentAgain()
    {
        var rig = new Rig("ok", "ok");
        rig.Store.FailingSettles = 2;

        await rig.RunAsync();

        rig.Sent.Should().Equal("0", "1");
        rig.Store.Calls.Should().Equal("Complete 0", "Complete 0", "Complete 0", "Complete 1");
    }

    [Fact]
    public async Task AnOutcomeThatCannotBeRecordedAtAll_IsGivenUpAfterSomeTries()
    {
        var rig = new Rig("refused", "ok");
        rig.Store.FailingSettles = 5;

        await rig.RunAsync();

        rig.Store.Calls.Should().Equal("Fail 0", "Fail 0", "Fail 0", "Fail 0", "Fail 0", "Complete 1");
    }

    [Fact]
    public async Task ALaterRowOfABatch_IsReleased_WhenLessThanHalfOfItsLeaseIsLeft()
    {
        var rig = new Rig("ok", "ok");
        rig.Store.Batches.Clear();
        rig.Store.Batches.Enqueue([.. rig.Deliveries.Select(d => d with { LeasedUntil = DateTime.UtcNow + TimeSpan.FromSeconds(10) })]);

        await rig.RunAsync();

        rig.Store.Calls.Should().Equal("Complete 0", "Release 1");
    }

    [Fact]
    public async Task WhenTheHostStops_TheRowsAreReleased_WithoutTheCancelledToken()
    {
        var rig = new Rig("hang", "ok");

        await rig.RunAsync(stopOnFirstSend: true);

        rig.Store.Calls.Should().Equal("Release 0", "Release 1");
        rig.Store.SettledWithACancelledToken.Should().BeFalse();
    }

    private sealed class Rig
    {
        private readonly CancellationTokenSource _stop = new();
        private bool _stopOnFirstSend;

        public Rig(params string[] answers)
        {
            Deliveries = answers.Select((answer, number) => new OutboxDelivery(
                new MessageEnvelopeDto(Guid.NewGuid(), answer, number.ToString(), new MessageContextHeaders()),
                Receiver, 0, 0, Guid.NewGuid(), DateTime.UtcNow + TimeSpan.FromSeconds(30))).ToList();
            Store = new Store(_stop);
            Store.Batches.Enqueue(Deliveries);
        }

        public List<OutboxDelivery> Deliveries { get; }

        public Store Store { get; }

        public ConcurrentQueue<string> Sent { get; } = new();

        /// <summary>Runs until the script of the store is used up.</summary>
        public async Task RunAsync(bool stopOnFirstSend = false)
        {
            _stopOnFirstSend = stopOnFirstSend;
            var services = new ServiceCollection();
            services.AddMessages();
            services.AddSingleton<IOutboxDeliveryStore>(Store);
            services.AddScoped<IOutboxTransport>(_ => new Transport(this));
            await using var provider = services.BuildServiceProvider();
            var options = new OutboxDeliveryOptions { PollInterval = TimeSpan.FromMilliseconds(1), MaxPause = TimeSpan.FromMilliseconds(1) };
            var loop = new OutboxReceiverLoop(Receiver, provider.GetRequiredService<IServiceScopeFactory>(), options, TimeProvider.System, NullLogger.Instance);

            await loop.RunAsync(_stop.Token).WaitAsync(TimeSpan.FromSeconds(30));
        }

        private sealed class Transport(Rig rig) : IOutboxTransport
        {
            public string Receiver => OutboxReceiverLoopTests.Receiver;

            public async Task<Either<Exception, Unit>> SendAsync(MessageEnvelopeDto message, CancellationToken cancellationToken)
            {
                rig.Sent.Enqueue(message.Payload);
                if (rig._stopOnFirstSend)
                    await rig._stop.CancelAsync();

                switch (message.MessageType)
                {
                    case "ok":
                        return Unit.Default;
                    case "notReached":
                        return new MessageReceiverUnavailableException(Receiver, false, new HttpRequestException());
                    case "unavailable":
                        return new MessageReceiverUnavailableException(Receiver, true, new TimeoutException());
                    case "hang":
                        await Task.Delay(Timeout.Infinite, cancellationToken);
                        return Unit.Default;
                    default:
                        return new InvalidOperationException(message.MessageType);
                }
            }
        }
    }

    private sealed class Store(CancellationTokenSource stop) : IOutboxDeliveryStore
    {
        public Queue<IReadOnlyList<OutboxDelivery>> Batches { get; } = new();

        public List<string> Calls { get; } = [];

        public int FailingSettles { get; set; }

        public bool SettledWithACancelledToken { get; private set; }

        public async Task<Either<Exception, IReadOnlyList<OutboxDelivery>>> LeaseAsync(IReadOnlyCollection<string> receivers, int count, TimeSpan duration, CancellationToken cancellationToken = default)
        {
            if (Batches.TryDequeue(out var batch))
                return Either<Exception, IReadOnlyList<OutboxDelivery>>.Right(batch);

            await stop.CancelAsync();
            return Either<Exception, IReadOnlyList<OutboxDelivery>>.Right([]);
        }

        private Task<Either<Exception, bool>> Settle(string call, OutboxDelivery delivery, CancellationToken cancellationToken)
        {
            Calls.Add($"{call} {delivery.Message.Payload}");
            SettledWithACancelledToken |= cancellationToken.IsCancellationRequested;
            return Task.FromResult(FailingSettles-- > 0
                ? Either<Exception, bool>.Left(new InvalidOperationException("deadlock victim"))
                : Either<Exception, bool>.Right(true));
        }

        public Task<Either<Exception, bool>> CompleteAsync(OutboxDelivery delivery, CancellationToken cancellationToken = default) => Settle("Complete", delivery, cancellationToken);
        public Task<Either<Exception, bool>> ReleaseAsync(OutboxDelivery delivery, CancellationToken cancellationToken = default) => Settle("Release", delivery, cancellationToken);
        public Task<Either<Exception, bool>> DeferAsync(OutboxDelivery delivery, string error, DateTime retryAt, CancellationToken cancellationToken = default) => Settle("Defer", delivery, cancellationToken);
        public Task<Either<Exception, bool>> FailAsync(OutboxDelivery delivery, string error, DateTime? retryAt, CancellationToken cancellationToken = default) => Settle("Fail", delivery, cancellationToken);

        public Task<Either<Exception, Unit>> SaveAsync(MessageEnvelopeDto message, IReadOnlyCollection<string> receivers, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Either<Exception, IReadOnlyList<UndeliveredEvent>>> GetUndeliveredAsync(int count, string? receiver = null, string? key = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Either<Exception, bool>> RetryAsync(Guid messageId, string receiver, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Either<Exception, bool>> DiscardAsync(Guid messageId, string receiver, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
