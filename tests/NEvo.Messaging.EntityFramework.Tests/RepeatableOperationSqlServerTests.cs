using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.EntityFramework.Transactions;
using NEvo.Iam.Tests;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Operations;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;

namespace NEvo.Messaging.EntityFramework.Tests;

[Trait("Category", "SqlServer")]
public sealed class RepeatableOperationSqlServerTests
{
    public sealed class SqlOperationsDbContext(DbContextOptions<SqlOperationsDbContext> options)
        : DbContext(options), IOperationDbContext
    {
        public DbSet<BusinessOrder> Orders => Set<BusinessOrder>();
        public DbSet<OperationRow> Operations => Set<OperationRow>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<BusinessOrder>(b =>
            {
                b.HasKey(x => x.Id);
                b.Property(x => x.Name).IsRequired();
            });
            modelBuilder.ApplyOperationConfiguration("operations");
        }
    }

    public sealed record SavedOrder(Guid OrderId, string Name);
    public sealed record CreateSqlOrder(Guid OperationId, string Name) : Command<SavedOrder>, IRepeatableMessage;

    private sealed class StubCaller(string caller = "user:sql") : IOperationCaller
    {
        public Either<Exception, string> Identify(IMessageHandler handler, IMessage message, IMessageContext context)
            => caller;
    }

    private sealed class HandlerGate
    {
        public int Calls;
        public Func<CreateSqlOrder, SqlOperationsDbContext, CancellationToken, Task<Either<Exception, SavedOrder>>>? OnHandle { get; set; }
    }

    private sealed class CreateSqlOrderHandler(SqlOperationsDbContext db, HandlerGate gate)
        : ICommandHandler<CreateSqlOrder, SavedOrder>
    {
        public async Task<Either<Exception, SavedOrder>> HandleAsync(
            CreateSqlOrder command, IMessageContext context, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref gate.Calls);
            if (gate.OnHandle is not null)
            {
                return await gate.OnHandle(command, db, cancellationToken);
            }

            var id = Guid.NewGuid();
            db.Orders.Add(new BusinessOrder { Id = id, Name = command.Name });
            await db.SaveChangesAsync(cancellationToken);
            return new SavedOrder(id, command.Name);
        }
    }

    /// <summary>Pauses the post-rollback refusal write right before ClaimAsync so a competing request can commit first deterministically.</summary>
    private sealed class PausedRefusalStore(
        IOperationStore inner,
        TaskCompletionSource refusalWriteReached,
        TaskCompletionSource allowRefusalWrite) : IOperationStore
    {
        public async Task<Either<Exception, Option<OperationEntry>>> ClaimAsync(OperationEntry entry, CancellationToken cancellationToken)
        {
            if (entry.Code is not null)
            {
                refusalWriteReached.TrySetResult();
                await allowRefusalWrite.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            }

            return await inner.ClaimAsync(entry, cancellationToken);
        }

        public Task<Either<Exception, Unit>> SetResultAsync(OperationKey key, string result, CancellationToken cancellationToken)
            => inner.SetResultAsync(key, result, cancellationToken);

        public Task<Either<Exception, int>> RemoveAsync(DateTimeOffset before, int atMost, CancellationToken cancellationToken)
            => inner.RemoveAsync(before, atMost, cancellationToken);
    }

    private static ServiceProvider BuildHost(
        string connectionString,
        HandlerGate gate,
        string caller = "user:sql",
        int? commandTimeoutSeconds = null,
        TimeProvider? clock = null,
        Action<IServiceCollection>? extra = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddSingleton(gate);
        services.AddSingleton<IOperationCaller>(new StubCaller(caller));
        if (clock is not null)
        {
            services.AddSingleton(clock);
        }

        services.AddMessages();
        services.AddCommands();
        services.AddDbContext<SqlOperationsDbContext>(o => o.UseSqlServer(connectionString, sql =>
        {
            if (commandTimeoutSeconds is { } seconds)
            {
                sql.CommandTimeout(seconds);
            }
        }));
        services.AddEntityFrameworkTransactions<SqlOperationsDbContext>();
        services.AddTransactionalMessaging();
        services.AddOperations();
        services.AddEntityFrameworkOperations<SqlOperationsDbContext>();
        services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(CreateSqlOrderHandler)));
        extra?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private static async Task EnsureSchemaAsync(string connectionString)
    {
        await using var db = new SqlOperationsDbContext(
            new DbContextOptionsBuilder<SqlOperationsDbContext>().UseSqlServer(connectionString).Options);
        await db.Database.EnsureCreatedAsync();
    }

    private static async Task<Either<Exception, SavedOrder>> DispatchAsync(ServiceProvider host, CreateSqlOrder command)
    {
        await using var scope = host.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IMessageContextAccessor>().MessageContext = null;
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, CancellationToken.None);
    }

    [SqlServerTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClaimAsync_ParallelIdenticalRequests_SecondWaitsAndGetsFirstResultWithoutRunningHandlerTwice(bool readCommittedSnapshot)
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot);
        await EnsureSchemaAsync(database.ConnectionString);

        var enteredFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new HandlerGate();
        gate.OnHandle = async (cmd, db, ct) =>
        {
            var id = Guid.NewGuid();
            db.Orders.Add(new BusinessOrder { Id = id, Name = cmd.Name });
            await db.SaveChangesAsync(ct);
            enteredFirst.TrySetResult();
            await releaseFirst.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            return new SavedOrder(id, cmd.Name);
        };

        await using var hostA = BuildHost(database.ConnectionString, gate);
        await using var hostB = BuildHost(database.ConnectionString, gate);
        var opId = Guid.CreateVersion7();

        // Act
        var firstTask = Task.Run(() => DispatchAsync(hostA, new CreateSqlOrder(opId, "parallel")));
        await enteredFirst.Task.WaitAsync(TimeSpan.FromSeconds(15));

        var secondTask = Task.Run(() => DispatchAsync(hostB, new CreateSqlOrder(opId, "parallel")));
        await Task.Delay(250);
        secondTask.IsCompleted.Should().BeFalse("second request must wait on SQL Server PK lock while first is uncommitted");

        releaseFirst.SetResult();
        var first = await firstTask;
        var second = await secondTask;

        // Assert
        var saved = first.Should().BeRight().Subject;
        second.Should().BeRight().Which.Should().Be(saved);
        gate.Calls.Should().Be(1);

        await using var verifyDb = new SqlOperationsDbContext(
            new DbContextOptionsBuilder<SqlOperationsDbContext>().UseSqlServer(database.ConnectionString).Options);
        (await verifyDb.Orders.CountAsync()).Should().Be(1);
    }

    [SqlServerFact]
    public async Task ClaimAsync_ParallelDifferentContentsWhenFirstCommits_SecondReturnsOperationReused()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await EnsureSchemaAsync(database.ConnectionString);

        var enteredCommit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCommit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new HandlerGate();
        gate.OnHandle = async (cmd, db, ct) =>
        {
            var id = Guid.NewGuid();
            db.Orders.Add(new BusinessOrder { Id = id, Name = cmd.Name });
            await db.SaveChangesAsync(ct);
            enteredCommit.TrySetResult();
            await releaseCommit.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            return new SavedOrder(id, cmd.Name);
        };

        await using var hostA = BuildHost(database.ConnectionString, gate);
        await using var hostB = BuildHost(database.ConnectionString, gate);
        var opId = Guid.CreateVersion7();

        // Act
        var firstTask = Task.Run(() => DispatchAsync(hostA, new CreateSqlOrder(opId, "first-commits")));
        await enteredCommit.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var secondTask = Task.Run(() => DispatchAsync(hostB, new CreateSqlOrder(opId, "second-diff")));
        await Task.Delay(200);
        releaseCommit.SetResult();

        var first = await firstTask;
        var second = await secondTask;

        // Assert
        first.Should().BeRight().Which.Name.Should().Be("first-commits");
        second.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("operation.reused");
    }

    [SqlServerFact]
    public async Task ClaimAsync_ParallelDifferentContentsWhenFirstRollsBack_SecondSucceedsWithOwnContents()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await EnsureSchemaAsync(database.ConnectionString);

        var enteredRollback = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRollback = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new HandlerGate();
        gate.OnHandle = async (cmd, db, ct) =>
        {
            if (cmd.Name == "first-fails")
            {
                enteredRollback.TrySetResult();
                await releaseRollback.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
                return new ResourceNotFoundException("transient missing");
            }

            var id = Guid.NewGuid();
            db.Orders.Add(new BusinessOrder { Id = id, Name = cmd.Name });
            await db.SaveChangesAsync(ct);
            return new SavedOrder(id, cmd.Name);
        };

        await using var hostA = BuildHost(database.ConnectionString, gate);
        await using var hostB = BuildHost(database.ConnectionString, gate);
        var opId = Guid.CreateVersion7();

        // Act
        var firstTask = Task.Run(() => DispatchAsync(hostA, new CreateSqlOrder(opId, "first-fails")));
        await enteredRollback.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var secondTask = Task.Run(() => DispatchAsync(hostB, new CreateSqlOrder(opId, "second-wins")));
        await Task.Delay(200);
        releaseRollback.SetResult();

        var first = await firstTask;
        var second = await secondTask;

        // Assert
        first.Should().BeLeft().Which.Should().BeOfType<ResourceNotFoundException>();
        second.Should().BeRight().Which.Name.Should().Be("second-wins");
    }

    [SqlServerFact]
    public async Task ClaimAsync_ParallelRequestExceedsCommandTimeout_ReturnsOperationTryAgain()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await EnsureSchemaAsync(database.ConnectionString);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new HandlerGate();
        gate.OnHandle = async (cmd, db, ct) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            return new SavedOrder(Guid.NewGuid(), cmd.Name);
        };

        await using var slowHost = BuildHost(database.ConnectionString, gate);
        await using var shortTimeoutHost = BuildHost(database.ConnectionString, gate, commandTimeoutSeconds: 1);
        var opId = Guid.CreateVersion7();

        // Act
        var slowTask = Task.Run(() => DispatchAsync(slowHost, new CreateSqlOrder(opId, "slow")));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));

        var timedOut = await DispatchAsync(shortTimeoutHost, new CreateSqlOrder(opId, "slow"));
        release.SetResult();
        var slow = await slowTask;

        // Assert
        slow.Should().BeRight();
        timedOut.Should().BeLeft().Which.GetType().Name.Should().Be("OperationTryAgainException");
    }

    [SqlServerFact]
    public async Task RecordRefusal_SameContentsCommitsBeforeRefusalWrite_ReturnsCompetingResult()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await EnsureSchemaAsync(database.ConnectionString);

        var refusalWriteReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowRefusalWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateA = new HandlerGate
        {
            OnHandle = (_, _, _) => Task.FromResult<Either<Exception, SavedOrder>>(new MessageRefusedException("order.refused", "First refused"))
        };
        var gateB = new HandlerGate();

        await using var hostA = BuildHost(database.ConnectionString, gateA, extra: services =>
        {
            services.Replace(ServiceDescriptor.Scoped<IOperationStore>(sp => new PausedRefusalStore(
                new EntityFrameworkOperationStore(sp.GetRequiredService<IOperationDbContext>(), sp.GetService<IEfTransactionCoordinator>()),
                refusalWriteReached,
                allowRefusalWrite)));
        });
        await using var hostB = BuildHost(database.ConnectionString, gateB);
        var opId = Guid.CreateVersion7();

        // Act: A rolls back and pauses right before its refusal write; B commits with the same contents first; A resumes
        var taskA = Task.Run(() => DispatchAsync(hostA, new CreateSqlOrder(opId, "same")));
        await refusalWriteReached.Task.WaitAsync(TimeSpan.FromSeconds(15));

        var outcomeB = await DispatchAsync(hostB, new CreateSqlOrder(opId, "same"));
        allowRefusalWrite.SetResult();
        var outcomeA = await taskA;

        // Assert
        var savedB = outcomeB.Should().BeRight().Subject;
        outcomeA.Should().BeRight().Which.Should().Be(savedB);
    }

    [SqlServerFact]
    public async Task RecordRefusal_DifferentContentsCommitsBeforeRefusalWrite_ReturnsOriginalRefusal()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await EnsureSchemaAsync(database.ConnectionString);

        var refusalWriteReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowRefusalWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateA = new HandlerGate
        {
            OnHandle = (_, _, _) => Task.FromResult<Either<Exception, SavedOrder>>(new MessageRefusedException("order.refused", "First refused"))
        };
        var gateB = new HandlerGate();

        await using var hostA = BuildHost(database.ConnectionString, gateA, extra: services =>
        {
            services.Replace(ServiceDescriptor.Scoped<IOperationStore>(sp => new PausedRefusalStore(
                new EntityFrameworkOperationStore(sp.GetRequiredService<IOperationDbContext>(), sp.GetService<IEfTransactionCoordinator>()),
                refusalWriteReached,
                allowRefusalWrite)));
        });
        await using var hostB = BuildHost(database.ConnectionString, gateB);
        var opId = Guid.CreateVersion7();

        // Act: A rolls back and pauses before refusal write; B commits with different contents; A resumes
        var taskA = Task.Run(() => DispatchAsync(hostA, new CreateSqlOrder(opId, "first-contents")));
        await refusalWriteReached.Task.WaitAsync(TimeSpan.FromSeconds(15));

        var outcomeB = await DispatchAsync(hostB, new CreateSqlOrder(opId, "other-contents"));
        allowRefusalWrite.SetResult();
        var outcomeA = await taskA;

        // Assert
        outcomeB.Should().BeRight().Which.Name.Should().Be("other-contents");
        outcomeA.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("order.refused");
    }

    [SqlServerFact]
    public async Task ClaimAsync_CallersDifferingOnlyInCaseOnSqlServer_AreIndependent()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await EnsureSchemaAsync(database.ConnectionString);

        var gateUpper = new HandlerGate();
        var gateLower = new HandlerGate();
        await using var hostUpper = BuildHost(database.ConnectionString, gateUpper, caller: "user:Abc");
        await using var hostLower = BuildHost(database.ConnectionString, gateLower, caller: "user:abc");
        var opId = Guid.CreateVersion7();

        // Act
        var upper = await DispatchAsync(hostUpper, new CreateSqlOrder(opId, "upper-order"));
        var lower = await DispatchAsync(hostLower, new CreateSqlOrder(opId, "lower-order"));

        // Assert
        upper.Should().BeRight().Which.Name.Should().Be("upper-order");
        lower.Should().BeRight().Which.Name.Should().Be("lower-order");
        gateUpper.Calls.Should().Be(1);
        gateLower.Calls.Should().Be(1);
    }

    [SqlServerFact]
    public async Task ClaimAsync_LongCallerKeyOver256CharsOnSqlServer_SucceedsAndReplays()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await EnsureSchemaAsync(database.ConnectionString);

        var longCaller = "user:" + new string('x', 400);
        var gate = new HandlerGate();
        await using var host = BuildHost(database.ConnectionString, gate, caller: longCaller);
        var opId = Guid.CreateVersion7();

        // Act
        var first = await DispatchAsync(host, new CreateSqlOrder(opId, "long-caller"));
        var second = await DispatchAsync(host, new CreateSqlOrder(opId, "long-caller"));

        // Assert
        var saved = first.Should().BeRight().Subject;
        second.Should().BeRight().Which.Should().Be(saved);
        gate.Calls.Should().Be(1);
    }

    [SqlServerFact]
    public async Task RecordRefusal_LongRefusalCodeOver128CharsOnSqlServer_RecordsAndReplays()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await EnsureSchemaAsync(database.ConnectionString);

        var longCode = "domain." + new string('r', 200);
        var gate = new HandlerGate
        {
            OnHandle = (_, _, _) => Task.FromResult<Either<Exception, SavedOrder>>(new MessageRefusedException(longCode, "Long refusal"))
        };
        await using var host = BuildHost(database.ConnectionString, gate);
        var opId = Guid.CreateVersion7();

        // Act
        var first = await DispatchAsync(host, new CreateSqlOrder(opId, "long-code"));
        gate.OnHandle = null;
        var second = await DispatchAsync(host, new CreateSqlOrder(opId, "long-code"));

        // Assert
        first.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be(longCode);
        second.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be(longCode);
        gate.Calls.Should().Be(1);
    }

    [SqlServerFact]
    public async Task CleanupHostedService_ConcurrentCleanersOnSqlServer_RemoveAllExpiredRowsCleanly()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await EnsureSchemaAsync(database.ConnectionString);

        var now = DateTimeOffset.UtcNow;
        await using (var seedDb = new SqlOperationsDbContext(
            new DbContextOptionsBuilder<SqlOperationsDbContext>().UseSqlServer(database.ConnectionString).Options))
        {
            for (var i = 0; i < 600; i++)
            {
                seedDb.Operations.Add(new OperationRow
                {
                    Caller = $"user:{i % 10}",
                    OperationId = Guid.CreateVersion7(now.AddDays(-8)),
                    Fingerprint = "fp",
                    ExpiresAt = now.AddHours(-3).AddSeconds(-i)
                });
            }

            await seedDb.SaveChangesAsync();
        }

        await using var hostA = BuildHost(database.ConnectionString, new HandlerGate());
        await using var hostB = BuildHost(database.ConnectionString, new HandlerGate());
        var cleanerA = hostA.GetServices<IHostedService>().OfType<OperationCleanupHostedService>().Single();
        var cleanerB = hostB.GetServices<IHostedService>().OfType<OperationCleanupHostedService>().Single();

        // Act
        var counts = await Task.WhenAll(
            Task.Run(() => cleanerA.CleanOnceAsync(CancellationToken.None)),
            Task.Run(() => cleanerB.CleanOnceAsync(CancellationToken.None)));

        // Assert
        counts.Sum().Should().Be(600);
        await using var verifyDb = new SqlOperationsDbContext(
            new DbContextOptionsBuilder<SqlOperationsDbContext>().UseSqlServer(database.ConnectionString).Options);
        (await verifyDb.Operations.CountAsync()).Should().Be(0);
    }
}
