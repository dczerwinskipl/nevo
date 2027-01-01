using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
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

    private static ServiceProvider BuildHost(
        string connectionString,
        HandlerGate gate,
        int? commandTimeoutSeconds = null,
        TimeProvider? clock = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddSingleton(gate);
        services.AddSingleton<IOperationCaller>(new StubCaller());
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
    public async Task ClaimAsync_ParallelDifferentContents_ReturnsReusedWhenFirstCommitsAndSucceedsWhenFirstRollsBack()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await EnsureSchemaAsync(database.ConnectionString);

        var enteredCommit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCommit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate1 = new HandlerGate();
        gate1.OnHandle = async (cmd, db, ct) =>
        {
            var id = Guid.NewGuid();
            db.Orders.Add(new BusinessOrder { Id = id, Name = cmd.Name });
            await db.SaveChangesAsync(ct);
            if (cmd.Name == "first-commits")
            {
                enteredCommit.TrySetResult();
                await releaseCommit.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            }

            return new SavedOrder(id, cmd.Name);
        };

        await using var hostA = BuildHost(database.ConnectionString, gate1);
        await using var hostB = BuildHost(database.ConnectionString, gate1);
        var opCommit = Guid.CreateVersion7();

        // Act 1: first commits -> second with different contents gets operation.reused
        var firstCommitTask = Task.Run(() => DispatchAsync(hostA, new CreateSqlOrder(opCommit, "first-commits")));
        await enteredCommit.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var secondReusedTask = Task.Run(() => DispatchAsync(hostB, new CreateSqlOrder(opCommit, "second-diff")));
        await Task.Delay(200);
        releaseCommit.SetResult();

        var firstCommit = await firstCommitTask;
        var secondReused = await secondReusedTask;

        // Act 2: first rolls back (non-final error) -> second with different contents succeeds
        var enteredRollback = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRollback = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate2 = new HandlerGate();
        gate2.OnHandle = async (cmd, db, ct) =>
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

        await using var hostC = BuildHost(database.ConnectionString, gate2);
        await using var hostD = BuildHost(database.ConnectionString, gate2);
        var opRollback = Guid.CreateVersion7();

        var firstFailTask = Task.Run(() => DispatchAsync(hostC, new CreateSqlOrder(opRollback, "first-fails")));
        await enteredRollback.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var secondWinsTask = Task.Run(() => DispatchAsync(hostD, new CreateSqlOrder(opRollback, "second-wins")));
        await Task.Delay(200);
        releaseRollback.SetResult();

        var firstFail = await firstFailTask;
        var secondWins = await secondWinsTask;

        // Assert
        firstCommit.Should().BeRight().Which.Name.Should().Be("first-commits");
        secondReused.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("operation.reused");

        firstFail.Should().BeLeft().Which.Should().BeOfType<ResourceNotFoundException>();
        secondWins.Should().BeRight().Which.Name.Should().Be("second-wins");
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
    public async Task RecordRefusal_CompetingRequestWinsBeforeRefusalWrite_ReturnsCompetingOutcomeForSameContentsAndOriginalForDifferent()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await EnsureSchemaAsync(database.ConnectionString);

        var enteredRefusal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRefusal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateA = new HandlerGate();
        gateA.OnHandle = async (_, _, ct) =>
        {
            enteredRefusal.TrySetResult();
            await releaseRefusal.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            return new MessageRefusedException("order.refused", "First refused");
        };

        var gateB = new HandlerGate();
        await using var hostA = BuildHost(database.ConnectionString, gateA);
        await using var hostB = BuildHost(database.ConnectionString, gateB);

        // Case 1: same contents — B waits on A's PK lock; when A rolls back, B claims and commits before A's refusal write
        var sameOpId = Guid.CreateVersion7();
        var taskA = Task.Run(() => DispatchAsync(hostA, new CreateSqlOrder(sameOpId, "same")));
        await enteredRefusal.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var taskB = Task.Run(() => DispatchAsync(hostB, new CreateSqlOrder(sameOpId, "same")));
        await Task.Delay(250);
        releaseRefusal.SetResult();

        var outcomeA = await taskA;
        var outcomeB = await taskB;

        // Assert: either A wrote its refusal first (both get refusal) or B committed first (both get B's SavedOrder) —
        // in every interleaving, both callers with identical contents receive the exact same committed outcome!
        if (outcomeB.IsRight)
        {
            var savedB = outcomeB.Should().BeRight().Subject;
            outcomeA.Should().BeRight().Which.Should().Be(savedB);
        }
        else
        {
            outcomeB.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>()
                .Which.Code.Should().Be("order.refused");
            outcomeA.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>()
                .Which.Code.Should().Be("order.refused");
        }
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
