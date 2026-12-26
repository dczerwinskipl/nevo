using System.Collections.Concurrent;
using System.Data.Common;
using LanguageExt;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Iam.Tests;
using NEvo.Messaging.Context;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Transporting;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;
using Status = NEvo.Messaging.EntityFramework.Models.OutboxMessage.OutboxMessageStatus;

namespace NEvo.Messaging.EntityFramework.Tests;

/// <summary>The rules of <see cref="IOutboxDeliveryStore"/>, each on SQLite and on SQL Server.</summary>
public sealed class OutboxDeliveryStoreTests
{
    private const string A = "availability";
    private const string B = "rooms";
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(30);

    private static readonly Dictionary<string, Func<Rig, Task>> Rules = new()
    {
        [nameof(SaveStoresOneRowPerReceiverInTheActiveTransaction)] = SaveStoresOneRowPerReceiverInTheActiveTransaction,
        [nameof(LeaseTakesTheFirstUndeliveredEventOfEachKeyAndReceiver)] = LeaseTakesTheFirstUndeliveredEventOfEachKeyAndReceiver,
        [nameof(LeaseTakesRowsWithTheFewestDeferralsFirstThenInOrder)] = LeaseTakesRowsWithTheFewestDeferralsFirstThenInOrder,
        [nameof(AnEarlierRowCommittedLateWaitsForTheTakenOne)] = AnEarlierRowCommittedLateWaitsForTheTakenOne,
        [nameof(ASetAsideRowHoldsBackItsKeyUntilRetriedOrDiscarded)] = ASetAsideRowHoldsBackItsKeyUntilRetriedOrDiscarded,
        [nameof(ARowThatCannotBeReadIsSetAsideAndDoesNotStopTheOthers)] = ARowThatCannotBeReadIsSetAsideAndDoesNotStopTheOthers,
        [nameof(ReleaseDeferAndFailDifferInWhatTheyCount)] = ReleaseDeferAndFailDifferInWhatTheyCount,
        [nameof(AnEndedLeaseCanBeTakenAgainAndTheFormerHolderCannotSettle)] = AnEndedLeaseCanBeTakenAgainAndTheFormerHolderCannotSettle,
        [nameof(AnEndedLeaseNobodyTookOverStillSettles)] = AnEndedLeaseNobodyTookOverStillSettles,
        [nameof(RetryAndDiscardWorkForEveryUndeliveredRowNobodyHolds)] = RetryAndDiscardWorkForEveryUndeliveredRowNobodyHolds,
        [nameof(GetUndeliveredShowsWaitingAndSetAsideRows)] = GetUndeliveredShowsWaitingAndSetAsideRows,
        [nameof(ACancelledCallIsALeft)] = ACancelledCallIsALeft,
        [nameof(AFailureAfterTheFirstTakenRowReturnsTheRowsTaken)] = AFailureAfterTheFirstTakenRowReturnsTheRowsTaken,
        [nameof(AFailureBeforeAnyRowIsTakenIsALeft)] = AFailureBeforeAnyRowIsTakenIsALeft,
        [nameof(AFailureWhileAnUnreadableRowIsSetAsideReturnsTheRowsTaken)] = AFailureWhileAnUnreadableRowIsSetAsideReturnsTheRowsTaken,
        [nameof(AFailureInsideATransactionIsALeftAndTakesNothing)] = AFailureInsideATransactionIsALeftAndTakesNothing
    };

    public static TheoryData<string> RuleNames => new(Rules.Keys);

    [Theory]
    [MemberData(nameof(RuleNames))]
    public async Task OnSqlite(string rule)
    {
        using var database = new SqliteInMemoryDatabase();
        await using var rig = await Rig.CreateAsync(o => o.UseSqlite(database.Connection));

        await Rules[rule](rig);
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [MemberData(nameof(RuleNames))]
    public async Task OnSqlServer(string rule)
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        await using var rig = await Rig.CreateAsync(o => o.UseSqlServer(database.ConnectionString));

        await Rules[rule](rig);
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoresLeasingAtTheSameTime_NeverGetTheSameRowNorTwoEventsOfOneKey_OnSqlServer(bool readCommittedSnapshot)
    {
        const int keys = 8, eventsPerKey = 6, withoutKey = 40, workers = 8;
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot);
        await using var rig = await Rig.CreateAsync(o => o.UseSqlServer(database.ConnectionString), TimeProvider.System);
        for (var i = 0; i < eventsPerKey; i++)
        {
            for (var key = 0; key < keys; key++)
                await rig.SaveAsync($"{key}/{i}", $"key-{key}", A, B);
        }
        for (var i = 0; i < withoutKey; i++)
            await rig.SaveAsync($"free/{i}", null, A, B);
        const int total = (keys * eventsPerKey + withoutKey) * 2;

        var rows = new ConcurrentDictionary<(Guid, string), bool>();
        var busy = new ConcurrentDictionary<(string, string), bool>();
        var delivered = new ConcurrentQueue<OutboxDelivery>();
        var broken = new ConcurrentQueue<string>();
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await Task.WhenAll(Enumerable.Range(0, workers).Select(_ => Task.Run(async () =>
        {
            while (delivered.Count < total && broken.IsEmpty)
            {
                limit.Token.ThrowIfCancellationRequested();
                var taken = await rig.LeaseAsync([A, B], 10);
                foreach (var delivery in taken)
                {
                    if (!rows.TryAdd((delivery.Message.MessageId, delivery.Receiver), true))
                        broken.Enqueue($"row taken twice: {delivery.Message.Payload} {delivery.Receiver}");
                    if (delivery.Message.PartitionKey is { } key && !busy.TryAdd((delivery.Receiver, key), true))
                        broken.Enqueue($"two events of one key: {delivery.Message.Payload} {delivery.Receiver}");
                }

                // The time a send takes, so that the others lease while these rows are taken.
                await Task.Delay(Random.Shared.Next(1, 20), limit.Token);

                foreach (var delivery in taken)
                {
                    // Before the row is settled: afterwards the next event of the key may be taken at once.
                    delivered.Enqueue(delivery);
                    if (delivery.Message.PartitionKey is { } key)
                        busy.TryRemove((delivery.Receiver, key), out var _);
                    if (!await rig.RunAsync(s => s.CompleteAsync(delivery)))
                        broken.Enqueue($"lease lost: {delivery.Message.Payload} {delivery.Receiver}");
                }
            }
        }, limit.Token)));

        broken.Should().BeEmpty();
        delivered.Should().HaveCount(total);
        foreach (var group in delivered.Where(d => d.Message.PartitionKey is not null).GroupBy(d => (d.Receiver, d.Message.PartitionKey)))
            group.Select(d => int.Parse(d.Message.Payload.Split('/')[1])).Should().BeInAscendingOrder().And.HaveCount(eventsPerKey);
    }

    private static async Task SaveStoresOneRowPerReceiverInTheActiveTransaction(Rig rig)
    {
        var headers = new MessageContextHeaders { ["kept"] = "yes", [ReservedHeaders.Prefix + "user"] = "no" };
        var message = new MessageEnvelopeDto(Guid.NewGuid(), "type", "committed", headers, "room:1");
        await rig.InTransactionAsync(async (store, context) =>
        {
            (await store.SaveAsync(message, [A, B, A])).ExpectRight();
            (await context.OutboxMessages.AsNoTracking().CountAsync()).Should().Be(0, "the rows are staged until the next flush");
        }, commit: true);
        await rig.InTransactionAsync(async (store, context) =>
        {
            (await store.SaveAsync(message with { MessageId = Guid.NewGuid() }, [A, B])).ExpectRight();
            await context.SaveChangesAsync();
        }, commit: false);

        var rows = await rig.RowsAsync();
        rows.Select(r => r.Receiver).Should().BeEquivalentTo(A, B);
        rows.Should().OnlyContain(r => r.MessageId == message.MessageId && r.Status == Status.Created && r.PartitionKey == "room:1");

        var delivery = (await rig.LeaseAsync([A])).Single();
        delivery.Message.Should().BeEquivalentTo(message, o => o.Excluding(m => m.Headers));
        delivery.Message.Headers.Should().Equal(new Dictionary<string, string> { ["kept"] = "yes" });
        delivery.Receiver.Should().Be(A);
        delivery.LeasedUntil.Should().Be(rig.Now + Lease);
    }

    private static async Task LeaseTakesTheFirstUndeliveredEventOfEachKeyAndReceiver(Rig rig)
    {
        await rig.SaveAsync("a1", "a", A, B);
        await rig.SaveAsync("a2", "a", A);
        await rig.SaveAsync("b1", "b", A);
        await rig.SaveAsync("x", null, A);
        await rig.SaveAsync("y", null, A);

        var first = await rig.LeaseAsync([A]);
        first.Select(d => d.Message.Payload).Should().Equal("a1", "b1", "x", "y");
        (await rig.LeaseAsync([A])).Should().BeEmpty("a1 is not delivered yet");
        (await rig.LeaseAsync([B])).Select(d => d.Message.Payload).Should().Equal("a1");

        (await rig.RunAsync(s => s.CompleteAsync(first[0]))).Should().BeTrue();
        (await rig.LeaseAsync([A])).Select(d => d.Message.Payload).Should().Equal("a2");
        (await rig.LeaseAsync([])).Should().BeEmpty();
    }

    private static async Task LeaseTakesRowsWithTheFewestDeferralsFirstThenInOrder(Rig rig)
    {
        foreach (var payload in new[] { "1", "2", "3" })
            await rig.SaveAsync(payload, null, A);
        var first = (await rig.LeaseAsync([A], 1)).Single();
        first.Message.Payload.Should().Be("1");
        await rig.RunAsync(s => s.DeferAsync(first, "down", rig.Now));

        var next = await rig.LeaseAsync([A], 2);
        next.Select(d => d.Message.Payload).Should().Equal("2", "3");
        var last = (await rig.LeaseAsync([A])).Single();
        (last.Message.Payload, last.Deferrals).Should().Be(("1", 1));
    }

    /// <summary>The order is set when a row is created, so a slower transaction can commit an earlier one later.</summary>
    private static async Task AnEarlierRowCommittedLateWaitsForTheTakenOne(Rig rig)
    {
        var earlier = new OutboxMessage(Guid.NewGuid(), "earlier", "type", "{}", "k", 0) { Receiver = A };
        await rig.SaveAsync("later", "k", A);
        var later = (await rig.LeaseAsync([A])).Single();
        await rig.AddAsync(earlier);

        (await rig.LeaseAsync([A])).Should().BeEmpty("another event of the key is being sent");
        await rig.RunAsync(s => s.ReleaseAsync(later));
        (await rig.LeaseAsync([A])).Single().Message.Payload.Should().Be("earlier");
    }

    private static async Task ASetAsideRowHoldsBackItsKeyUntilRetriedOrDiscarded(Rig rig)
    {
        await rig.SaveAsync("a1", "a", A);
        await rig.SaveAsync("a2", "a", A);
        await rig.SaveAsync("b1", "b", A);
        await rig.SaveAsync("b2", "b", A);
        var taken = await rig.LeaseAsync([A]);
        foreach (var delivery in taken)
            await rig.RunAsync(s => s.FailAsync(delivery, "refused", null));

        rig.Advance(TimeSpan.FromDays(1));
        (await rig.LeaseAsync([A])).Should().BeEmpty();

        (await rig.RunAsync(s => s.RetryAsync(taken[0].Message.MessageId, A))).Should().BeTrue();
        (await rig.RunAsync(s => s.DiscardAsync(taken[1].Message.MessageId, A))).Should().BeTrue();
        var again = await rig.LeaseAsync([A]);
        again.Select(d => d.Message.Payload).Should().Equal("a1", "b2");
        again[0].Attempts.Should().Be(0, "a retry starts from the beginning");
    }

    private static async Task ARowThatCannotBeReadIsSetAsideAndDoesNotStopTheOthers(Rig rig)
    {
        await rig.AddAsync(new OutboxMessage(Guid.NewGuid(), "bad", "type", "{ broken", "a", 0) { Receiver = A });
        await rig.SaveAsync("behind", "a", A);
        await rig.SaveAsync("healthy", "b", A);

        (await rig.LeaseAsync([A])).Select(d => d.Message.Payload).Should().Equal("healthy");

        var bad = (await rig.UndeliveredAsync(key: "a"))[0];
        (bad.Status, bad.Attempts, bad.Behind).Should().Be((OutboxDeliveryStatus.SetAside, 0, 1));
        bad.LastError.Should().Contain("headers are malformed");
        (await rig.LeaseAsync([A])).Should().BeEmpty();
    }

    private static async Task ReleaseDeferAndFailDifferInWhatTheyCount(Rig rig)
    {
        await rig.SaveAsync("e", "k", A);

        var delivery = (await rig.LeaseAsync([A])).Single();
        var before = (await rig.RowsAsync()).Single();
        (await rig.RunAsync(s => s.ReleaseAsync(delivery))).Should().BeTrue();
        var released = (await rig.RowsAsync()).Single();
        released.Should().BeEquivalentTo(before, o => o.Excluding(r => r.LeaseId).Excluding(r => r.LeasedUntil));
        (released.LeaseId, released.LeasedUntil).Should().Be(((Guid?)null, (DateTime?)null));

        delivery = (await rig.LeaseAsync([A])).Single();
        (await rig.RunAsync(s => s.DeferAsync(delivery, "not reached", rig.Now.AddMinutes(1)))).Should().BeTrue();
        (await rig.LeaseAsync([A])).Should().BeEmpty("the pause has not ended");
        rig.Advance(TimeSpan.FromMinutes(1));
        delivery = (await rig.LeaseAsync([A])).Single();
        (delivery.Attempts, delivery.Deferrals).Should().Be((0, 1));

        (await rig.RunAsync(s => s.FailAsync(delivery, "failed", rig.Now.AddMinutes(1)))).Should().BeTrue();
        var waiting = (await rig.UndeliveredAsync()).Single();
        (waiting.Status, waiting.Attempts, waiting.Deferrals, waiting.LastError).Should().Be((OutboxDeliveryStatus.Waiting, 1, 1, "failed"));
        waiting.NextAttemptAt.Should().Be(rig.Now.AddMinutes(1));
        waiting.NextAttemptAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
        (await rig.LeaseAsync([A])).Should().BeEmpty();

        rig.Advance(TimeSpan.FromMinutes(1));
        delivery = (await rig.LeaseAsync([A])).Single();
        (await rig.RunAsync(s => s.CompleteAsync(delivery))).Should().BeTrue();
        (await rig.RowsAsync()).Single().Status.Should().Be(Status.Published);
        (await rig.UndeliveredAsync()).Should().BeEmpty();
        (await rig.RunAsync(s => s.CompleteAsync(delivery))).Should().BeFalse("the row has no lease any more");
    }

    private static async Task AnEndedLeaseCanBeTakenAgainAndTheFormerHolderCannotSettle(Rig rig)
    {
        await rig.SaveAsync("e", "k", A);
        var former = (await rig.LeaseAsync([A])).Single();
        rig.Advance(Lease - TimeSpan.FromSeconds(1));
        (await rig.LeaseAsync([A])).Should().BeEmpty();

        rig.Advance(TimeSpan.FromSeconds(1));
        var holder = (await rig.LeaseAsync([A])).Single();
        holder.LeaseId.Should().NotBe(former.LeaseId);
        var before = (await rig.RowsAsync()).Single();

        (await rig.RunAsync(s => s.CompleteAsync(former))).Should().BeFalse();
        (await rig.RunAsync(s => s.ReleaseAsync(former))).Should().BeFalse();
        (await rig.RunAsync(s => s.DeferAsync(former, "late", rig.Now))).Should().BeFalse();
        (await rig.RunAsync(s => s.FailAsync(former, "late", null))).Should().BeFalse();
        (await rig.RowsAsync()).Single().Should().BeEquivalentTo(before);
        (await rig.RunAsync(s => s.CompleteAsync(holder))).Should().BeTrue();
    }

    private static async Task AnEndedLeaseNobodyTookOverStillSettles(Rig rig)
    {
        await rig.SaveAsync("e", null, A);
        var delivery = (await rig.LeaseAsync([A])).Single();
        rig.Advance(Lease + Lease);

        (await rig.RunAsync(s => s.CompleteAsync(delivery))).Should().BeTrue();
    }

    private static async Task RetryAndDiscardWorkForEveryUndeliveredRowNobodyHolds(Rig rig)
    {
        var retried = await rig.SaveAsync("retried", null, A);
        var discarded = await rig.SaveAsync("discarded", null, A);
        var taken = await rig.LeaseAsync([A]);

        (await rig.RunAsync(s => s.RetryAsync(retried, A))).Should().BeFalse("a worker has it");
        (await rig.RunAsync(s => s.DiscardAsync(discarded, A))).Should().BeFalse("a worker has it");

        // Both still wait, with a pause that has not ended.
        foreach (var delivery in taken)
            await rig.RunAsync(s => s.DeferAsync(delivery, "down", rig.Now.AddHours(1)));
        (await rig.RunAsync(s => s.RetryAsync(retried, A))).Should().BeTrue();
        (await rig.RunAsync(s => s.DiscardAsync(discarded, A))).Should().BeTrue();

        var again = (await rig.LeaseAsync([A])).Single();
        (again.Message.Payload, again.Deferrals).Should().Be(("retried", 0));
        (await rig.RunAsync(s => s.CompleteAsync(again))).Should().BeTrue();
        foreach (var (id, receiver) in new[] { (retried, A), (discarded, A), (retried, B), (Guid.NewGuid(), A) })
        {
            (await rig.RunAsync(s => s.RetryAsync(id, receiver))).Should().BeFalse("there is no such undelivered row");
            (await rig.RunAsync(s => s.DiscardAsync(id, receiver))).Should().BeFalse("there is no such undelivered row");
        }

        // An ended lease does not hold the row, and its former holder cannot settle what the operator changed.
        var held = await rig.SaveAsync("held", null, A);
        var former = (await rig.LeaseAsync([A])).Single();
        rig.Advance(Lease);
        (await rig.RunAsync(s => s.DiscardAsync(held, A))).Should().BeTrue();
        (await rig.RunAsync(s => s.CompleteAsync(former))).Should().BeFalse();
    }

    private static async Task GetUndeliveredShowsWaitingAndSetAsideRows(Rig rig)
    {
        var first = await rig.SaveAsync("1", "k", A);
        await rig.SaveAsync("2", "k", A);
        await rig.SaveAsync("3", "k", A);
        await rig.SaveAsync("free", null, A);
        var refused = await rig.SaveAsync("refused", "other", B);
        var toB = (await rig.LeaseAsync([B])).Single();
        await rig.RunAsync(s => s.FailAsync(toB, "no", null));

        var all = await rig.UndeliveredAsync();
        all.Should().HaveCount(5);
        all[0].Should().Be(new UndeliveredEvent(refused, "type", B, "other", OutboxDeliveryStatus.SetAside, 1, 0, null, "no", 0));
        all[1].Should().Be(new UndeliveredEvent(first, "type", A, "k", OutboxDeliveryStatus.Waiting, 0, 0, null, null, 2));
        all.Skip(2).Select(e => e.Behind).Should().Equal(1, 0, 0);
        (await rig.UndeliveredAsync(receiver: A)).Should().HaveCount(4);
        (await rig.UndeliveredAsync(key: "k")).Should().HaveCount(3);
        (await rig.UndeliveredAsync(receiver: B, key: "k")).Should().BeEmpty();
        (await rig.UndeliveredAsync(count: 1)).Single().MessageId.Should().Be(refused);
    }

    private static async Task ACancelledCallIsALeft(Rig rig)
    {
        await rig.SaveAsync("e", null, A);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await using var scope = rig.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IOutboxDeliveryStore>().LeaseAsync([A], 1, Lease, cancelled.Token);

        result.ExpectLeft().Should().BeAssignableTo<OperationCanceledException>();
        (await rig.LeaseAsync([A])).Should().HaveCount(1);
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    /// <summary>The store as an application gets it, every call in a scope of its own.</summary>
    private static async Task AFailureAfterTheFirstTakenRowReturnsTheRowsTaken(Rig rig)
    {
        await rig.SaveAsync("first", "a", A);
        await rig.SaveAsync("second", "b", A);
        await rig.SaveAsync("third", "c", A);

        rig.Updates.FailAt(2);
        var taken = await rig.LeaseAsync([A]);

        taken.Select(d => d.Message.Payload).Should().Equal("first");
        var warning = rig.Logs.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning).Which;
        warning.Exception!.GetBaseException().Should().BeOfType<TimeoutException>("SQL Server wraps it");
        (await rig.RunAsync(s => s.CompleteAsync(taken[0]))).Should().BeTrue("its lease is known");
        (await rig.LeaseAsync([A])).Select(d => d.Message.Payload).Should().Equal("second", "third");
    }

    private static async Task AFailureBeforeAnyRowIsTakenIsALeft(Rig rig)
    {
        await rig.SaveAsync("first", "a", A);

        rig.Updates.FailAt(1);

        (await rig.TryLeaseAsync([A])).IsLeft.Should().BeTrue();
        (await rig.LeaseAsync([A])).Should().ContainSingle();
    }

    private static async Task AFailureWhileAnUnreadableRowIsSetAsideReturnsTheRowsTaken(Rig rig)
    {
        await rig.SaveAsync("healthy", "a", A);
        await rig.AddAsync(new OutboxMessage(Guid.NewGuid(), "bad", "type", "{ broken", "b", 0) { Receiver = A });

        // Takes the healthy row, takes the bad one, then fails to set it aside.
        rig.Updates.FailAt(3);

        (await rig.LeaseAsync([A])).Select(d => d.Message.Payload).Should().Equal("healthy");
    }

    private static async Task AFailureInsideATransactionIsALeftAndTakesNothing(Rig rig)
    {
        await rig.SaveAsync("first", "a", A);
        await rig.SaveAsync("second", "b", A);

        await rig.InTransactionAsync(async (store, _) =>
        {
            rig.Updates.FailAt(2);
            (await store.LeaseAsync([A], 20, Lease)).IsLeft.Should().BeTrue();
        }, commit: false);

        (await rig.RowsAsync()).Should().OnlyContain(r => r.LeaseId == null);
    }

    /// <summary>Fails one update, counted from the call of <see cref="FailAt"/>.</summary>
    private sealed class FailingUpdate : DbCommandInterceptor
    {
        private int _left;

        public void FailAt(int update) => _left = update;

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("UPDATE", StringComparison.Ordinal) && _left > 0 && --_left == 0)
                throw new TimeoutException("The database does not answer.");

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>What the store logged; EF Core logs to it too, so only the entries of the store are kept.</summary>
    private sealed class StoreLogs : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<(LogLevel Level, Exception? Exception)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName)
            => categoryName.EndsWith("EntityFrameworkOutboxDeliveryStore", StringComparison.Ordinal) ? this : NullLogger.Instance;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Enqueue((logLevel, exception));

        public void Dispose()
        {
        }
    }

    private sealed class Rig(ServiceProvider services, TimeProvider time, FailingUpdate updates, StoreLogs logs) : IAsyncDisposable
    {
        public FailingUpdate Updates => updates;

        public StoreLogs Logs => logs;

        public async Task<Either<Exception, IReadOnlyList<OutboxDelivery>>> TryLeaseAsync(string[] receivers)
        {
            await using var scope = services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IOutboxDeliveryStore>().LeaseAsync(receivers, 20, Lease);
        }

        public ServiceProvider Services => services;

        public DateTime Now => time.GetUtcNow().UtcDateTime;

        public void Advance(TimeSpan by) => ((ManualTime)time).Advance(by);

        public static async Task<Rig> CreateAsync(Action<DbContextOptionsBuilder> provider, TimeProvider? time = null)
        {
            time ??= new ManualTime();
            var services = new ServiceCollection();
            var logs = new StoreLogs();
            services.AddLogging(o => o.AddProvider(logs));
            services.AddSingleton(time);
            var updates = new FailingUpdate();
            services.AddDbContext<MessagingTestDbContext>(o =>
            {
                provider(o);
                o.AddInterceptors(updates);
            });
            services.AddEntityFrameworkMessageTransactions<MessagingTestDbContext>();
            services.AddEntityFrameworkOutbox<MessagingTestDbContext>();
            var root = services.BuildServiceProvider();
            await using (var scope = root.CreateAsyncScope())
                await scope.ServiceProvider.GetRequiredService<MessagingTestDbContext>().Database.EnsureCreatedAsync();

            return new Rig(root, time, updates, logs);
        }

        public async Task<T> RunAsync<T>(Func<IOutboxDeliveryStore, Task<Either<Exception, T>>> call)
        {
            await using var scope = services.CreateAsyncScope();
            return (await call(scope.ServiceProvider.GetRequiredService<IOutboxDeliveryStore>())).ExpectRight();
        }

        public async Task<Guid> SaveAsync(string payload, string? key, params string[] receivers)
        {
            var id = Guid.NewGuid();
            await RunAsync(s => s.SaveAsync(new MessageEnvelopeDto(id, "type", payload, [], key), receivers));
            return id;
        }

        public Task<IReadOnlyList<OutboxDelivery>> LeaseAsync(string[] receivers, int count = 20) =>
            RunAsync(s => s.LeaseAsync(receivers, count, Lease));

        public Task<IReadOnlyList<UndeliveredEvent>> UndeliveredAsync(int count = 20, string? receiver = null, string? key = null) =>
            RunAsync(s => s.GetUndeliveredAsync(count, receiver, key));

        public async Task AddAsync(OutboxMessage row)
        {
            await using var scope = services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<MessagingTestDbContext>();
            context.OutboxMessages.Add(row);
            await context.SaveChangesAsync();
        }

        public async Task<List<OutboxMessage>> RowsAsync()
        {
            await using var scope = services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<MessagingTestDbContext>().OutboxMessages.AsNoTracking().ToListAsync();
        }

        public async Task InTransactionAsync(Func<IOutboxDeliveryStore, MessagingTestDbContext, Task> work, bool commit)
        {
            await using var scope = services.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<ITransactionProvider>().ExecuteInTransactionAsync(new TransactionOptions(), async (_, _) =>
            {
                await work(
                    scope.ServiceProvider.GetRequiredService<IOutboxDeliveryStore>(),
                    scope.ServiceProvider.GetRequiredService<MessagingTestDbContext>());
                return commit
                    ? Either<Exception, Unit>.Right(Unit.Default)
                    : Either<Exception, Unit>.Left(new InvalidOperationException("rolled back"));
            });
            result.IsRight.Should().Be(commit);
        }

        public ValueTask DisposeAsync() => services.DisposeAsync();
    }
}
