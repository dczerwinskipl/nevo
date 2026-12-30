namespace NEvo.Messaging.Ddd.Tests;

public record Moved(int No) : IDomainEvent;

public record Cancelled(int No) : IDomainEvent;

public record Unheard : IDomainEvent;

/// <summary>An event of the old form: it derives from Event, so it must be refused.</summary>
public record LegacyMoved : Event, IDomainEvent;

public abstract record AbstractMoved : IDomainEvent;

public record Announced(string Text) : Event;

public class Room : AggregateRoot<int>
{
    public Room(int id = 1) : base(id)
    {
    }

    public string Name { get; set; } = "";

    public Room With(params IDomainEvent[] events)
    {
        foreach (var domainEvent in events)
        {
            Raise(domainEvent);
        }

        return this;
    }
}

public sealed class SpecialRoom : Room;

public sealed class OtherAggregate : IAggregateRoot<int>
{
    public int Id => 1;
}

/// <summary>What the handlers, the mapper and the integration handler do in one test, and what they saw.</summary>
public sealed class Script
{
    public List<string> Calls { get; } = [];

    public List<object> Received { get; } = [];

    public List<IReadOnlyList<IDomainEvent>> Mapped { get; } = [];

    public Func<string, IDomainEvent, IServiceProvider, CancellationToken, Task<Either<Exception, Unit>>> Handle { get; set; }
        = (_, _, _, _) => Ok();

    public Func<IReadOnlyList<IDomainEvent>, IEnumerable<Event>> Map { get; set; }
        = raised => [new Announced(string.Join(",", raised.Select(e => e.GetType().Name)))];

    public Func<Announced, IServiceProvider, Task<Either<Exception, Unit>>> Integration { get; set; } = (_, _) => Ok();

    public static Task<Either<Exception, Unit>> Ok() => Task.FromResult<Either<Exception, Unit>>(Unit.Default);

    public static Task<Either<Exception, Unit>> Fail(Exception error) => Task.FromResult<Either<Exception, Unit>>(error);
}

public abstract class ScriptedHandler<TEvent>(Script script, IServiceProvider services, string name)
    : IDomainEventHandler<TEvent> where TEvent : IDomainEvent
{
    public Task<Either<Exception, Unit>> HandleAsync(TEvent domainEvent, IMessageContext context, CancellationToken cancellationToken)
    {
        script.Calls.Add($"{name}:{Describe(domainEvent)}");
        script.Received.Add(domainEvent);
        return script.Handle(name, domainEvent, services, cancellationToken);
    }

    private static string Describe(TEvent domainEvent) => domainEvent switch
    {
        Moved moved => $"Moved{moved.No}",
        Cancelled cancelled => $"Cancelled{cancelled.No}",
        _ => domainEvent.GetType().Name,
    };
}

public sealed class First(Script script, IServiceProvider services) : ScriptedHandler<Moved>(script, services, "first");

public sealed class Second(Script script, IServiceProvider services) : ScriptedHandler<Moved>(script, services, "second");

public sealed class Third(Script script, IServiceProvider services) : ScriptedHandler<Moved>(script, services, "third");

public sealed class Fourth(Script script, IServiceProvider services) : ScriptedHandler<Moved>(script, services, "fourth");

public sealed class Fifth(Script script, IServiceProvider services) : ScriptedHandler<Moved>(script, services, "fifth");

public sealed class OnCancelled(Script script, IServiceProvider services) : ScriptedHandler<Cancelled>(script, services, "cancelled");

public sealed class RoomMapper(Script script) : IIntegrationEventMapper<Room>
{
    public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised)
    {
        script.Mapped.Add(raised);
        return script.Map(raised);
    }
}

public sealed class SpecialRoomMapper : IIntegrationEventMapper<SpecialRoom>
{
    public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) => [new Announced("special")];
}

public sealed class OtherMapper : IIntegrationEventMapper<OtherAggregate>
{
    public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) => [];
}

public sealed class OnAnnounced(Script script, IServiceProvider services) : IEventHandler<Announced>
{
    public Task<Either<Exception, Unit>> HandleAsync(Announced message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        script.Calls.Add($"integration:{message.Text}");
        return script.Integration(message, services);
    }
}
