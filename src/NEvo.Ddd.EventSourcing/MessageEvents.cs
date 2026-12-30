using System.Reflection;
using NEvo.Ddd.EventSourcing.Deciding;
using NEvo.Ddd.EventSourcing.Evolving;

namespace NEvo.Ddd.EventSourcing;

/// <summary>Finds aggregate events of the old form, which derive from <see cref="Event"/> and so are messages.</summary>
internal static class MessageEvents
{
    public static bool IsMessage(Type eventType) => typeof(Event).IsAssignableFrom(eventType);

    public static string Refusal(MethodInfo method, Type eventType)
        => $"'{method.DeclaringType!.FullName}.{method.Name}' uses the event '{eventType.FullName}', which derives from "
           + "NEvo.Messaging.Events.Event. A domain event is a plain type: remove ': Event' from it.";

    /// <summary>Passes the methods through and refuses the first that uses such an event.</summary>
    /// <exception cref="DomainEventConfigurationException">There is such a method; thrown when it is reached.</exception>
    public static IEnumerable<(MethodInfo Method, Type EventType)> ThrowOnMessageEvent(
        this IEnumerable<(MethodInfo Method, Type EventType)> methods)
    {
        foreach (var candidate in methods)
        {
            if (IsMessage(candidate.EventType))
            {
                throw new DomainEventConfigurationException(Refusal(candidate.Method, candidate.EventType));
            }

            yield return candidate;
        }
    }

    /// <summary>Refuses every decision and <c>Apply</c> method of these aggregates that uses such an event, all at once.</summary>
    /// <exception cref="DomainEventConfigurationException">There is such a method.</exception>
    public static void ThrowIfUsed(IEnumerable<Type> aggregateTypes)
    {
        var errors = aggregateTypes
            .SelectMany(aggregateType => AggregateDeciderExtractor.FindEventMethods(aggregateType)
                .Concat(AggregateEvolverExtractor.FindEventMethods(aggregateType)))
            .Where(found => IsMessage(found.EventType))
            .Select(found => Refusal(found.Method, found.EventType))
            .Distinct()
            .ToList();

        if (errors.Count > 0)
        {
            throw new DomainEventConfigurationException(string.Join(Environment.NewLine, errors));
        }
    }
}
