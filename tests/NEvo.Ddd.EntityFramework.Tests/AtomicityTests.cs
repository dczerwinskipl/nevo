using NEvo.Messaging.EntityFramework.Models;

namespace NEvo.Ddd.EntityFramework.Tests;

/// <summary>AC3: the change of the aggregate, the effects of the domain event handlers and the outbox rows commit together.</summary>
public class AtomicityTests
{
    private static async Task<(List<string> Rooms, List<string> Notes, List<OutboxMessage> Outbox)> Stored(CheckHost host)
        => (await host.RoomNames(),
            await host.Read(db => db.Notes.Select(n => n.Text).ToListAsync()),
            await host.Read(db => db.OutboxMessages.AsNoTracking().ToListAsync()));

    private static Func<IServiceProvider, Task<Either<Exception, Unit>>> Rename(RoomId id, string name, Task? wait = null, Action? loaded = null)
        => async services =>
        {
            var room = (await services.Rooms().Rooms.FindAsync(id))!;
            loaded?.Invoke();
            if (wait is not null)
            {
                await wait;
            }

            return await services.Dispatcher().DispatchAsync(room.Rename(name), default);
        };

    [Fact]
    public Task Command_SucceedsOnSqlite_CommitsChangeHandlerEffectsAndOutboxRows() => Success(Server.Sqlite);

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(Server.SqlServer)]
    public Task Command_SucceedsOnSqlServer_CommitsChangeHandlerEffectsAndOutboxRows(Server server) => Success(server);

    private static async Task Success(Server server)
    {
        // Arrange
        await using var host = await CheckHost.StartAsync(server);
        var id = await host.Seed();

        // Act
        var result = await host.Command(Rename(id, "renamed"));

        // Assert
        result.Error().Should().BeNull();
        var (rooms, notes, outbox) = await Stored(host);
        rooms.Should().Equal("renamed");
        notes.Should().Equal("renamed");
        // The order key of a typed id is its plain value.
        outbox.Should().ContainSingle().Which.PartitionKey.Should().Be(id.Value.ToString());
    }

    [Fact]
    public Task Command_DomainEventHandlerFailsOnSqlite_StoresNothing() => HandlerFails(Server.Sqlite);

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(Server.SqlServer)]
    public Task Command_DomainEventHandlerFailsOnSqlServer_StoresNothing(Server server) => HandlerFails(server);

    private static async Task HandlerFails(Server server)
    {
        // Arrange
        await using var host = await CheckHost.StartAsync(server);
        var id = await host.Seed();
        var failure = new InvalidOperationException("handler");
        host.Script.Handle = async services =>
        {
            await services.Rooms().SaveChangesAsync();
            return failure;
        };

        // Act
        var result = await host.Command(Rename(id, "renamed"));

        // Assert
        result.Error().Should().BeSameAs(failure);
        var (rooms, notes, outbox) = await Stored(host);
        rooms.Should().Equal("seeded");
        notes.Should().BeEmpty();
        outbox.Should().BeEmpty();
    }

    [Fact]
    public async Task Command_CommitFails_StoresNothing()
    {
        // Arrange: a deferred constraint is checked at COMMIT and nowhere earlier.
        await using var host = await CheckHost.StartAsync(Server.Sqlite);
        var id = await host.Seed();
        await host.Read(db => db.Database.ExecuteSqlRawAsync(
            "CREATE TABLE Parents (Id INTEGER PRIMARY KEY); " +
            "CREATE TABLE Children (ParentId INTEGER REFERENCES Parents(Id) DEFERRABLE INITIALLY DEFERRED);"));
        var reachedEnd = false;
        host.Script.Handle = async services =>
        {
            await services.Rooms().Database.ExecuteSqlRawAsync("INSERT INTO Children (ParentId) VALUES (1)");
            return Unit.Default;
        };

        // Act
        var result = await host.Command(async services =>
        {
            var renamed = await Rename(id, "renamed")(services);
            reachedEnd = renamed.IsRight;
            return renamed;
        });

        // Assert
        reachedEnd.Should().BeTrue("only the commit may fail");
        result.Error().Should().BeOfType<TransactionCommitOutcomeUncertainException>()
            .Which.ToString().Should().Contain("FOREIGN KEY");
        var (rooms, notes, outbox) = await Stored(host);
        rooms.Should().Equal("seeded");
        notes.Should().BeEmpty();
        outbox.Should().BeEmpty();
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(Server.SqlServer)]
    public async Task Command_LosesTheRaceOnSqlServer_StoresNothingOfTheLoser(Server server)
    {
        // Arrange
        await using var host = await CheckHost.StartAsync(server);
        var id = await host.Seed();
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var winnerDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loser = host.Command(Rename(id, "loser", winnerDone.Task, loaded.SetResult));
        await loaded.Task;

        // Act
        var winner = await host.Command(Rename(id, "winner"));
        winnerDone.SetResult();
        var lost = await loser;

        // Assert
        winner.Error().Should().BeNull();
        lost.Error().Should().BeOfType<ConcurrencyConflictException>();
        var (rooms, notes, outbox) = await Stored(host);
        rooms.Should().Equal("winner");
        notes.Should().Equal("winner");
        outbox.Should().ContainSingle();
    }
}
