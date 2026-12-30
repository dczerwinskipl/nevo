namespace NEvo.Ddd.EntityFramework.Tests;

public enum Forgotten
{
    New,
    AddedOnly,
    LoadedAndUnchanged,
    Modified,
    Deleted,
    DeletedAndSaved
}

/// <summary>AC7, AC16: the check before the commit, row by row, on a real database.</summary>
public class CheckTableTests
{
    [Theory]
    [InlineData(Forgotten.New)]
    [InlineData(Forgotten.AddedOnly)]
    [InlineData(Forgotten.LoadedAndUnchanged)]
    [InlineData(Forgotten.Modified)]
    [InlineData(Forgotten.Deleted)]
    [InlineData(Forgotten.DeletedAndSaved)]
    public Task Commit_ForgottenEventOnSqlite_FailsAndStoresNothing(Forgotten aggregate)
        => ForgottenEvent(Server.Sqlite, aggregate);

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(Forgotten.New)]
    [InlineData(Forgotten.AddedOnly)]
    [InlineData(Forgotten.LoadedAndUnchanged)]
    [InlineData(Forgotten.Modified)]
    [InlineData(Forgotten.Deleted)]
    [InlineData(Forgotten.DeletedAndSaved)]
    public Task Commit_ForgottenEventOnSqlServer_FailsAndStoresNothing(Forgotten aggregate)
        => ForgottenEvent(Server.SqlServer, aggregate);

    private static async Task ForgottenEvent(Server server, Forgotten forgotten)
    {
        // Arrange
        await using var host = await CheckHost.StartAsync(server);
        var seeded = await host.Seed();

        // Act
        var result = await host.InTransaction(async services =>
        {
            var db = services.Rooms();
            switch (forgotten)
            {
                case Forgotten.New:
                    db.Add(new Room(RoomId.New(), "secret-new").Announce());
                    await db.SaveChangesAsync();
                    break;
                case Forgotten.AddedOnly:
                    db.Add(new Room(RoomId.New(), "secret-new").Announce());
                    break;
                default:
                    var room = (await db.Rooms.FindAsync(seeded))!;
                    if (forgotten == Forgotten.LoadedAndUnchanged)
                    {
                        room.Announce();
                    }
                    else if (forgotten == Forgotten.Modified)
                    {
                        room.Rename("secret-new");
                    }
                    else
                    {
                        db.Remove(room.Announce());
                        if (forgotten == Forgotten.DeletedAndSaved)
                        {
                            await db.SaveChangesAsync();
                        }
                    }

                    break;
            }
        });

        // Assert
        result.Error().Should().BeOfType<UndispatchedDomainEventsException>()
            .Which.Message.Should().Contain(nameof(RoomRenamed)).And.Contain(typeof(Room).FullName)
            .And.NotContain("secret-new").And.NotContain(seeded.ToString());
        (await host.RoomNames()).Should().Equal("seeded");
    }

    [Fact]
    public Task Commit_EventsTakenOnSqlite_Succeeds() => TakenEvents(Server.Sqlite);

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(Server.SqlServer)]
    public Task Commit_EventsTakenOnSqlServer_Succeeds(Server server) => TakenEvents(server);

    private static async Task TakenEvents(Server server)
    {
        // Arrange
        await using var host = await CheckHost.StartAsync(server);
        var seeded = await host.Seed();

        // Act
        var result = await host.InTransaction(async services =>
        {
            var db = services.Rooms();
            var room = (await db.Rooms.FindAsync(seeded))!.Rename("renamed");
            room.TakeEvents();
            var added = new Room(RoomId.New(), "added").Announce();
            added.TakeEvents();
            db.Add(added);
        });

        // Assert
        result.Error().Should().BeNull();
        (await host.RoomNames()).Should().BeEquivalentTo("renamed", "added");
    }

    [Fact]
    public Task Commit_ForgottenInSecondContextOnSqlite_FailsAndStoresNothing() => SecondContext(Server.Sqlite);

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(Server.SqlServer)]
    public Task Commit_ForgottenInSecondContextOnSqlServer_FailsAndStoresNothing(Server server) => SecondContext(server);

    private static async Task SecondContext(Server server)
    {
        // Arrange
        await using var host = await CheckHost.StartAsync(server);

        // Act
        var result = await host.InTransaction(services =>
        {
            services.Rooms().Add(new Room(RoomId.New(), "room"));
            services.LedgerContext().Add(new Ledger { Id = 1 }.Post());
            return Task.CompletedTask;
        });

        // Assert
        result.Error().Should().BeOfType<UndispatchedDomainEventsException>()
            .Which.Message.Should().Contain(nameof(LedgerPosted)).And.Contain(nameof(Ledger));
        (await host.RoomNames()).Should().BeEmpty();
        (await host.Ledgers()).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Commit_ForgottenInClosureOrCommand_Fails(bool command)
    {
        // Arrange
        await using var host = await CheckHost.StartAsync(Server.Sqlite);
        await using var scope = host.Scope();

        Task<Either<Exception, Unit>> Forget(IServiceProvider services)
        {
            services.Rooms().Add(new Room(RoomId.New(), "room").Announce());
            return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
        }

        // Act
        var result = command
            ? await host.Command(Forget)
            : await scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>()
                .ExecuteAsync(_ => Forget(scope.ServiceProvider));

        // Assert
        result.Error().Should().BeOfType<UndispatchedDomainEventsException>();
        (await host.RoomNames()).Should().BeEmpty();
    }

    [Fact]
    public async Task Commit_ForgottenWithoutMessaging_Fails()
    {
        // Arrange
        await using var host = await CheckHost.StartAsync(Server.Sqlite, new HostSetup { Messaging = false });

        // Act
        var result = await host.InTransaction(services =>
        {
            services.Rooms().Add(new Room(RoomId.New(), "room").Announce());
            return Task.CompletedTask;
        });

        // Assert
        result.Error().Should().BeOfType<UndispatchedDomainEventsException>();
    }

    [Fact]
    public Task Commit_NestedCommandForgetsOnSqlite_RollsEverythingBack() => NestedForgets(Server.Sqlite);

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(Server.SqlServer)]
    public Task Commit_NestedCommandForgetsOnSqlServer_RollsEverythingBack(Server server) => NestedForgets(server);

    private static async Task NestedForgets(Server server)
    {
        // Arrange
        await using var host = await CheckHost.StartAsync(server);

        // Act
        var result = await host.Command(async services =>
        {
            services.Rooms().Add(new Room(RoomId.New(), "outer"));
            return await services.GetRequiredService<NEvo.Messaging.Cqrs.Commands.ICommandDispatcher>().DispatchAsync(
                new Run(inner =>
                {
                    inner.Rooms().Add(new Room(RoomId.New(), "inner").Announce());
                    return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
                }), default);
        });

        // Assert
        result.Error().Should().BeOfType<UndispatchedDomainEventsException>();
        (await host.RoomNames()).Should().BeEmpty();
    }

    [Fact]
    public Task Commit_NestedCommandWhileOuterEventWaitsOnSqlite_Succeeds() => NestedWhileWaiting(Server.Sqlite);

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(Server.SqlServer)]
    public Task Commit_NestedCommandWhileOuterEventWaitsOnSqlServer_Succeeds(Server server) => NestedWhileWaiting(server);

    private static async Task NestedWhileWaiting(Server server)
    {
        // Arrange
        await using var host = await CheckHost.StartAsync(server);

        // Act
        var result = await host.Command(async services =>
        {
            var room = new Room(RoomId.New(), "outer").Announce();
            services.Rooms().Add(room);
            var nested = await services.GetRequiredService<NEvo.Messaging.Cqrs.Commands.ICommandDispatcher>().DispatchAsync(
                new Run(inner =>
                {
                    inner.Rooms().Add(new Room(RoomId.New(), "inner"));
                    return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
                }), default);
            nested.Error().Should().BeNull();
            return await services.Dispatcher().DispatchAsync(room, default);
        });

        // Assert
        result.Error().Should().BeNull();
        (await host.RoomNames()).Should().BeEquivalentTo("outer", "inner");
        host.Script.Handled.Should().Be(1);
    }

    [Fact]
    public Task Commit_RequiresNewWhileOuterEventWaitsOnSqlite_CommitsBoth() => RequiresNewWhileWaiting(Server.Sqlite);

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(Server.SqlServer)]
    public Task Commit_RequiresNewWhileOuterEventWaitsOnSqlServer_CommitsBoth(Server server) => RequiresNewWhileWaiting(server);

    private static async Task RequiresNewWhileWaiting(Server server)
    {
        // Arrange
        await using var host = await CheckHost.StartAsync(server, new HostSetup { SeparateLedgerStore = true });

        // Act
        var result = await host.InTransaction(async services =>
        {
            var room = new Room(RoomId.New(), "outer").Announce();
            services.Rooms().Add(room);
            var inner = await RequiresNew(services, sp => sp.LedgerContext().Add(new Ledger { Id = 1 }));
            inner.Error().Should().BeNull();
            room.TakeEvents();
        });

        // Assert
        result.Error().Should().BeNull();
        (await host.RoomNames()).Should().Equal("outer");
        (await host.Ledgers()).Should().Be(1);
    }

    [Fact]
    public Task Commit_RequiresNewForgetsAndOuterIgnoresItOnSqlite_RollsOnlyTheInnerBack() => RequiresNewForgets(Server.Sqlite);

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(Server.SqlServer)]
    public Task Commit_RequiresNewForgetsAndOuterIgnoresItOnSqlServer_RollsOnlyTheInnerBack(Server server)
        => RequiresNewForgets(server);

    private static async Task RequiresNewForgets(Server server)
    {
        // Arrange
        await using var host = await CheckHost.StartAsync(server, new HostSetup { SeparateLedgerStore = true });
        Exception? innerError = null;

        // Act
        var result = await host.InTransaction(async services =>
        {
            services.Rooms().Add(new Room(RoomId.New(), "outer"));
            var inner = await RequiresNew(services, sp => sp.LedgerContext().Add(new Ledger { Id = 1 }.Post()));
            innerError = inner.Error();
        });

        // Assert
        innerError.Should().BeOfType<UndispatchedDomainEventsException>();
        result.Error().Should().BeNull();
        (await host.RoomNames()).Should().Equal("outer");
        (await host.Ledgers()).Should().Be(0);
    }

    private static Task<Either<Exception, Unit>> RequiresNew(IServiceProvider services, Action<IServiceProvider> work)
        => services.GetRequiredService<ITransactionalExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            TransactionPolicy.RequiresNew with { StoreKey = "ledger" },
            (sp, _) =>
            {
                work(sp);
                return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
            });

    [Theory]
    [InlineData("left")]
    [InlineData("throw")]
    [InlineData("forgotten")]
    public Task Commit_AfterFailedTransactionInTheSameScopeOnSqlite_ReportsAndPublishesNothingOfIt(string failure)
        => AfterFailure(Server.Sqlite, failure);

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData("left")]
    [InlineData("throw")]
    [InlineData("forgotten")]
    public Task Commit_AfterFailedTransactionInTheSameScopeOnSqlServer_ReportsAndPublishesNothingOfIt(string failure)
        => AfterFailure(Server.SqlServer, failure);

    private static async Task AfterFailure(Server server, string failure)
    {
        // Arrange
        await using var host = await CheckHost.StartAsync(server);
        var seeded = await host.Seed();
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        var db = scope.ServiceProvider.Rooms();
        Room? tracked = null;
        var deleted = new Room(RoomId.New(), "deleted").Announce();

        var first = await executor.ExecuteAsync<Unit>(async token =>
        {
            tracked = (await db.Rooms.FindAsync(seeded))!.Rename("lost");
            db.Add(deleted);
            await db.SaveChangesAsync(token);
            db.Remove(deleted);
            await db.SaveChangesAsync(token);
            return failure switch
            {
                "left" => new InvalidOperationException("refused"),
                "throw" => throw new InvalidOperationException("broken"),
                _ => Unit.Default
            };
        });

        // Act
        var second = await executor.ExecuteAsync<Unit>(async token =>
        {
            db.Add(new Room(RoomId.New(), "second"));
            var dispatched = await scope.ServiceProvider.Dispatcher().DispatchAsync(tracked!, token);
            return await scope.ServiceProvider.Dispatcher().DispatchAsync(deleted, token);
        });

        // Assert
        first.Error().Should().NotBeNull();
        second.Error().Should().BeNull();
        tracked!.DomainEvents.Should().BeEmpty();
        deleted.DomainEvents.Should().BeEmpty();
        host.Script.Handled.Should().Be(0);
        (await host.RoomNames()).Should().BeEquivalentTo("seeded", "second");
    }

    [Fact]
    public Task Retry_TransientFailureWithWaitingEventsOnSqlite_StoresOnlyTheLastAttempt() => Retried(Server.Sqlite);

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(Server.SqlServer)]
    public Task Retry_TransientFailureWithWaitingEventsOnSqlServer_StoresOnlyTheLastAttempt(Server server) => Retried(server);

    private static async Task Retried(Server server)
    {
        // Arrange
        await using var host = await CheckHost.StartAsync(server);
        await using var scope = host.Scope();
        var attempts = new List<Room>();

        // Act
        var result = await scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            new TransactionPolicy(RetryMode: TransactionRetryMode.Enabled),
            async (services, token) =>
            {
                var room = new Room(RoomId.New(), $"attempt-{attempts.Count + 1}").Announce();
                attempts.Add(room);
                services.Rooms().Add(room);
                await services.Rooms().SaveChangesAsync(token);
                if (attempts.Count == 1)
                {
                    throw new TimeoutException("transient");
                }

                room.TakeEvents();
                return Unit.Default;
            });

        // Assert
        result.Error().Should().BeNull();
        attempts.Should().HaveCount(2);
        attempts[0].DomainEvents.Should().BeEmpty();
        (await host.RoomNames()).Should().Equal("attempt-2");
    }
}

internal static class AggregateTestExtensions
{
    /// <summary>What the dispatcher does first.</summary>
    public static void TakeEvents(this IDomainEventSource aggregate) => aggregate.TakeDomainEvents();
}
