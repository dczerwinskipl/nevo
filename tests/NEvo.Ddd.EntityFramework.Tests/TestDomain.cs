using NEvo.Messaging.Attributes;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.EntityFramework;
using NEvo.Messaging.EntityFramework.Configurations;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.Transactions;

namespace NEvo.Ddd.EntityFramework.Tests;

public readonly record struct RoomId(Guid Value) : ITypedId<RoomId, Guid>
{
    public static RoomId From(Guid value) => new(value);

    public static RoomId New() => new(Guid.NewGuid());

    public static explicit operator Guid(RoomId id) => id.Value;

    public override string ToString() => Value.ToString();
}

public record RoomRenamed(RoomId RoomId, string Name) : IDomainEvent;

public sealed class Room : AggregateRoot<RoomId>
{
    private Room()
    {
    }

    public Room(RoomId id, string name) : base(id) => Name = name;

    public string Name { get; private set; } = "";

    public int Version { get; private set; }

    public Room Rename(string name)
    {
        Name = name;
        Version++;
        Raise(new RoomRenamed(Id, name));
        return this;
    }

    /// <summary>Raises an event and changes no row.</summary>
    public Room Announce()
    {
        Raise(new RoomRenamed(Id, Name));
        return this;
    }
}

public record LedgerPosted(int LedgerId) : IDomainEvent;

/// <summary>A hand-written source: it cannot have the base class.</summary>
public sealed class Ledger : IDomainEventSource
{
    private readonly List<IDomainEvent> _events = [];

    public int Id { get; set; }

    public IReadOnlyList<IDomainEvent> DomainEvents => _events;

    public IReadOnlyList<IDomainEvent> TakeDomainEvents()
    {
        var taken = _events.ToArray();
        _events.Clear();
        return taken;
    }

    public Ledger Post()
    {
        _events.Add(new LedgerPosted(Id));
        return this;
    }
}

public sealed class Note
{
    public int Id { get; set; }

    public string Text { get; set; } = "";
}

public sealed class RoomsDb(DbContextOptions<RoomsDb> options) : DbContext(options), IOutboxDbContext
{
    public DbSet<Room> Rooms => Set<Room>();

    public DbSet<Note> Notes => Set<Note>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        => configurationBuilder.ConvertTypedIds(typeof(RoomsDb).Assembly);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Room>(room =>
        {
            room.Property(r => r.Id).ValueGeneratedNever();
            room.Property(r => r.Name);
            room.Property(r => r.Version).IsConcurrencyToken();
        });
        modelBuilder.ApplyOutboxConfiguration();
    }
}

public sealed class LedgerDb(DbContextOptions<LedgerDb> options) : DbContext(options)
{
    public DbSet<Ledger> Ledgers => Set<Ledger>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Ledger>().Property(l => l.Id).ValueGeneratedNever();
}

/// <summary>A command whose handler runs the given body.</summary>
[Transactional]
public record Run(Func<IServiceProvider, Task<Either<Exception, Unit>>> Body) : Command;

public sealed class RunHandler(IServiceProvider services) : ICommandHandler<Run>
{
    public Task<Either<Exception, Unit>> HandleAsync(Run command, IMessageContext context, CancellationToken cancellationToken)
        => command.Body(services);
}

/// <summary>What the domain event handler of one test does besides its note, and how often it ran.</summary>
public sealed class Script
{
    public int Handled { get; set; }

    public Func<IServiceProvider, Task<Either<Exception, Unit>>> Handle { get; set; }
        = _ => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
}

public sealed class RoomRenamedHandler(RoomsDb db, Script script, IServiceProvider services) : IDomainEventHandler<RoomRenamed>
{
    public Task<Either<Exception, Unit>> HandleAsync(RoomRenamed domainEvent, IMessageContext context, CancellationToken cancellationToken)
    {
        script.Handled++;
        db.Notes.Add(new Note { Text = domainEvent.Name });
        return script.Handle(services);
    }
}

public record RoomRenamedIntegration([property: PartitionKey] RoomId RoomId) : Event;

public sealed class RoomMapper : IIntegrationEventMapper<Room>
{
    public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised)
        => raised.OfType<RoomRenamed>().Select(renamed => new RoomRenamedIntegration(renamed.RoomId));
}
